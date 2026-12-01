using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public sealed record ArchivoComprobante(string RutaRelativa, string HashSha256);

/// <summary>
/// XML firmados y CDR en disco; la base guarda la ruta relativa y el SHA-256 (D8), como con
/// las fotos. En el servidor la carpeta está en el volumen <c>/datos</c>, que entra en la
/// copia externa semanal.
/// </summary>
public interface IAlmacenamientoComprobantes
{
    Task<ArchivoComprobante> GuardarAsync(string rutaRelativa, byte[] contenido, CancellationToken ct = default);
    Task<byte[]?> LeerAsync(string rutaRelativa, CancellationToken ct = default);
}

public sealed class AlmacenamientoComprobantesLocal : IAlmacenamientoComprobantes
{
    private readonly string _rutaBase;

    public AlmacenamientoComprobantesLocal(IOptions<FacturacionSettings> opciones, IWebHostEnvironment entorno)
        : this(RutasFacturacion.Resolver(opciones.Value.RutaArchivos, entorno.ContentRootPath, "comprobantes-electronicos"))
    {
    }

    public AlmacenamientoComprobantesLocal(string rutaBaseAbsoluta)
    {
        _rutaBase = Path.GetFullPath(rutaBaseAbsoluta);
    }

    public static string Sha256(byte[] contenido) => Convert.ToHexStringLower(SHA256.HashData(contenido));

    public async Task<ArchivoComprobante> GuardarAsync(string rutaRelativa, byte[] contenido, CancellationToken ct = default)
    {
        var (normalizada, completa) = RutasFacturacion.Combinar(_rutaBase, rutaRelativa);
        Directory.CreateDirectory(Path.GetDirectoryName(completa)!);

        // Se escribe aparte y se mueve: un corte a mitad no deja un XML truncado con su nombre.
        var temporal = $"{completa}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(temporal, contenido, ct);
        File.Move(temporal, completa, overwrite: true);

        return new ArchivoComprobante(normalizada, Sha256(contenido));
    }

    public async Task<byte[]?> LeerAsync(string rutaRelativa, CancellationToken ct = default)
    {
        var (_, completa) = RutasFacturacion.Combinar(_rutaBase, rutaRelativa);
        return File.Exists(completa) ? await File.ReadAllBytesAsync(completa, ct) : null;
    }
}

/// <summary>Certificado digital del emisor (.pfx) para firmar.</summary>
public interface ICertificadoDigitalProvider
{
    /// <summary>Carga el certificado; lanza <see cref="InvalidOperationException"/> con un mensaje para el usuario si no se puede usar.</summary>
    X509Certificate2 Obtener(EmisorElectronico emisor);
}

public sealed class CertificadoDigitalArchivo : ICertificadoDigitalProvider
{
    private readonly string _rutaBase;
    private readonly string _password;

    public CertificadoDigitalArchivo(IOptions<FacturacionSettings> opciones, IWebHostEnvironment entorno)
        : this(RutasFacturacion.Resolver(opciones.Value.RutaCertificados, entorno.ContentRootPath, "certificados"), opciones.Value.CertificadoPassword)
    {
    }

    public CertificadoDigitalArchivo(string rutaBaseAbsoluta, string password)
    {
        _rutaBase = Path.GetFullPath(rutaBaseAbsoluta);
        _password = password;
    }

    public X509Certificate2 Obtener(EmisorElectronico emisor)
    {
        if (string.IsNullOrWhiteSpace(emisor.CertificadoRutaRelativa))
        {
            throw new InvalidOperationException("El emisor electrónico no tiene un certificado digital configurado.");
        }

        var (_, completa) = RutasFacturacion.Combinar(_rutaBase, emisor.CertificadoRutaRelativa);
        if (!File.Exists(completa))
        {
            throw new InvalidOperationException("No se encontró el archivo del certificado digital del emisor.");
        }

        X509Certificate2 certificado;
        try
        {
            certificado = X509CertificateLoader.LoadPkcs12FromFile(completa, _password, X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("No se pudo abrir el certificado digital: revisa la contraseña configurada.");
        }

        var ahora = DateTime.Now;
        if (ahora < certificado.NotBefore || ahora > certificado.NotAfter)
        {
            var hasta = certificado.NotAfter;
            certificado.Dispose();
            throw new InvalidOperationException($"El certificado digital no está vigente (vence o venció el {hasta:dd/MM/yyyy}).");
        }

        if (!certificado.HasPrivateKey)
        {
            certificado.Dispose();
            throw new InvalidOperationException("El certificado digital no trae su clave privada.");
        }

        return certificado;
    }
}

internal static class RutasFacturacion
{
    public static string Resolver(string? configurada, string contentRoot, string porDefecto)
    {
        var ruta = string.IsNullOrWhiteSpace(configurada) ? porDefecto : configurada.Trim();
        return Path.IsPathRooted(ruta) ? ruta : Path.Combine(contentRoot, ruta);
    }

    /// <summary>Une la ruta relativa a la base sin dejar salir de ella (path traversal).</summary>
    public static (string Normalizada, string Completa) Combinar(string rutaBase, string rutaRelativa)
    {
        var partes = (rutaRelativa ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (partes.Length == 0 || partes.Any(p => p is "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
        {
            throw new InvalidOperationException("Ruta de archivo inválida.");
        }

        var completa = Path.GetFullPath(Path.Combine(rutaBase, Path.Combine(partes)));
        var baseConSeparador = rutaBase.EndsWith(Path.DirectorySeparatorChar) ? rutaBase : rutaBase + Path.DirectorySeparatorChar;
        if (!completa.StartsWith(baseConSeparador, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Ruta de archivo inválida.");
        }

        return (string.Join('/', partes), completa);
    }
}

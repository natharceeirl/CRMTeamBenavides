using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Datos del emisor tal como figuran en la Ficha RUC.</summary>
public sealed record DatosEmisor(
    string Ruc,
    string RazonSocial,
    string? NombreComercial,
    string DireccionFiscal,
    string Ubigeo,
    string CodigoEstablecimiento,
    AmbienteSunat Ambiente,
    string? UsuarioSol,
    string? CuentaDetracciones = null,
    string? MedioPagoDetraccion = null);

/// <summary>
/// Da de alta o actualiza el emisor electrónico y deja su certificado en la carpeta de
/// certificados. La contraseña del .pfx es la de <c>Facturacion:CertificadoPassword</c>; no
/// se guarda en la base. Para Beta puede generar un certificado autofirmado, que SUNAT acepta
/// ahí porque no exige uno registrado.
/// </summary>
public sealed partial class ConfiguracionEmisorService(
    ApplicationDbContext context,
    IOptions<FacturacionSettings> opciones,
    IWebHostEnvironment entorno)
{
    private readonly string _rutaCertificados =
        RutasFacturacion.Resolver(opciones.Value.RutaCertificados, entorno.ContentRootPath, "certificados");

    private string Password => opciones.Value.CertificadoPassword ?? string.Empty;

    /// <param name="pfx">Certificado nuevo, o null para conservar el que ya tiene el emisor.</param>
    /// <param name="generarCertificadoPrueba">Genera un autofirmado (solo Beta).</param>
    public async Task<ServiceResult<EmisorElectronico>> ConfigurarAsync(
        DatosEmisor datos, byte[]? pfx, bool generarCertificadoPrueba, CancellationToken ct = default)
    {
        var ruc = (datos.Ruc ?? "").Trim();
        var emisor = await context.EmisoresElectronicos.FirstOrDefaultAsync(e => e.Activo && e.Ruc == ruc, ct);
        var errores = Validar(datos, pfx, generarCertificadoPrueba, esNuevo: emisor is null);
        if (errores.Count > 0)
        {
            return ServiceResult<EmisorElectronico>.Invalid(string.Join(" ", errores));
        }

        if (generarCertificadoPrueba)
        {
            pfx = CertificadoAutofirmado(ruc, datos.RazonSocial.Trim(), Password);
        }

        if (pfx is null && string.IsNullOrWhiteSpace(emisor?.CertificadoRutaRelativa))
        {
            return ServiceResult<EmisorElectronico>.Invalid("Falta el certificado digital (.pfx) del emisor.");
        }

        var esNuevo = emisor is null;
        if (emisor is null)
        {
            emisor = new EmisorElectronico { Ruc = ruc, Activo = true, FechaCreacion = DateTime.UtcNow };
            context.EmisoresElectronicos.Add(emisor);
        }
        else
        {
            emisor.FechaModificacion = DateTime.UtcNow;
        }

        if (pfx is not null)
        {
            X509Certificate2 certificado;
            try
            {
                certificado = X509CertificateLoader.LoadPkcs12(pfx, Password, X509KeyStorageFlags.EphemeralKeySet);
            }
            catch (CryptographicException)
            {
                return ServiceResult<EmisorElectronico>.Invalid(
                    "No se pudo abrir el certificado con la contraseña de Facturacion:CertificadoPassword.");
            }

            using (certificado)
            {
                if (!certificado.HasPrivateKey)
                {
                    return ServiceResult<EmisorElectronico>.Invalid("El certificado no trae su clave privada.");
                }
                if (DateTime.Now > certificado.NotAfter)
                {
                    return ServiceResult<EmisorElectronico>.Invalid($"El certificado venció el {certificado.NotAfter:dd/MM/yyyy}.");
                }

                var archivo = $"{ruc}-{datos.Ambiente.ToString().ToLowerInvariant()}.pfx";
                var (normalizada, completa) = RutasFacturacion.Combinar(_rutaCertificados, archivo);
                Directory.CreateDirectory(Path.GetDirectoryName(completa)!);
                await File.WriteAllBytesAsync(completa, pfx, ct);

                emisor.CertificadoRutaRelativa = normalizada;
                emisor.CertificadoTitular = Recortar(certificado.Subject, 300);
                emisor.CertificadoVigenciaDesde = certificado.NotBefore.ToUniversalTime();
                emisor.CertificadoVigenciaHasta = certificado.NotAfter.ToUniversalTime();
                emisor.CertificadoThumbprint = certificado.Thumbprint;
            }
        }

        if (!string.IsNullOrWhiteSpace(datos.RazonSocial))
        {
            emisor.RazonSocial = datos.RazonSocial.Trim();
        }
        emisor.NombreComercial = string.IsNullOrWhiteSpace(datos.NombreComercial) ? null : datos.NombreComercial.Trim();
        if (!string.IsNullOrWhiteSpace(datos.DireccionFiscal))
        {
            emisor.DireccionFiscal = datos.DireccionFiscal.Trim();
        }
        if (!string.IsNullOrWhiteSpace(datos.Ubigeo))
        {
            emisor.Ubigeo = datos.Ubigeo.Trim();
        }
        if (!string.IsNullOrWhiteSpace(datos.CodigoEstablecimiento))
        {
            emisor.CodigoEstablecimiento = datos.CodigoEstablecimiento.Trim();
        }
        else if (esNuevo)
        {
            emisor.CodigoEstablecimiento = "0000";
        }
        emisor.Ambiente = datos.Ambiente;
        emisor.UsuarioSolPrincipal = string.IsNullOrWhiteSpace(datos.UsuarioSol) ? null : datos.UsuarioSol.Trim();
        if (!string.IsNullOrWhiteSpace(datos.CuentaDetracciones))
        {
            emisor.CuentaDetracciones = datos.CuentaDetracciones.Trim();
        }
        if (!string.IsNullOrWhiteSpace(datos.MedioPagoDetraccion))
        {
            emisor.MedioPagoDetraccionCodigo = datos.MedioPagoDetraccion.Trim();
        }

        // Un solo emisor activo: el facturador firma con el que esté activo.
        var otros = await context.EmisoresElectronicos.Where(e => e.Activo && e.Ruc != ruc).ToListAsync(ct);
        foreach (var otro in otros)
        {
            otro.Activo = false;
            otro.FechaModificacion = DateTime.UtcNow;
        }

        await context.SaveChangesAsync(ct);
        return ServiceResult<EmisorElectronico>.Success(emisor);
    }

    private static List<string> Validar(DatosEmisor datos, byte[]? pfx, bool generarCertificadoPrueba, bool esNuevo)
    {
        var errores = new List<string>();
        if (!Digitos(11).IsMatch(datos.Ruc?.Trim() ?? string.Empty)) errores.Add("El RUC debe tener 11 dígitos.");
        if (esNuevo && string.IsNullOrWhiteSpace(datos.RazonSocial)) errores.Add("Falta la razón social.");
        if (esNuevo && string.IsNullOrWhiteSpace(datos.DireccionFiscal)) errores.Add("Falta la dirección fiscal.");
        if ((esNuevo || !string.IsNullOrWhiteSpace(datos.Ubigeo)) && !Digitos(6).IsMatch(datos.Ubigeo?.Trim() ?? string.Empty)) errores.Add("El ubigeo debe tener 6 dígitos.");
        if (!string.IsNullOrWhiteSpace(datos.CodigoEstablecimiento) && !Digitos(4).IsMatch(datos.CodigoEstablecimiento.Trim())) errores.Add("El código de establecimiento debe tener 4 dígitos.");
        if (datos.Ambiente == AmbienteSunat.Produccion && string.IsNullOrWhiteSpace(datos.UsuarioSol))
            errores.Add("En producción hace falta el usuario SOL.");
        if (generarCertificadoPrueba && datos.Ambiente != AmbienteSunat.Beta)
            errores.Add("El certificado de prueba solo sirve para Beta.");
        if (generarCertificadoPrueba && pfx is not null)
            errores.Add("Usa un certificado o el de prueba, no los dos.");
        if (!string.IsNullOrWhiteSpace(datos.CuentaDetracciones) && !CuentaDetracciones().IsMatch(datos.CuentaDetracciones.Trim()))
            errores.Add("La cuenta de detracciones debe ser numérica (4 a 20 dígitos).");
        if (!string.IsNullOrWhiteSpace(datos.MedioPagoDetraccion) && !MedioPagoDetraccion().IsMatch(datos.MedioPagoDetraccion.Trim()))
            errores.Add("El medio de pago de detracción debe ser un código de 1 a 3 dígitos (catálogo 59).");
        return errores;
    }

    /// <summary>Autofirmado RSA 2048 por un año, con el RUC en el SERIALNUMBER, para Beta.</summary>
    internal static byte[] CertificadoAutofirmado(string ruc, string razonSocial, string password)
    {
        var nombre = new X500DistinguishedNameBuilder();
        nombre.AddCountryOrRegion("PE");
        nombre.Add("2.5.4.5", ruc, UniversalTagNumber.PrintableString);
        nombre.AddCommonName($"{razonSocial} - PRUEBA BETA");

        using var rsa = RSA.Create(2048);
        var solicitud = new CertificateRequest(nombre.Build(), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificado = solicitud.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return certificado.Export(X509ContentType.Pfx, password);
    }

    private static string Recortar(string texto, int largo) => texto.Length <= largo ? texto : texto[..largo];

    private static Regex Digitos(int cantidad) => cantidad switch
    {
        11 => Once(),
        6 => Seis(),
        _ => Cuatro()
    };

    [GeneratedRegex(@"^\d{11}$")]
    private static partial Regex Once();

    [GeneratedRegex(@"^\d{6}$")]
    private static partial Regex Seis();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex Cuatro();

    [GeneratedRegex(@"^\d{4,20}$")]
    private static partial Regex CuentaDetracciones();

    [GeneratedRegex(@"^\d{1,3}$")]
    private static partial Regex MedioPagoDetraccion();
}

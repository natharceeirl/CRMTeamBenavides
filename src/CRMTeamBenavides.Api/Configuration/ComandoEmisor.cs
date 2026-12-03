using System.Text;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Configuration;

/// <summary>
/// Comando de una sola vez para dar de alta o actualizar el emisor electrónico, sin levantar
/// el servidor web:
/// <code>
/// dotnet CRMTeamBenavides.Api.dll configurar-emisor --ruc 20455687765 --razon-social "TEAM BENAVIDES S.R.L."
///     --direccion "..." --ubigeo 040104 --ambiente Beta --certificado-prueba
/// dotnet CRMTeamBenavides.Api.dll configurar-emisor ... --ambiente Produccion --usuario-sol USUARIO --certificado /ruta/cert.pfx
/// </code>
/// Opcionalmente: <c>--cuenta-detraccion 00101221911 --medio-detraccion 001</c>.
/// La contraseña del .pfx sale de <c>Facturacion:CertificadoPassword</c> (user-secrets o .env).
/// Sin <c>--certificado</c> ni <c>--certificado-prueba</c>, conserva el certificado que ya tenía.
/// </summary>
public static class ComandoEmisor
{
    public const string Nombre = "configurar-emisor";

    public static bool EsComando(string[] args) => args.Length > 0 && args[0] == Nombre;

    public static async Task<int> EjecutarAsync(IServiceProvider servicios, string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var opciones = LeerOpciones(args.Skip(1).ToArray());

        if (!Enum.TryParse<AmbienteSunat>(Valor(opciones, "--ambiente") ?? nameof(AmbienteSunat.Beta), ignoreCase: true, out var ambiente))
        {
            Console.Error.WriteLine("--ambiente debe ser Beta o Produccion.");
            return 1;
        }

        byte[]? pfx = null;
        var rutaCertificado = Valor(opciones, "--certificado");
        if (rutaCertificado is not null)
        {
            if (!File.Exists(rutaCertificado))
            {
                Console.Error.WriteLine($"No existe el archivo {rutaCertificado}.");
                return 1;
            }
            pfx = await File.ReadAllBytesAsync(rutaCertificado);
        }

        var datos = new DatosEmisor(
            Valor(opciones, "--ruc") ?? string.Empty,
            Valor(opciones, "--razon-social") ?? string.Empty,
            Valor(opciones, "--nombre-comercial"),
            Valor(opciones, "--direccion") ?? string.Empty,
            Valor(opciones, "--ubigeo") ?? string.Empty,
            Valor(opciones, "--establecimiento") ?? string.Empty,
            ambiente,
            Valor(opciones, "--usuario-sol"),
            CuentaDetracciones: Valor(opciones, "--cuenta-detraccion"),
            MedioPagoDetraccion: Valor(opciones, "--medio-detraccion"));

        using var alcance = servicios.CreateScope();
        var servicio = alcance.ServiceProvider.GetRequiredService<ConfiguracionEmisorService>();
        var resultado = await servicio.ConfigurarAsync(datos, pfx, opciones.ContainsKey("--certificado-prueba"));

        if (!resultado.IsSuccess)
        {
            Console.Error.WriteLine(resultado.Error);
            return 1;
        }

        var emisor = resultado.Data!;
        Console.WriteLine($"Listo: emisor {emisor.Ruc} {emisor.RazonSocial} en {emisor.Ambiente}.");
        Console.WriteLine($"Certificado: {emisor.CertificadoTitular}, vigente hasta {emisor.CertificadoVigenciaHasta:dd/MM/yyyy}.");
        if (!string.IsNullOrWhiteSpace(emisor.CuentaDetracciones))
        {
            Console.WriteLine($"Detracción: cuenta {emisor.CuentaDetracciones}, medio {emisor.MedioPagoDetraccionCodigo}.");
        }
        return 0;
    }

    /// <summary>«--clave valor» y banderas sueltas («--certificado-prueba»).</summary>
    private static Dictionary<string, string?> LeerOpciones(string[] args)
    {
        var opciones = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var tieneValor = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
            opciones[args[i]] = tieneValor ? args[++i] : null;
        }

        return opciones;
    }

    private static string? Valor(Dictionary<string, string?> opciones, string clave) =>
        opciones.TryGetValue(clave, out var valor) && !string.IsNullOrWhiteSpace(valor) ? valor.Trim() : null;
}

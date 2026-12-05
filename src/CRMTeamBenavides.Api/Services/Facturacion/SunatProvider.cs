using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Respuesta de SUNAT a un envío o a una consulta de ticket. <see cref="Codigo"/> es el del
/// CDR (0, 2000–3999, 4000+) o el de la excepción SOAP (0100–1999, p. ej. 1033).
/// </summary>
public sealed record RespuestaSunat(
    string Codigo,
    string Descripcion,
    byte[]? CdrZip,
    IReadOnlyList<string> Observaciones)
{
    public static RespuestaSunat Excepcion(string codigo, string descripcion) => new(codigo, descripcion, null, []);

    /// <summary>Arma la respuesta a partir del CDR; si no se puede leer, es una excepción.</summary>
    public static RespuestaSunat DesdeCdr(byte[] cdrZip)
    {
        var cdr = LectorCdr.Leer(cdrZip);
        return cdr is null
            ? Excepcion("CDR", "SUNAT devolvió un CDR que no se pudo leer.")
            : new RespuestaSunat(cdr.Codigo, cdr.Descripcion, cdrZip, cdr.Observaciones);
    }
}

/// <summary>Respuesta a <c>sendSummary</c>: el ticket, o el código del rechazo.</summary>
public sealed record RespuestaTicketSunat(string? Ticket, string? Codigo, string? Descripcion);

/// <summary>
/// Envío al SEE-SUNAT. El modo (Mock, Beta o Produccion) se elige por configuración, como
/// el adaptador de Yamaha.
/// </summary>
public interface ISunatProvider
{
    string Modo { get; }

    /// <summary><c>sendBill</c>: factura, nota de crédito o de débito. CDR síncrono.</summary>
    Task<RespuestaSunat> EnviarComprobanteAsync(string nombreZip, byte[] zip, CancellationToken ct = default);

    /// <summary><c>sendSummary</c>: Resumen Diario de boletas o Comunicación de Baja. Devuelve ticket.</summary>
    Task<RespuestaTicketSunat> EnviarResumenAsync(string nombreZip, byte[] zip, CancellationToken ct = default);

    /// <summary><c>getStatus</c>: estado de un ticket. Código 98 = todavía en proceso.</summary>
    Task<RespuestaSunat> ConsultarTicketAsync(string ticket, CancellationToken ct = default);

    /// <summary>Si existe <see cref="ConsultarCdrAsync"/>: el servicio de consulta de SUNAT no está en Beta.</summary>
    bool ConsultaCdrDisponible { get; }

    /// <summary>
    /// <c>getStatusCdr</c>: consulta por serie y número para conciliar un envío sin respuesta.
    /// <paramref name="codigoTipo"/> es el del catálogo 01.
    /// </summary>
    Task<RespuestaSunat> ConsultarCdrAsync(string ruc, string codigoTipo, string serie, int numero, CancellationToken ct = default);
}

public enum ResultadoSunat
{
    Aceptado,
    AceptadoConObservaciones,
    Rechazado,
    /// <summary>Ticket todavía en proceso: se consulta de nuevo más tarde.</summary>
    EnProceso,
    /// <summary>Respuesta que requiere corrección, reintento o conciliación antes de cerrar el envío.</summary>
    Excepcion
}

/// <summary>Cómo se lee el código de SUNAT.</summary>
public static class InterpretacionRespuestaSunat
{
    /// <summary>
    /// «El comprobante fue registrado previamente con otros datos»: posible colisión de serie
    /// y número. Requiere conciliación manual y no acredita la aceptación del envío actual.
    /// </summary>
    public const string CodigoYaRegistrado = "1033";

    public const string CodigoTicketEnProceso = "98";

    public static bool EsYaRegistrado(RespuestaSunat respuesta) => respuesta.Codigo == CodigoYaRegistrado;

    public static string MensajeConciliacionYaRegistrado(string? serie, string? numero, string? descripcion = null)
    {
        var mensaje = $"SUNAT respondió {CodigoYaRegistrado} para {serie}-{numero}. " +
            "Puede ser una colisión de serie y número con un comprobante previo en SUNAT. " +
            "El CRM no marcó el envío como aceptado ni declaró la venta. Concílialo a mano en SUNAT antes de reemitir.";
        if (!string.IsNullOrWhiteSpace(descripcion))
        {
            mensaje += $" SUNAT: {descripcion}";
        }

        return mensaje.Length <= 1000 ? mensaje : mensaje[..1000];
    }

    public static ResultadoSunat Interpretar(RespuestaSunat respuesta)
    {
        if (!int.TryParse(respuesta.Codigo, out var codigo))
        {
            return ResultadoSunat.Excepcion;
        }

        if ((codigo is 0 or >= 4000) && (respuesta.CdrZip is null || LectorCdr.Leer(respuesta.CdrZip) is null))
        {
            return ResultadoSunat.Excepcion;
        }

        return codigo switch
        {
            0 => respuesta.Observaciones.Count > 0 ? ResultadoSunat.AceptadoConObservaciones : ResultadoSunat.Aceptado,
            98 => ResultadoSunat.EnProceso,
            >= 4000 => ResultadoSunat.AceptadoConObservaciones,
            >= 2000 => ResultadoSunat.Rechazado,
            _ => ResultadoSunat.Excepcion
        };
    }

    public static EstadoSunat? Estado(ResultadoSunat resultado) => resultado switch
    {
        ResultadoSunat.Aceptado => EstadoSunat.Aceptado,
        ResultadoSunat.AceptadoConObservaciones => EstadoSunat.AceptadoConObservaciones,
        ResultadoSunat.Rechazado => EstadoSunat.Rechazado,
        ResultadoSunat.EnProceso => EstadoSunat.TicketPendiente,
        _ => null
    };

    public static bool EsAceptado(ResultadoSunat resultado) =>
        resultado is ResultadoSunat.Aceptado or ResultadoSunat.AceptadoConObservaciones;
}

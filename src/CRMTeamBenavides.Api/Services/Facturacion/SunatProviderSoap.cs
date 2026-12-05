using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Cliente SOAP 1.1 del billService de SUNAT (Beta o producción) con WS-Security
/// UsernameToken, sin librerías de terceros. <c>sendBill</c> devuelve el CDR, <c>sendSummary</c>
/// un ticket y <c>getStatus</c> el estado del ticket. Una falta SOAP se devuelve como
/// <see cref="RespuestaSunat"/> con su código (p. ej. 1033); un corte de red o un timeout se
/// propaga como excepción, porque el resultado es incierto y quien llama decide reintentar.
/// </summary>
public sealed partial class SunatProviderSoap(
    HttpClient http,
    ICredencialesSunat credenciales,
    IOptions<FacturacionSettings> opciones,
    ILogger<SunatProviderSoap> logger) : ISunatProvider
{
    private static readonly XNamespace SoapEnv = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Ser = "http://service.sunat.gob.pe";
    private static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private const string TipoPasswordTexto = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordText";

    private readonly FacturacionSettings _settings = opciones.Value;

    public string Modo => _settings.Modo;

    private bool EsProduccion => string.Equals(_settings.Modo, FacturacionSettings.ModoProduccion, StringComparison.OrdinalIgnoreCase);

    private string Url => EsProduccion ? _settings.UrlProduccion : _settings.UrlBeta;

    /// <summary>billConsultService existe solo en producción.</summary>
    public bool ConsultaCdrDisponible => EsProduccion;

    public async Task<RespuestaSunat> ConsultarCdrAsync(string ruc, string codigoTipo, string serie, int numero, CancellationToken ct = default)
    {
        if (!ConsultaCdrDisponible)
        {
            throw new ConfiguracionFacturacionException("La consulta de CDR de SUNAT solo existe en producción.");
        }

        var (respuesta, falta) = await LlamarAsync("getStatusCdr",
        [
            new XElement("rucComprobante", ruc),
            new XElement("tipoComprobante", codigoTipo),
            new XElement("serieComprobante", serie),
            new XElement("numeroComprobante", numero)
        ], ct, _settings.UrlConsultaCdr);
        if (falta is not null)
        {
            return falta;
        }

        var contenido = Hijo(respuesta!, "content");
        return string.IsNullOrWhiteSpace(contenido)
            ? RespuestaSunat.Excepcion(Hijo(respuesta!, "statusCode")?.Trim() ?? "SOAP",
                Hijo(respuesta!, "statusMessage")?.Trim() ?? "SUNAT no devolvió el CDR.")
            : LeerCdrEnBase64(contenido);
    }

    public async Task<RespuestaSunat> EnviarComprobanteAsync(string nombreZip, byte[] zip, CancellationToken ct = default)
    {
        var (respuesta, falta) = await LlamarAsync("sendBill", Archivo(nombreZip, zip), ct);
        if (falta is not null)
        {
            return falta;
        }

        var cdr = Hijo(respuesta!, "applicationResponse");
        return string.IsNullOrWhiteSpace(cdr)
            ? RespuestaSunat.Excepcion("SOAP", "SUNAT no devolvió el CDR.")
            : LeerCdrEnBase64(cdr);
    }

    public async Task<RespuestaTicketSunat> EnviarResumenAsync(string nombreZip, byte[] zip, CancellationToken ct = default)
    {
        var (respuesta, falta) = await LlamarAsync("sendSummary", Archivo(nombreZip, zip), ct);
        if (falta is not null)
        {
            return new RespuestaTicketSunat(null, falta.Codigo, falta.Descripcion);
        }

        var ticket = Hijo(respuesta!, "ticket");
        return string.IsNullOrWhiteSpace(ticket)
            ? new RespuestaTicketSunat(null, "SOAP", "SUNAT no devolvió el ticket.")
            : new RespuestaTicketSunat(ticket.Trim(), null, null);
    }

    public async Task<RespuestaSunat> ConsultarTicketAsync(string ticket, CancellationToken ct = default)
    {
        var (respuesta, falta) = await LlamarAsync("getStatus", [new XElement("ticket", ticket)], ct);
        if (falta is not null)
        {
            return falta;
        }

        var codigo = Hijo(respuesta!, "statusCode")?.Trim();
        var contenido = Hijo(respuesta!, "content");

        // 98: todavía en proceso. 0 y 99 traen el CDR (aceptado o con errores).
        if (codigo == InterpretacionRespuestaSunat.CodigoTicketEnProceso)
        {
            return RespuestaSunat.Excepcion(codigo, "El ticket todavía está en proceso.");
        }

        if (string.IsNullOrWhiteSpace(contenido))
        {
            var estadoRecibido = string.IsNullOrEmpty(codigo) ? "ausente" : codigo;
            return RespuestaSunat.Excepcion("CDR", $"SUNAT respondió con statusCode {estadoRecibido} sin el CDR del ticket. Se volverá a consultar.");
        }

        return LeerCdrEnBase64(contenido);
    }

    private static RespuestaSunat LeerCdrEnBase64(string contenido)
    {
        try
        {
            return RespuestaSunat.DesdeCdr(Convert.FromBase64String(contenido));
        }
        catch (FormatException)
        {
            return RespuestaSunat.Excepcion("CDR", "SUNAT devolvió un CDR con contenido base64 inválido.");
        }
    }

    private static XElement[] Archivo(string nombreZip, byte[] zip) =>
    [
        new XElement("fileName", nombreZip),
        new XElement("contentFile", Convert.ToBase64String(zip))
    ];

    /// <summary>Hace la llamada y devuelve el cuerpo de la respuesta, o la falta SOAP convertida en respuesta.</summary>
    private async Task<(XElement? Respuesta, RespuestaSunat? Falta)> LlamarAsync(
        string operacion, IEnumerable<XElement> parametros, CancellationToken ct, string? url = null)
    {
        var (usuario, clave) = await credenciales.ObtenerAsync(ct);

        var sobre = new XDocument(
            new XElement(SoapEnv + "Envelope",
                new XAttribute(XNamespace.Xmlns + "soapenv", SoapEnv),
                new XAttribute(XNamespace.Xmlns + "ser", Ser),
                new XAttribute(XNamespace.Xmlns + "wsse", Wsse),
                new XElement(SoapEnv + "Header",
                    new XElement(Wsse + "Security",
                        new XElement(Wsse + "UsernameToken",
                            new XElement(Wsse + "Username", usuario),
                            new XElement(Wsse + "Password", new XAttribute("Type", TipoPasswordTexto), clave)))),
                new XElement(SoapEnv + "Body",
                    new XElement(Ser + operacion, parametros))));

        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url ?? Url)
        {
            Content = new StringContent(sobre.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        solicitud.Headers.Add("SOAPAction", $"\"urn:{operacion}\"");
        solicitud.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/xml"));

        using var respuesta = await http.SendAsync(solicitud, ct);
        var texto = await respuesta.Content.ReadAsStringAsync(ct);

        XDocument documento;
        try
        {
            documento = XDocument.Parse(texto);
        }
        catch (System.Xml.XmlException)
        {
            var extracto = Extracto(texto);
            logger.LogWarning("SUNAT ({Modo}) respondió {Estado} sin SOAP a {Operacion}: {Extracto}", Modo, (int)respuesta.StatusCode, operacion, extracto);
            return (null, RespuestaSunat.Excepcion($"HTTP{(int)respuesta.StatusCode}",
                extracto.Length > 0 ? $"SUNAT respondió sin un mensaje SOAP válido: {extracto}" : "SUNAT respondió sin un mensaje SOAP válido."));
        }

        var cuerpo = documento.Root?.Element(SoapEnv + "Body");
        var falta = cuerpo?.Element(SoapEnv + "Fault");
        if (falta is not null)
        {
            var codigoFalta = falta.Element("faultcode")?.Value ?? string.Empty;
            var mensaje = falta.Element("faultstring")?.Value.Trim() ?? string.Empty;
            var codigo = CodigoDeFalta(codigoFalta, mensaje);
            logger.LogInformation("SUNAT ({Modo}) respondió la falta {Codigo} a {Operacion}", Modo, codigo, operacion);
            return (null, RespuestaSunat.Excepcion(codigo, mensaje.Length > 0 ? mensaje : codigoFalta));
        }

        if (cuerpo is null || !respuesta.IsSuccessStatusCode)
        {
            return (null, RespuestaSunat.Excepcion($"HTTP{(int)respuesta.StatusCode}", "SUNAT respondió sin cuerpo SOAP."));
        }

        return (cuerpo, null);
    }

    /// <summary>
    /// SUNAT pone el código al final del faultcode («soap-env:Client.1033») o al inicio del
    /// faultstring («0111 - ...»), según el error.
    /// </summary>
    internal static string CodigoDeFalta(string faultcode, string faultstring)
    {
        var enCodigo = CodigoAlFinal().Match(faultcode);
        if (enCodigo.Success)
        {
            return enCodigo.Groups[1].Value;
        }

        var enMensaje = CodigoAlInicio().Match(faultstring);
        return enMensaje.Success ? enMensaje.Groups[1].Value : "SOAP";
    }

    /// <summary>El texto de una respuesta que no es SOAP (página de error), sin etiquetas y corto.</summary>
    private static string Extracto(string texto)
    {
        var limpio = Espacios().Replace(Etiquetas().Replace(texto ?? string.Empty, " "), " ").Trim();
        return limpio.Length <= 200 ? limpio : limpio[..200];
    }

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Etiquetas();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();

    private static string? Hijo(XElement cuerpo, string nombreLocal) =>
        cuerpo.Descendants().FirstOrDefault(e => e.Name.LocalName == nombreLocal)?.Value;

    [GeneratedRegex(@"\.(\d{3,4})$")]
    private static partial Regex CodigoAlFinal();

    [GeneratedRegex(@"^(\d{3,4})\b")]
    private static partial Regex CodigoAlInicio();
}

using System.Collections.Concurrent;
using System.Xml.Linq;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// SUNAT simulado: no sale a la red. Revisa lo que SUNAT revisaría primero (nombre del ZIP,
/// que traiga el XML, que el ID coincida y que la firma sea válida) y responde con un CDR de
/// aceptación. Un segundo envío del mismo comprobante responde 1033, como el real. Los
/// códigos de rechazo son referenciales.
/// </summary>
public sealed class SunatProviderMock : ISunatProvider
{
    // CDR de cada comprobante aceptado, por nombre de archivo: un segundo envío responde 1033 y
    // getStatusCdr lo devuelve.
    private readonly ConcurrentDictionary<string, byte[]> _recibidos = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, RespuestaSunat> _tickets = new();

    public string Modo => FacturacionSettings.ModoMock;

    public bool ConsultaCdrDisponible => true;

    public Task<RespuestaSunat> EnviarComprobanteAsync(string nombreZip, byte[] zip, CancellationToken ct = default)
    {
        var (error, nombre, id) = Revisar(nombreZip, zip);
        if (error is not null)
        {
            return Task.FromResult(error);
        }

        var descripcion = $"El comprobante numero {id}, ha sido aceptado";
        var cdr = Cdr(nombre!, id!, "0", descripcion);
        if (!_recibidos.TryAdd(nombre!, cdr))
        {
            return Task.FromResult(RespuestaSunat.Excepcion(
                InterpretacionRespuestaSunat.CodigoYaRegistrado,
                "El comprobante fue registrado previamente con otros datos"));
        }

        return Task.FromResult(new RespuestaSunat("0", descripcion, cdr, []));
    }

    public Task<RespuestaSunat> ConsultarCdrAsync(string ruc, string codigoTipo, string serie, int numero, CancellationToken ct = default) =>
        Task.FromResult(_recibidos.TryGetValue($"{ruc}-{codigoTipo}-{serie}-{numero}", out var cdr)
            ? RespuestaSunat.DesdeCdr(cdr)
            : RespuestaSunat.Excepcion("0127", "No existe el CDR solicitado"));

    public Task<RespuestaTicketSunat> EnviarResumenAsync(string nombreZip, byte[] zip, CancellationToken ct = default)
    {
        var (error, nombre, id) = Revisar(nombreZip, zip);
        if (error is not null)
        {
            return Task.FromResult(new RespuestaTicketSunat(null, error.Codigo, error.Descripcion));
        }

        var ticket = $"MOCK-{Guid.NewGuid():N}";
        var descripcion = $"El Resumen diario {id}, ha sido aceptado";
        _tickets[ticket] = new RespuestaSunat("0", descripcion, Cdr(nombre!, id!, "0", descripcion), []);
        return Task.FromResult(new RespuestaTicketSunat(ticket, null, null));
    }

    public Task<RespuestaSunat> ConsultarTicketAsync(string ticket, CancellationToken ct = default) =>
        Task.FromResult(_tickets.TryGetValue(ticket, out var respuesta)
            ? respuesta
            : RespuestaSunat.Excepcion("0127", "El ticket no existe"));

    private static (RespuestaSunat? Error, string? Nombre, string? Id) Revisar(string nombreZip, byte[] zip)
    {
        if (!nombreZip.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return (RespuestaSunat.Excepcion("0151", "El nombre del archivo ZIP es incorrecto"), null, null);
        }

        var nombre = nombreZip[..^4];
        var xml = PaqueteSunat.ExtraerXml(zip);
        if (xml is null)
        {
            return (RespuestaSunat.Excepcion("0156", "El archivo ZIP esta corrupto o no contiene un XML"), null, null);
        }

        if (!string.Equals(xml.Value.Nombre, $"{nombre}.xml", StringComparison.OrdinalIgnoreCase))
        {
            return (RespuestaSunat.Excepcion("0161", "El nombre del archivo XML no coincide con el nombre del archivo ZIP"), null, null);
        }

        string? id;
        try
        {
            id = XDocument.Load(new MemoryStream(xml.Value.Contenido)).Root?.Element(GeneradorUbl.Cbc + "ID")?.Value;
        }
        catch (System.Xml.XmlException)
        {
            return (RespuestaSunat.Excepcion("0306", "No se puede leer (parsear) el archivo XML"), null, null);
        }

        // RUC-TIPO-SERIE-NUMERO: el ID del XML es SERIE-NUMERO. En un resumen o una baja
        // (RUC-RC-AAAAMMDD-n, RUC-RA-AAAAMMDD-n) el ID es RC-AAAAMMDD-n.
        var partes = nombre.Split('-');
        var esLote = partes.Length >= 4 && partes[1] is "RC" or "RA";
        if (partes.Length < 4 || id != string.Join('-', partes.Skip(esLote ? 1 : 2)))
        {
            return (RespuestaSunat.Excepcion("1049", "ID - El nombre del archivo no coincide con el ID del XML"), null, null);
        }

        if (!FirmadorXml.VerificarFirma(xml.Value.Contenido))
        {
            const string rechazo = "El documento electrónico ingresado ha sido alterado";
            return (new RespuestaSunat("2335", rechazo, Cdr(nombre, id, "2335", rechazo), []), null, null);
        }

        return (null, nombre, id);
    }

    private static byte[] Cdr(string nombre, string id, string codigo, string descripcion)
    {
        XNamespace ar = "urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2";
        var cac = GeneradorUbl.Cac;
        var cbc = GeneradorUbl.Cbc;

        var ahora = HoraPeru.DesdeUtc(DateTime.UtcNow);
        var documento = new XDocument(
            new XElement(ar + "ApplicationResponse",
                new XAttribute(XNamespace.Xmlns + "cac", cac),
                new XAttribute(XNamespace.Xmlns + "cbc", cbc),
                new XElement(cbc + "UBLVersionID", "2.0"),
                new XElement(cbc + "CustomizationID", "1.0"),
                new XElement(cbc + "ID", $"MOCK-{Guid.NewGuid():N}"),
                new XElement(cbc + "IssueDate", ahora.ToString("yyyy-MM-dd")),
                new XElement(cbc + "IssueTime", ahora.ToString("HH:mm:ss")),
                new XElement(cbc + "ResponseDate", ahora.ToString("yyyy-MM-dd")),
                new XElement(cbc + "ResponseTime", ahora.ToString("HH:mm:ss")),
                new XElement(cac + "DocumentResponse",
                    new XElement(cac + "Response",
                        new XElement(cbc + "ReferenceID", id),
                        new XElement(cbc + "ResponseCode", codigo),
                        new XElement(cbc + "Description", descripcion)),
                    new XElement(cac + "DocumentReference",
                        new XElement(cbc + "ID", id)))));

        using var memoria = new MemoryStream();
        documento.Save(memoria);
        return PaqueteSunat.Comprimir($"R-{nombre}", memoria.ToArray());
    }
}

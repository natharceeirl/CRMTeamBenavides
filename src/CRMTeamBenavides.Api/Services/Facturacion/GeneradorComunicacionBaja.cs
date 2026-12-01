using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Un documento dentro de una comunicación de baja: tipo (catálogo 01), serie, número y motivo.</summary>
public sealed record LineaBaja(string CodigoTipoDocumento, string Serie, int Numero, string Motivo);

/// <summary>
/// XML de la comunicación de baja (VoidedDocuments, UBL 2.0, versión 1.1 de SUNAT): da de baja
/// facturas ya aceptadas, una línea por documento con su motivo. Se envía con <c>sendSummary</c>
/// y devuelve un ticket, como el Resumen Diario. Sale sin firmar, con el
/// <c>ext:ExtensionContent</c> vacío para <see cref="FirmadorXml"/>.
/// </summary>
public static class GeneradorComunicacionBaja
{
    public static readonly XNamespace Voided = "urn:sunat:names:specification:ubl:peru:schema:xsd:VoidedDocuments-1";
    private static readonly XNamespace Sac = GeneradorResumenDiario.Sac;
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;
    private static readonly XNamespace Ext = GeneradorUbl.Ext;

    /// <param name="fechaReferencia">Fecha de emisión de los documentos a dar de baja.</param>
    /// <param name="fechaGeneracion">Fecha en que se genera la comunicación (la del identificador).</param>
    public static XmlDocument Generar(
        EmisorDocumento emisor, string identificador, DateOnly fechaReferencia, DateOnly fechaGeneracion, IReadOnlyList<LineaBaja> lineas)
    {
        if (lineas.Count == 0)
        {
            throw new ArgumentException("La comunicación de baja necesita al menos una línea.", nameof(lineas));
        }

        var raiz = new XElement(Voided + "VoidedDocuments",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ds", GeneradorUbl.Ds),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "sac", Sac),
            new XElement(Ext + "UBLExtensions",
                new XElement(Ext + "UBLExtension",
                    new XElement(Ext + "ExtensionContent"))),
            new XElement(Cbc + "UBLVersionID", "2.0"),
            new XElement(Cbc + "CustomizationID", "1.0"),
            new XElement(Cbc + "ID", identificador),
            new XElement(Cbc + "ReferenceDate", fechaReferencia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "IssueDate", fechaGeneracion.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Cac + "Signature",
                new XElement(Cbc + "ID", emisor.Ruc),
                new XElement(Cac + "SignatoryParty",
                    new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", emisor.Ruc)),
                    new XElement(Cac + "PartyName", new XElement(Cbc + "Name", emisor.RazonSocial))),
                new XElement(Cac + "DigitalSignatureAttachment",
                    new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#" + GeneradorUbl.IdFirma)))),
            new XElement(Cac + "AccountingSupplierParty",
                new XElement(Cbc + "CustomerAssignedAccountID", emisor.Ruc),
                new XElement(Cbc + "AdditionalAccountID", CatalogosSunat.DocRuc),
                new XElement(Cac + "Party",
                    new XElement(Cac + "PartyLegalEntity",
                        new XElement(Cbc + "RegistrationName", emisor.RazonSocial)))),
            lineas.Select((linea, indice) => Linea(linea, indice + 1)));

        using var memoria = new MemoryStream();
        var ajustes = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            NewLineChars = "\n",
            NewLineHandling = NewLineHandling.Replace
        };
        using (var escritor = XmlWriter.Create(memoria, ajustes))
        {
            new XDocument(new XDeclaration("1.0", "utf-8", null), raiz).Save(escritor);
        }

        memoria.Position = 0;
        return XmlSeguro.Cargar(memoria);
    }

    private static XElement Linea(LineaBaja linea, int numero) =>
        new(Sac + "VoidedDocumentsLine",
            new XElement(Cbc + "LineID", numero),
            new XElement(Cbc + "DocumentTypeCode", linea.CodigoTipoDocumento),
            new XElement(Sac + "DocumentSerialID", linea.Serie),
            new XElement(Sac + "DocumentNumberID", linea.Numero),
            new XElement(Sac + "VoidReasonDescription", linea.Motivo));
}

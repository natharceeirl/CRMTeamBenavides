using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Una boleta (o nota de boleta) como va en una línea del Resumen Diario.</summary>
public sealed record LineaResumen(
    string CodigoTipoDocumento,
    string Numeracion,
    string ReceptorTipoDocumento,
    string ReceptorNumeroDocumento,
    CondicionResumen Condicion,
    string Moneda,
    decimal Total,
    decimal Gravadas,
    decimal Exoneradas,
    decimal Inafectas,
    decimal Gratuitas,
    decimal Igv,
    decimal PorcentajeIgv = 18m);

/// <summary>
/// XML del Resumen Diario de boletas (SummaryDocuments, UBL 2.0, versión 1.1 de SUNAT): una
/// línea por boleta con su condición, total, importes por tipo de operación e IGV. Sale sin
/// firmar, con el <c>ext:ExtensionContent</c> vacío para <see cref="FirmadorXml"/>.
/// </summary>
public static class GeneradorResumenDiario
{
    public static readonly XNamespace Summary = "urn:sunat:names:specification:ubl:peru:schema:xsd:SummaryDocuments-1";
    public static readonly XNamespace Sac = "urn:sunat:names:specification:ubl:peru:schema:xsd:SunatAggregateComponents-1";
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;
    private static readonly XNamespace Ext = GeneradorUbl.Ext;

    /// <param name="fechaReferencia">Fecha de emisión de las boletas.</param>
    /// <param name="fechaGeneracion">Fecha en que se genera el resumen (la del identificador).</param>
    public static XmlDocument Generar(
        EmisorDocumento emisor, string identificador, DateOnly fechaReferencia, DateOnly fechaGeneracion, IReadOnlyList<LineaResumen> lineas)
    {
        if (lineas.Count == 0)
        {
            throw new ArgumentException("El resumen necesita al menos una línea.", nameof(lineas));
        }

        var raiz = new XElement(Summary + "SummaryDocuments",
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ds", GeneradorUbl.Ds),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XAttribute(XNamespace.Xmlns + "sac", Sac),
            new XElement(Ext + "UBLExtensions",
                new XElement(Ext + "UBLExtension",
                    new XElement(Ext + "ExtensionContent"))),
            new XElement(Cbc + "UBLVersionID", "2.0"),
            new XElement(Cbc + "CustomizationID", "1.1"),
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

    private static XElement Linea(LineaResumen linea, int numero)
    {
        var elemento = new XElement(Sac + "SummaryDocumentsLine",
            new XElement(Cbc + "LineID", numero),
            new XElement(Cbc + "DocumentTypeCode", linea.CodigoTipoDocumento),
            new XElement(Cbc + "ID", linea.Numeracion),
            new XElement(Cac + "AccountingCustomerParty",
                new XElement(Cbc + "CustomerAssignedAccountID", linea.ReceptorNumeroDocumento),
                new XElement(Cbc + "AdditionalAccountID", linea.ReceptorTipoDocumento)),
            new XElement(Cac + "Status", new XElement(Cbc + "ConditionCode", (int)linea.Condicion)),
            new XElement(Sac + "TotalAmount", new XAttribute("currencyID", linea.Moneda), Dos(linea.Total)));

        // Catálogo 11: 01 gravado, 02 exonerado, 03 inafecto, 05 gratuito.
        var pagos = new (decimal Monto, string Codigo)[]
        {
            (linea.Gravadas, "01"), (linea.Exoneradas, "02"), (linea.Inafectas, "03"), (linea.Gratuitas, "05")
        };
        var conMonto = pagos.Where(p => p.Monto > 0).ToList();
        if (conMonto.Count == 0)
        {
            conMonto.Add((0m, "01"));
        }
        foreach (var (monto, codigo) in conMonto)
        {
            elemento.Add(new XElement(Sac + "BillingPayment",
                new XElement(Cbc + "PaidAmount", new XAttribute("currencyID", linea.Moneda), Dos(monto)),
                new XElement(Cbc + "InstructionID", codigo)));
        }

        // SUNAT exige la tasa del IGV en cada línea (error 2992 sin ella).
        elemento.Add(new XElement(Cac + "TaxTotal",
            new XElement(Cbc + "TaxAmount", new XAttribute("currencyID", linea.Moneda), Dos(linea.Igv)),
            new XElement(Cac + "TaxSubtotal",
                new XElement(Cbc + "TaxableAmount", new XAttribute("currencyID", linea.Moneda), Dos(linea.Gravadas)),
                new XElement(Cbc + "TaxAmount", new XAttribute("currencyID", linea.Moneda), Dos(linea.Igv)),
                new XElement(Cac + "TaxCategory",
                    new XElement(Cbc + "Percent", Dos(linea.PorcentajeIgv)),
                    new XElement(Cac + "TaxScheme",
                        new XElement(Cbc + "ID", CatalogosSunat.Igv.Codigo),
                        new XElement(Cbc + "Name", CatalogosSunat.Igv.Nombre),
                        new XElement(Cbc + "TaxTypeCode", CatalogosSunat.Igv.CodigoInternacional))))));

        return elemento;
    }

    private static string Dos(decimal valor) =>
        decimal.Round(valor, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>
/// Lee de un Invoice firmado lo que pide su línea del Resumen Diario, para que el resumen
/// informe exactamente lo que se firmó.
/// </summary>
public static class LectorInvoice
{
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;

    public static LineaResumen LineaResumen(byte[] xmlFirmado, CondicionResumen condicion)
    {
        XDocument documento;
        using (var memoria = new MemoryStream(xmlFirmado, writable: false))
        using (var lector = XmlReader.Create(memoria, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
        {
            documento = XDocument.Load(lector);
        }

        var raiz = documento.Root ?? throw new InvalidOperationException("El XML firmado está vacío.");
        var cliente = raiz.Element(Cac + "AccountingCustomerParty")?.Element(Cac + "Party")?.Element(Cac + "PartyIdentification")?.Element(Cbc + "ID");

        var subtotales = (raiz.Element(Cac + "TaxTotal")?.Elements(Cac + "TaxSubtotal") ?? [])
            .Select(s => (
                Tributo: s.Element(Cac + "TaxCategory")?.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")?.Value,
                Base: Monto(s.Element(Cbc + "TaxableAmount")),
                Impuesto: Monto(s.Element(Cbc + "TaxAmount"))))
            .ToList();

        decimal BaseDe(CatalogosSunat.Tributo tributo) => subtotales.Where(s => s.Tributo == tributo.Codigo).Sum(s => s.Base);

        // La tasa del IGV, de la primera línea gravada (o gratuita gravada); si no hay, la general.
        var tasa = raiz.Elements(Cac + "InvoiceLine")
            .SelectMany(l => l.Descendants(Cac + "TaxCategory"))
            .Where(c => c.Element(Cac + "TaxScheme")?.Element(Cbc + "ID")?.Value is "1000" or "9996")
            .Select(c => c.Element(Cbc + "Percent"))
            .FirstOrDefault(p => p is not null && Monto(p) > 0);

        return new LineaResumen(
            raiz.Element(Cbc + "InvoiceTypeCode")?.Value ?? CatalogosSunat.TipoBoleta,
            raiz.Element(Cbc + "ID")?.Value ?? throw new InvalidOperationException("El XML firmado no tiene ID."),
            cliente?.Attribute("schemeID")?.Value ?? CatalogosSunat.DocVarios,
            cliente?.Value ?? CatalogosSunat.NumeroDocVarios,
            condicion,
            raiz.Element(Cbc + "DocumentCurrencyCode")?.Value ?? "PEN",
            Monto(raiz.Element(Cac + "LegalMonetaryTotal")?.Element(Cbc + "PayableAmount")),
            BaseDe(CatalogosSunat.Igv),
            BaseDe(CatalogosSunat.Exonerado),
            BaseDe(CatalogosSunat.Inafecto),
            BaseDe(CatalogosSunat.Gratuito),
            subtotales.Where(s => s.Tributo == CatalogosSunat.Igv.Codigo).Sum(s => s.Impuesto),
            tasa is null ? 18m : Monto(tasa));
    }

    private static decimal Monto(XElement? elemento) =>
        elemento is null ? 0m : decimal.Parse(elemento.Value, NumberStyles.Number, CultureInfo.InvariantCulture);
}

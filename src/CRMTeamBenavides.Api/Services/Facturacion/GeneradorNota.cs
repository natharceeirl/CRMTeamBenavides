using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Arma el XML UBL 2.1 de una nota de crédito (CreditNote) o de débito (DebitNote) según la
/// guía de SUNAT. Comparte proveedor, cliente, impuestos y formato con <see cref="GeneradorUbl"/>;
/// agrega <c>cac:DiscrepancyResponse</c> (motivo, catálogo 09/10) y <c>cac:BillingReference</c>
/// (documento afectado). Sale sin firmar, con un <c>ext:ExtensionContent</c> vacío para
/// <see cref="FirmadorXml"/>.
/// </summary>
public static class GeneradorNota
{
    public static readonly XNamespace CreditNote = "urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2";
    public static readonly XNamespace DebitNote = "urn:oasis:names:specification:ubl:schema:xsd:DebitNote-2";
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;
    private static readonly XNamespace Ext = GeneradorUbl.Ext;
    private static readonly XNamespace Ds = GeneradorUbl.Ds;

    public static XmlDocument Generar(DocumentoNota doc)
    {
        var esCredito = doc.Tipo == TipoComprobante.NotaCredito;
        if (!esCredito && doc.Tipo != TipoComprobante.NotaDebito)
        {
            throw new ArgumentException("Solo se generan notas de crédito y de débito.", nameof(doc));
        }

        var raizNs = esCredito ? CreditNote : DebitNote;
        var nombreRaiz = esCredito ? "CreditNote" : "DebitNote";
        var totales = doc.Totales;
        var moneda = doc.Moneda;

        // La nota de crédito usa LegalMonetaryTotal; la de débito, RequestedMonetaryTotal.
        var totalMonetario = new XElement(Cac + (esCredito ? "LegalMonetaryTotal" : "RequestedMonetaryTotal"),
            GeneradorUbl.Monto("LineExtensionAmount", totales.ValorVenta, moneda),
            GeneradorUbl.Monto("TaxInclusiveAmount", totales.ImporteTotal, moneda),
            GeneradorUbl.Monto("PayableAmount", totales.ImporteTotal, moneda));

        var raiz = new XElement(raizNs + nombreRaiz,
            new XAttribute(XNamespace.Xmlns + "cac", Cac),
            new XAttribute(XNamespace.Xmlns + "cbc", Cbc),
            new XAttribute(XNamespace.Xmlns + "ds", Ds),
            new XAttribute(XNamespace.Xmlns + "ext", Ext),
            new XElement(Ext + "UBLExtensions",
                new XElement(Ext + "UBLExtension",
                    new XElement(Ext + "ExtensionContent"))),
            new XElement(Cbc + "UBLVersionID", "2.1"),
            new XElement(Cbc + "CustomizationID", "2.0"),
            new XElement(Cbc + "ID", doc.Numeracion),
            new XElement(Cbc + "IssueDate", doc.FechaEmision.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            new XElement(Cbc + "IssueTime", doc.FechaEmision.ToString("HH:mm:ss", CultureInfo.InvariantCulture)),
            Leyendas(doc, totales),
            new XElement(Cbc + "DocumentCurrencyCode", moneda),
            new XElement(Cac + "DiscrepancyResponse",
                new XElement(Cbc + "ReferenceID", doc.NumeracionAfectada),
                new XElement(Cbc + "ResponseCode", doc.CodigoMotivo),
                new XElement(Cbc + "Description", doc.DescripcionMotivo)),
            new XElement(Cac + "BillingReference",
                new XElement(Cac + "InvoiceDocumentReference",
                    new XElement(Cbc + "ID", doc.NumeracionAfectada),
                    new XElement(Cbc + "DocumentTypeCode", doc.TipoDocumentoAfectado))),
            GeneradorUbl.FirmaReferencia(doc.Emisor),
            GeneradorUbl.Proveedor(doc.Emisor),
            GeneradorUbl.Cliente(doc.Receptor),
            GeneradorUbl.TotalImpuestos(totales, moneda),
            totalMonetario,
            doc.Lineas.Select(l => Linea(esCredito, l, moneda)));

        using var memoria = new MemoryStream();
        var ajustes = new XmlWriterSettings
        {
            Encoding = new System.Text.UTF8Encoding(false),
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

    private static IEnumerable<XElement> Leyendas(DocumentoNota doc, TotalesDocumento totales)
    {
        yield return GeneradorUbl.Leyenda(CatalogosSunat.LeyendaMontoEnLetras, MontoEnLetras.Convertir(totales.ImporteTotal, doc.Moneda));
    }

    private static XElement Linea(bool esCredito, LineaDocumento linea, string moneda)
    {
        var nombreLinea = esCredito ? "CreditNoteLine" : "DebitNoteLine";
        var nombreCantidad = esCredito ? "CreditedQuantity" : "DebitedQuantity";

        var item = new XElement(Cac + "Item", new XElement(Cbc + "Description", linea.Descripcion));
        if (!string.IsNullOrWhiteSpace(linea.CodigoInterno))
        {
            item.Add(new XElement(Cac + "SellersItemIdentification", new XElement(Cbc + "ID", linea.CodigoInterno)));
        }
        if (!string.IsNullOrWhiteSpace(linea.CodigoProductoSunat))
        {
            item.Add(new XElement(Cac + "CommodityClassification",
                new XElement(Cbc + "ItemClassificationCode", linea.CodigoProductoSunat)));
        }

        return new XElement(Cac + nombreLinea,
            new XElement(Cbc + "ID", linea.Orden),
            new XElement(Cbc + nombreCantidad,
                new XAttribute("unitCode", linea.CodigoUnidad),
                decimal.Round(linea.Cantidad, 10).ToString("0.##########", CultureInfo.InvariantCulture)),
            GeneradorUbl.Monto("LineExtensionAmount", linea.ValorVenta, moneda),
            new XElement(Cac + "PricingReference",
                new XElement(Cac + "AlternativeConditionPrice",
                    new XElement(Cbc + "PriceAmount", new XAttribute("currencyID", moneda), GeneradorUbl.Decimal10(linea.PrecioUnitario)),
                    new XElement(Cbc + "PriceTypeCode", CatalogosSunat.PrecioUnitarioConIgv))),
            new XElement(Cac + "TaxTotal",
                GeneradorUbl.Monto("TaxAmount", linea.Igv, moneda),
                new XElement(Cac + "TaxSubtotal",
                    GeneradorUbl.Monto("TaxableAmount", linea.ValorVenta, moneda),
                    GeneradorUbl.Monto("TaxAmount", linea.Igv, moneda),
                    new XElement(Cac + "TaxCategory",
                        new XElement(Cbc + "Percent", GeneradorUbl.Dos(linea.PorcentajeIgv)),
                        new XElement(Cbc + "TaxExemptionReasonCode", CatalogosSunat.CodigoAfectacion(linea.Afectacion)),
                        GeneradorUbl.EsquemaTributo(CatalogosSunat.TributoDe(linea.Afectacion))))),
            item,
            new XElement(Cac + "Price",
                new XElement(Cbc + "PriceAmount", new XAttribute("currencyID", moneda), GeneradorUbl.Decimal10(linea.ValorUnitario))));
    }
}

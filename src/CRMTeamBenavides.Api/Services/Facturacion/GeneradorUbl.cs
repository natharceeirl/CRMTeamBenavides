using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Arma el XML UBL 2.1 (Invoice) de una factura o una boleta según la guía de SUNAT. El
/// documento sale sin firmar, con un <c>ext:ExtensionContent</c> vacío donde
/// <see cref="FirmadorXml"/> pone la firma.
/// </summary>
public static class GeneradorUbl
{
    public static readonly XNamespace Invoice = "urn:oasis:names:specification:ubl:schema:xsd:Invoice-2";
    public static readonly XNamespace Cac = "urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2";
    public static readonly XNamespace Cbc = "urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2";
    public static readonly XNamespace Ext = "urn:oasis:names:specification:ubl:schema:xsd:CommonExtensionComponents-2";
    public static readonly XNamespace Ds = "http://www.w3.org/2000/09/xmldsig#";

    /// <summary>Id de <c>ds:Signature</c>; <c>cac:Signature</c> lo referencia como <c>#SignatureSP</c>.</summary>
    public const string IdFirma = "SignatureSP";
    internal const string PrefijoNotaOrdenServicio = "Orden de servicio: ";

    public static XmlDocument GenerarInvoice(DocumentoElectronico doc)
    {
        if (doc.Tipo is not (Domain.Entities.TipoComprobante.Factura or Domain.Entities.TipoComprobante.Boleta))
        {
            throw new ArgumentException("Invoice solo representa facturas y boletas.", nameof(doc));
        }

        var totales = doc.Totales;
        var moneda = doc.Moneda;

        var raiz = new XElement(Invoice + "Invoice",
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
            new XElement(Cbc + "InvoiceTypeCode",
                new XAttribute("listID", doc.CodigoTipoOperacion),
                doc.CodigoTipoDocumento),
            Leyendas(doc, totales),
            new XElement(Cbc + "DocumentCurrencyCode", moneda),
            new XElement(Cbc + "LineCountNumeric", doc.Lineas.Count),
            FirmaReferencia(doc.Emisor),
            Proveedor(doc.Emisor),
            Cliente(doc.Receptor),
            CondicionesPago(doc),
            DescuentoGlobal(doc.DescuentoGlobal, moneda),
            TotalImpuestos(totales, moneda),
            new XElement(Cac + "LegalMonetaryTotal",
                Monto("LineExtensionAmount", totales.ValorVenta, moneda),
                Monto("TaxInclusiveAmount", totales.ImporteTotal, moneda),
                Monto("PayableAmount", totales.ImporteTotal, moneda)),
            doc.Lineas.Select(l => Linea(l, moneda)));

        return ADocumentoXml(new XDocument(new XDeclaration("1.0", "utf-8", null), raiz));
    }

    private static IEnumerable<XElement> Leyendas(DocumentoElectronico doc, TotalesDocumento totales)
    {
        yield return Leyenda(CatalogosSunat.LeyendaMontoEnLetras, MontoEnLetras.Convertir(totales.ImporteTotal, doc.Moneda));

        if (doc.Lineas.Any(l => l.EsGratuita))
        {
            yield return Leyenda(CatalogosSunat.LeyendaTransferenciaGratuita, CatalogosSunat.TextoTransferenciaGratuita);
        }

        if (doc.Detraccion is not null)
        {
            yield return Leyenda(CatalogosSunat.LeyendaDetraccion, CatalogosSunat.TextoDetraccion);
        }

        if (!string.IsNullOrWhiteSpace(doc.NumeroOrdenServicio))
        {
            yield return new XElement(Cbc + "Note", PrefijoNotaOrdenServicio + doc.NumeroOrdenServicio.Trim());
        }
    }

    private static IEnumerable<XElement> CondicionesPago(DocumentoElectronico doc)
    {
        if (doc.Detraccion is { } detraccion)
        {
            yield return new XElement(Cac + "PaymentMeans",
                new XElement(Cbc + "ID", CatalogosSunat.PaymentTermsDetraccion),
                new XElement(Cbc + "PaymentMeansCode", detraccion.MedioPagoCodigo),
                new XElement(Cac + "PayeeFinancialAccount", new XElement(Cbc + "ID", detraccion.CuentaBanco)));
        }

        if (doc.CondicionPago == Domain.Entities.CondicionPagoComprobante.Credito)
        {
            yield return new XElement(Cac + "PaymentTerms",
                new XElement(Cbc + "ID", CatalogosSunat.PaymentTermsFormaPago),
                new XElement(Cbc + "PaymentMeansID", CatalogosSunat.FormaPagoCredito),
                Monto("Amount", doc.MontoNetoPendiente ?? (doc.Totales.ImporteTotal - (doc.Detraccion?.Monto ?? 0m)), doc.Moneda));

            foreach (var cuota in doc.Cuotas)
            {
                yield return new XElement(Cac + "PaymentTerms",
                    new XElement(Cbc + "ID", CatalogosSunat.PaymentTermsFormaPago),
                    new XElement(Cbc + "PaymentMeansID", CatalogosSunat.PrefijoCuota + cuota.Numero.ToString("D3", CultureInfo.InvariantCulture)),
                    Monto("Amount", cuota.Monto, doc.Moneda),
                    new XElement(Cbc + "PaymentDueDate", cuota.FechaVencimiento.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            }
        }
        else
        {
            yield return new XElement(Cac + "PaymentTerms",
                new XElement(Cbc + "ID", CatalogosSunat.PaymentTermsFormaPago),
                new XElement(Cbc + "PaymentMeansID", CatalogosSunat.FormaPagoContado));
        }

        if (doc.Detraccion is { } terminosDetraccion)
        {
            yield return new XElement(Cac + "PaymentTerms",
                new XElement(Cbc + "ID", CatalogosSunat.PaymentTermsDetraccion),
                // Código del bien/servicio sujeto a detracción (catálogo 54). Sin él SUNAT rechaza con 3127.
                new XElement(Cbc + "PaymentMeansID", terminosDetraccion.CodigoBienServicio),
                new XElement(Cbc + "PaymentPercent", Dos(terminosDetraccion.Porcentaje)),
                Monto("Amount", terminosDetraccion.Monto, doc.Moneda));
        }
    }

    internal static XElement Leyenda(string codigo, string texto) =>
        new(Cbc + "Note", new XAttribute("languageLocaleID", codigo), texto);

    internal static XElement FirmaReferencia(EmisorDocumento emisor) =>
        new(Cac + "Signature",
            new XElement(Cbc + "ID", emisor.Ruc),
            new XElement(Cac + "SignatoryParty",
                new XElement(Cac + "PartyIdentification", new XElement(Cbc + "ID", emisor.Ruc)),
                new XElement(Cac + "PartyName", new XElement(Cbc + "Name", emisor.RazonSocial))),
            new XElement(Cac + "DigitalSignatureAttachment",
                new XElement(Cac + "ExternalReference", new XElement(Cbc + "URI", "#" + IdFirma))));

    internal static XElement Proveedor(EmisorDocumento emisor)
    {
        var direccion = new XElement(Cac + "RegistrationAddress");
        if (!string.IsNullOrWhiteSpace(emisor.Ubigeo))
        {
            direccion.Add(new XElement(Cbc + "ID", emisor.Ubigeo));
        }
        direccion.Add(new XElement(Cbc + "AddressTypeCode", emisor.CodigoEstablecimiento));
        if (!string.IsNullOrWhiteSpace(emisor.DireccionFiscal))
        {
            direccion.Add(new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", emisor.DireccionFiscal)));
        }
        direccion.Add(new XElement(Cac + "Country", new XElement(Cbc + "IdentificationCode", "PE")));

        var party = new XElement(Cac + "Party",
            new XElement(Cac + "PartyIdentification",
                new XElement(Cbc + "ID", new XAttribute("schemeID", CatalogosSunat.DocRuc), emisor.Ruc)));

        if (!string.IsNullOrWhiteSpace(emisor.NombreComercial))
        {
            party.Add(new XElement(Cac + "PartyName", new XElement(Cbc + "Name", emisor.NombreComercial)));
        }

        party.Add(new XElement(Cac + "PartyLegalEntity",
            new XElement(Cbc + "RegistrationName", emisor.RazonSocial),
            direccion));

        return new XElement(Cac + "AccountingSupplierParty", party);
    }

    internal static XElement Cliente(ReceptorDocumento receptor)
    {
        var entidad = new XElement(Cac + "PartyLegalEntity",
            new XElement(Cbc + "RegistrationName", receptor.RazonSocial));

        if (!string.IsNullOrWhiteSpace(receptor.Direccion))
        {
            entidad.Add(new XElement(Cac + "RegistrationAddress",
                new XElement(Cac + "AddressLine", new XElement(Cbc + "Line", receptor.Direccion))));
        }

        return new XElement(Cac + "AccountingCustomerParty",
            new XElement(Cac + "Party",
                new XElement(Cac + "PartyIdentification",
                    new XElement(Cbc + "ID", new XAttribute("schemeID", receptor.TipoDocumento), receptor.NumeroDocumento)),
                entidad));
    }

    internal static XElement? DescuentoGlobal(DescuentoGlobalDocumento? descuento, string moneda)
    {
        if (descuento is null || descuento.MontoBase <= 0m)
        {
            return null;
        }

        return new XElement(Cac + "AllowanceCharge",
            new XElement(Cbc + "ChargeIndicator", "false"),
            new XElement(Cbc + "AllowanceChargeReasonCode",
                new XAttribute("listAgencyName", "PE:SUNAT"),
                new XAttribute("listName", "Cargo/descuento"),
                new XAttribute("listURI", CatalogosSunat.UriCatalogo53),
                descuento.Codigo),
            new XElement(Cbc + "MultiplierFactorNumeric",
                decimal.Round(descuento.Factor, 5, MidpointRounding.AwayFromZero).ToString("0.00000", CultureInfo.InvariantCulture)),
            Monto("Amount", descuento.MontoBase, moneda),
            Monto("BaseAmount", descuento.BaseBruta, moneda));
    }

    internal static XElement TotalImpuestos(TotalesDocumento totales, string moneda)
    {
        var total = new XElement(Cac + "TaxTotal", Monto("TaxAmount", totales.Igv, moneda));

        if (totales.Gravadas > 0 || (totales.Exoneradas == 0 && totales.Inafectas == 0 && totales.Gratuitas == 0))
        {
            total.Add(SubtotalImpuesto(totales.Gravadas, totales.Igv, CatalogosSunat.Igv, moneda));
        }
        if (totales.Exoneradas > 0)
        {
            total.Add(SubtotalImpuesto(totales.Exoneradas, 0m, CatalogosSunat.Exonerado, moneda));
        }
        if (totales.Inafectas > 0)
        {
            total.Add(SubtotalImpuesto(totales.Inafectas, 0m, CatalogosSunat.Inafecto, moneda));
        }
        if (totales.Gratuitas > 0)
        {
            // El IGV de lo gratuito se informa aquí pero no entra al TaxAmount del documento.
            total.Add(SubtotalImpuesto(totales.Gratuitas, totales.IgvGratuitas, CatalogosSunat.Gratuito, moneda));
        }

        return total;
    }

    private static XElement SubtotalImpuesto(decimal baseImponible, decimal impuesto, CatalogosSunat.Tributo tributo, string moneda) =>
        new(Cac + "TaxSubtotal",
            Monto("TaxableAmount", baseImponible, moneda),
            Monto("TaxAmount", impuesto, moneda),
            new XElement(Cac + "TaxCategory", EsquemaTributo(tributo)));

    internal static XElement EsquemaTributo(CatalogosSunat.Tributo tributo) =>
        new(Cac + "TaxScheme",
            new XElement(Cbc + "ID", tributo.Codigo),
            new XElement(Cbc + "Name", tributo.Nombre),
            new XElement(Cbc + "TaxTypeCode", tributo.CodigoInternacional));

    private static XElement Linea(LineaDocumento linea, string moneda)
    {
        // En una gratuita el precio cobrado es 0 y el valor referencial va con el código 02.
        var precioReferencia = linea.EsGratuita
            ? Precio(linea.ValorUnitario, CatalogosSunat.ValorReferencialGratuito, moneda)
            : Precio(linea.PrecioUnitario, CatalogosSunat.PrecioUnitarioConIgv, moneda);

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

        if (!string.IsNullOrWhiteSpace(linea.PlacaVehiculo))
        {
            item.Add(new XElement(Cac + "AdditionalItemProperty",
                new XElement(Cbc + "Name", "Número de Placa"),
                new XElement(Cbc + "NameCode", CatalogosSunat.AtributoNumeroPlaca),
                new XElement(Cbc + "Value", linea.PlacaVehiculo)));
        }

        return new XElement(Cac + "InvoiceLine",
            new XElement(Cbc + "ID", linea.Orden),
            new XElement(Cbc + "InvoicedQuantity",
                new XAttribute("unitCode", linea.CodigoUnidad),
                decimal.Round(linea.Cantidad, 10).ToString("0.##########", CultureInfo.InvariantCulture)),
            Monto("LineExtensionAmount", linea.ValorVenta, moneda),
            new XElement(Cac + "PricingReference",
                new XElement(Cac + "AlternativeConditionPrice", precioReferencia)),
            new XElement(Cac + "TaxTotal",
                Monto("TaxAmount", linea.Igv, moneda),
                new XElement(Cac + "TaxSubtotal",
                    Monto("TaxableAmount", linea.ValorVenta, moneda),
                    Monto("TaxAmount", linea.Igv, moneda),
                    new XElement(Cac + "TaxCategory",
                        new XElement(Cbc + "Percent", Dos(linea.PorcentajeIgv)),
                        new XElement(Cbc + "TaxExemptionReasonCode", CatalogosSunat.CodigoAfectacion(linea.Afectacion)),
                        EsquemaTributo(CatalogosSunat.TributoDe(linea.Afectacion))))),
            item,
            new XElement(Cac + "Price",
                new XElement(Cbc + "PriceAmount", new XAttribute("currencyID", moneda),
                    linea.EsGratuita ? "0.00" : Decimal10(linea.ValorUnitario))));
    }

    private static IEnumerable<XElement> Precio(decimal monto, string tipoPrecio, string moneda)
    {
        yield return new XElement(Cbc + "PriceAmount", new XAttribute("currencyID", moneda), Decimal10(monto));
        yield return new XElement(Cbc + "PriceTypeCode", tipoPrecio);
    }

    internal static XElement Monto(string nombre, decimal monto, string moneda) =>
        new(Cbc + nombre, new XAttribute("currencyID", moneda), Dos(monto));

    internal static string Dos(decimal valor) =>
        decimal.Round(valor, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    internal static string Decimal10(decimal valor) =>
        decimal.Round(valor, 10, MidpointRounding.AwayFromZero).ToString("0.00########", CultureInfo.InvariantCulture);

    /// <summary>
    /// Pasa el XML a <see cref="XmlDocument"/> conservando los espacios: la firma se calcula
    /// sobre este documento y cualquier cambio de formato después de firmar la invalida.
    /// </summary>
    internal static XmlDocument ADocumentoXml(XDocument documento)
    {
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
            documento.Save(escritor);
        }

        memoria.Position = 0;
        return XmlSeguro.Cargar(memoria);
    }
}

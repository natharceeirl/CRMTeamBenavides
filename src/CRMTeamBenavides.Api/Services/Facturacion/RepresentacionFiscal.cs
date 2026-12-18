using System.Xml;
using System.Xml.Linq;
using CRMTeamBenavides.Api.Features.Facturacion;
using static CRMTeamBenavides.Api.Services.Facturacion.GeneradorUbl;

namespace CRMTeamBenavides.Api.Services.Facturacion;

internal static class RepresentacionFiscal
{
    internal static RepresentacionFiscalResponse Leer(byte[] xmlFirmado, string? estadoDocumento = null)
    {
        using var memoria = new MemoryStream(xmlFirmado);
        var raiz = XDocument.Load(memoria).Root;
        if (raiz?.Name != Invoice + "Invoice")
        {
            throw new InvalidDataException("El XML no corresponde a una factura o boleta.");
        }

        var numeracion = TextoRequerido(raiz, Cbc + "ID").Split('-', 2);
        if (numeracion.Length != 2)
        {
            throw new InvalidDataException("El XML no tiene serie y correlativo.");
        }

        var digest = raiz.Descendants(Ds + "Signature").SingleOrDefault()?
            .Element(Ds + "SignedInfo")?.Element(Ds + "Reference")?.Element(Ds + "DigestValue")?.Value;
        if (string.IsNullOrWhiteSpace(digest))
        {
            throw new InvalidDataException("El XML no tiene valor resumen de firma.");
        }

        var impuestos = raiz.Element(Cac + "TaxTotal");
        var condiciones = raiz.Elements(Cac + "PaymentTerms").ToList();
        var formaPago = condiciones.FirstOrDefault(c => EsCondicion(c, CatalogosSunat.PaymentTermsFormaPago));
        var cuotas = condiciones.Where(c => EsCondicion(c, CatalogosSunat.PaymentTermsFormaPago))
            .Select(c => (Elemento: c, Codigo: Texto(c, Cbc + "PaymentMeansID")))
            .Where(c => c.Codigo?.StartsWith(CatalogosSunat.PrefijoCuota, StringComparison.Ordinal) == true)
            .Select(c => new CuotaRepresentacionFiscal(
                c.Codigo![CatalogosSunat.PrefijoCuota.Length..],
                TextoRequerido(c.Elemento, Cbc + "PaymentDueDate"),
                MontoRequerido(c.Elemento, Cbc + "Amount")))
            .ToList();
        var detraccion = condiciones.FirstOrDefault(c => EsCondicion(c, CatalogosSunat.PaymentTermsDetraccion));
        var cuenta = raiz.Elements(Cac + "PaymentMeans").FirstOrDefault(c => EsCondicion(c, CatalogosSunat.PaymentTermsDetraccion))
            ?.Element(Cac + "PayeeFinancialAccount");
        var ordenServicio = raiz.Elements(Cbc + "Note").FirstOrDefault(n =>
            n.Value.StartsWith(PrefijoNotaOrdenServicio, StringComparison.Ordinal));
        var forma = Texto(formaPago, Cbc + "PaymentMeansID") ?? CatalogosSunat.FormaPagoContado;
        var gravadas = BaseImponible(impuestos, CatalogosSunat.Igv.Codigo);
        var igvTexto = TextoRequerido(impuestos, Cbc + "TaxAmount");
        var descuentoGlobal = LeerDescuentoGlobal(raiz, gravadas, XmlConvert.ToDecimal(igvTexto));

        return new RepresentacionFiscalResponse(
            TipoDocumento: TextoRequerido(raiz, Cbc + "InvoiceTypeCode"),
            Serie: numeracion[0],
            Numero: numeracion[1],
            FechaEmision: TextoRequerido(raiz, Cbc + "IssueDate"),
            Moneda: TextoRequerido(raiz, Cbc + "DocumentCurrencyCode"),
            Emisor: LeerParte(raiz.Element(Cac + "AccountingSupplierParty"), CatalogosSunat.DocRuc),
            Receptor: LeerParte(raiz.Element(Cac + "AccountingCustomerParty")),
            NumeroOrdenServicio: ordenServicio?.Value[PrefijoNotaOrdenServicio.Length..],
            Lineas: raiz.Elements(Cac + "InvoiceLine").Select(LeerLinea).ToList(),
            Gravadas: gravadas,
            Exoneradas: BaseImponible(impuestos, CatalogosSunat.Exonerado.Codigo),
            Inafectas: BaseImponible(impuestos, CatalogosSunat.Inafecto.Codigo),
            Gratuitas: BaseImponible(impuestos, CatalogosSunat.Gratuito.Codigo),
            Igv: igvTexto,
            Total: TextoRequerido(raiz.Element(Cac + "LegalMonetaryTotal"), Cbc + "PayableAmount"),
            ImporteEnLetras: raiz.Elements(Cbc + "Note").FirstOrDefault(n =>
                (string?)n.Attribute("languageLocaleID") == CatalogosSunat.LeyendaMontoEnLetras)?.Value ?? string.Empty,
            FormaPago: forma,
            NetoPendiente: forma == CatalogosSunat.FormaPagoCredito ? MontoRequerido(formaPago, Cbc + "Amount") : null,
            Cuotas: cuotas,
            Detraccion: detraccion is null ? null : new DetraccionRepresentacionFiscal(
                TextoRequerido(detraccion, Cbc + "PaymentMeansID"),
                MontoRequerido(detraccion, Cbc + "PaymentPercent"),
                MontoRequerido(detraccion, Cbc + "Amount"),
                TextoRequerido(cuenta, Cbc + "ID")),
            DigestValue: digest,
            EstadoDocumento: estadoDocumento,
            DescuentoGlobal: descuentoGlobal);
    }

    private static DescuentoRepresentacionFiscal? LeerDescuentoGlobal(
        XElement raiz, decimal gravadasNetas, decimal igvNeto)
    {
        var elemento = raiz.Elements(Cac + "AllowanceCharge").FirstOrDefault(a =>
            string.Equals(Texto(a, Cbc + "ChargeIndicator"), "false", StringComparison.OrdinalIgnoreCase)
            && Texto(a, Cbc + "AllowanceChargeReasonCode") == CatalogosSunat.DescuentoGlobalAfectaBase);
        if (elemento is null)
        {
            return null;
        }

        var codigo = TextoRequerido(elemento, Cbc + "AllowanceChargeReasonCode");
        var baseBruta = MontoRequerido(elemento, Cbc + "BaseAmount");
        var factor = MontoRequerido(elemento, Cbc + "MultiplierFactorNumeric");
        var montoBase = MontoRequerido(elemento, Cbc + "Amount");

        var gravadoBrutoConIgv = 0m;
        foreach (var linea in raiz.Elements(Cac + "InvoiceLine"))
        {
            var precio = linea.Element(Cac + "PricingReference")?.Element(Cac + "AlternativeConditionPrice");
            if (Texto(precio, Cbc + "PriceTypeCode") == CatalogosSunat.ValorReferencialGratuito)
            {
                continue;
            }

            var tributo = linea.Element(Cac + "TaxTotal")?.Elements(Cac + "TaxSubtotal")
                .Select(s => Texto(s.Element(Cac + "TaxCategory")?.Element(Cac + "TaxScheme"), Cbc + "ID"))
                .FirstOrDefault();
            if (tributo != CatalogosSunat.Igv.Codigo)
            {
                continue;
            }

            gravadoBrutoConIgv += MontoRequerido(linea, Cbc + "LineExtensionAmount")
                + MontoRequerido(linea.Element(Cac + "TaxTotal"), Cbc + "TaxAmount");
        }

        var montoConIgv = decimal.Round(gravadoBrutoConIgv - (gravadasNetas + igvNeto), 2, MidpointRounding.AwayFromZero);
        if (montoConIgv < montoBase)
        {
            montoConIgv = montoBase;
        }
        var montoIgv = decimal.Round(montoConIgv - montoBase, 2, MidpointRounding.AwayFromZero);
        return new DescuentoRepresentacionFiscal(codigo, baseBruta, factor, montoBase, montoIgv, montoConIgv);
    }

    private static ParteRepresentacionFiscal LeerParte(XElement? parte, string? tipo = null)
    {
        var datos = parte?.Element(Cac + "Party");
        var identificacion = datos?.Element(Cac + "PartyIdentification")?.Element(Cbc + "ID");
        var entidad = datos?.Element(Cac + "PartyLegalEntity");
        return new ParteRepresentacionFiscal(
            tipo ?? (string?)identificacion?.Attribute("schemeID") ?? string.Empty,
            identificacion?.Value ?? throw new InvalidDataException("Falta la identificación del emisor o receptor."),
            TextoRequerido(entidad, Cbc + "RegistrationName"),
            Texto(entidad?.Element(Cac + "RegistrationAddress")?.Element(Cac + "AddressLine"), Cbc + "Line"));
    }

    private static LineaRepresentacionFiscal LeerLinea(XElement linea)
    {
        var item = linea.Element(Cac + "Item");
        var placa = item?.Elements(Cac + "AdditionalItemProperty").FirstOrDefault(p =>
            Texto(p, Cbc + "NameCode") == CatalogosSunat.AtributoNumeroPlaca);
        var cantidad = linea.Element(Cbc + "InvoicedQuantity");
        var precio = linea.Element(Cac + "PricingReference")?.Element(Cac + "AlternativeConditionPrice");
        var gratis = Texto(precio, Cbc + "PriceTypeCode") == CatalogosSunat.ValorReferencialGratuito;
        var igv = gratis ? 0m : MontoRequerido(linea.Element(Cac + "TaxTotal"), Cbc + "TaxAmount");
        return new LineaRepresentacionFiscal(
            TextoRequerido(item, Cbc + "Description"),
            cantidad?.Value ?? throw new InvalidDataException("Falta la cantidad de una línea del comprobante."),
            (string?)cantidad.Attribute("unitCode"),
            Texto(placa, Cbc + "Value"),
            MontoRequerido(linea.Element(Cac + "Price"), Cbc + "PriceAmount"),
            igv,
            gratis ? 0m : MontoRequerido(linea, Cbc + "LineExtensionAmount") + igv,
            gratis);
    }

    private static decimal BaseImponible(XElement? impuestos, string codigo)
    {
        var subtotal = impuestos?.Elements(Cac + "TaxSubtotal").FirstOrDefault(s =>
            Texto(s.Element(Cac + "TaxCategory")?.Element(Cac + "TaxScheme"), Cbc + "ID") == codigo);
        return subtotal is null ? 0m : MontoRequerido(subtotal, Cbc + "TaxableAmount");
    }

    private static bool EsCondicion(XElement elemento, string id) => Texto(elemento, Cbc + "ID") == id;

    private static string? Texto(XElement? elemento, XName nombre) => elemento?.Element(nombre)?.Value;

    private static string TextoRequerido(XElement? elemento, XName nombre) =>
        Texto(elemento, nombre) ?? throw new InvalidDataException($"Falta el campo {nombre.LocalName} en el XML.");

    private static decimal MontoRequerido(XElement? elemento, XName nombre) =>
        XmlConvert.ToDecimal(TextoRequerido(elemento, nombre));
}

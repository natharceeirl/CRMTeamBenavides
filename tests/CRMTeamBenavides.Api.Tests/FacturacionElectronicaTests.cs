using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Domain.Entities;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>Certificados autofirmados para firmar en las pruebas (nunca el real del cliente).</summary>
internal static class CertificadoDePrueba
{
    public const string Password = "clave-de-prueba";

    public static byte[] Pfx(DateTimeOffset? desde = null, DateTimeOffset? hasta = null)
    {
        using var rsa = RSA.Create(2048);
        var solicitud = new CertificateRequest(
            "CN=TEAM BENAVIDES PRUEBA, SERIALNUMBER=20123456789", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificado = solicitud.CreateSelfSigned(
            desde ?? DateTimeOffset.UtcNow.AddDays(-1), hasta ?? DateTimeOffset.UtcNow.AddYears(1));
        return certificado.Export(X509ContentType.Pfx, Password);
    }

    public static X509Certificate2 Cargar(byte[] pfx) =>
        X509CertificateLoader.LoadPkcs12(pfx, Password, X509KeyStorageFlags.EphemeralKeySet);

    public static X509Certificate2 Crear() => Cargar(Pfx());
}

/// <summary>Núcleo del facturador: XML UBL 2.1, firma, paquete, CDR y SUNAT simulado (Paso 2).</summary>
public class FacturacionElectronicaTests
{
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;

    // --- Importe en letras ---

    [Theory]
    [InlineData("0", "CERO CON 00/100 SOLES")]
    [InlineData("1", "UNO CON 00/100 SOLES")]
    [InlineData("21", "VEINTIUNO CON 00/100 SOLES")]
    [InlineData("100", "CIEN CON 00/100 SOLES")]
    [InlineData("118", "CIENTO DIECIOCHO CON 00/100 SOLES")]
    [InlineData("1001.50", "MIL UNO CON 50/100 SOLES")]
    [InlineData("21000", "VEINTIÚN MIL CON 00/100 SOLES")]
    [InlineData("31416.07", "TREINTA Y UN MIL CUATROCIENTOS DIECISÉIS CON 07/100 SOLES")]
    [InlineData("1000000", "UN MILLÓN CON 00/100 SOLES")]
    [InlineData("2531999.99", "DOS MILLONES QUINIENTOS TREINTA Y UN MIL NOVECIENTOS NOVENTA Y NUEVE CON 99/100 SOLES")]
    public void MontoEnLetras_Soles(string monto, string esperado)
    {
        Assert.Equal(esperado, MontoEnLetras.Convertir(decimal.Parse(monto, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void MontoEnLetras_Dolares()
    {
        Assert.Equal("DOSCIENTOS CON 10/100 DÓLARES AMERICANOS", MontoEnLetras.Convertir(200.10m, "USD"));
    }

    // --- XML UBL 2.1 ---

    [Theory]
    [InlineData(TipoComprobante.Factura, "f73878ed53331d91e8d8e9bd77ec1f6c82bd8887746c85a4bad65039546c3874")]
    [InlineData(TipoComprobante.Boleta, "51706057bde8024a937af293f7089ddb7a9babc44ed2093335c65e0488aca755")]
    public void Invoice_ContadoSinDetraccion_ConservaXmlCompleto(TipoComprobante tipo, string hashEsperado)
    {
        var documento = Documento(Gravada(100m, 18m)) with
        {
            Tipo = tipo,
            Serie = tipo == TipoComprobante.Factura ? "F001" : "B001"
        };
        var generado = GeneradorUbl.GenerarInvoice(documento);
        var raiz = Parse(generado).Root!;
        var formaPago = Assert.Single(raiz.Elements(Cac + "PaymentTerms"));

        Assert.Equal(new[] { Cbc + "ID", Cbc + "PaymentMeansID" }, formaPago.Elements().Select(e => e.Name));
        Assert.Equal("FormaPago", formaPago.Element(Cbc + "ID")!.Value);
        Assert.Equal("Contado", formaPago.Element(Cbc + "PaymentMeansID")!.Value);
        Assert.Empty(raiz.Elements(Cac + "PaymentMeans"));
        Assert.DoesNotContain(raiz.Elements(Cbc + "Note"), n => n.Attribute("languageLocaleID")!.Value == "2006");
        Assert.Equal("0101", raiz.Element(Cbc + "InvoiceTypeCode")!.Attribute("listID")!.Value);

        // Huella del XML completo generado antes de incorporar detracción y crédito.
        Assert.Equal(hashEsperado, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(generado.OuterXml))));
    }

    [Fact]
    public void Invoice_Credito_EmiteMontoPendienteYDosCuotas()
    {
        var documento = Documento(Gravada(100m, 18m)) with
        {
            CondicionPago = CondicionPagoComprobante.Credito,
            MontoNetoPendiente = 118m,
            Cuotas = [new(1, 50m, new DateOnly(2026, 12, 30)), new(2, 68m, new DateOnly(2027, 1, 30))]
        };

        var raiz = Parse(GeneradorUbl.GenerarInvoice(documento)).Root!;
        var terminos = raiz.Elements(Cac + "PaymentTerms").ToList();

        Assert.Equal(new[] { "Credito", "Cuota001", "Cuota002" }, terminos.Select(t => t.Element(Cbc + "PaymentMeansID")!.Value));
        Assert.All(terminos, t =>
        {
            Assert.Equal("FormaPago", t.Element(Cbc + "ID")!.Value);
            Assert.Equal("PEN", t.Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);
        });
        Assert.Equal(new[] { "118.00", "50.00", "68.00" }, terminos.Select(t => t.Element(Cbc + "Amount")!.Value));
        Assert.Null(terminos[0].Element(Cbc + "PaymentDueDate"));
        Assert.Equal("2026-12-30", terminos[1].Element(Cbc + "PaymentDueDate")!.Value);
        Assert.Equal("2027-01-30", terminos[2].Element(Cbc + "PaymentDueDate")!.Value);
        Assert.Empty(raiz.Elements(Cac + "PaymentMeans"));
        Assert.DoesNotContain(raiz.Elements(Cbc + "Note"), n => n.Attribute("languageLocaleID")!.Value == "2006");
    }

    [Theory]
    [InlineData(CondicionPagoComprobante.Contado)]
    [InlineData(CondicionPagoComprobante.Credito)]
    public void Invoice_Detraccion_EmiteOperacionLeyendaCuentaYTerminosEnOrden(CondicionPagoComprobante condicion)
    {
        var documento = Documento(Gravada(100m, 18m)) with
        {
            CodigoTipoOperacion = "1001",
            Detraccion = new("020", 12m, 14.16m, "CUENTA-BN-DE-PRUEBA", "001"),
            CondicionPago = condicion,
            MontoNetoPendiente = condicion == CondicionPagoComprobante.Credito ? 103.84m : null,
            Cuotas = condicion == CondicionPagoComprobante.Credito
                ? [new(1, 50m, new DateOnly(2026, 12, 30)), new(2, 53.84m, new DateOnly(2027, 1, 30))] : []
        };

        var raiz = Parse(GeneradorUbl.GenerarInvoice(documento)).Root!;
        Assert.Equal("1001", raiz.Element(Cbc + "InvoiceTypeCode")!.Attribute("listID")!.Value);
        Assert.Equal("Operación sujeta a detracción", raiz.Elements(Cbc + "Note")
            .Single(n => n.Attribute("languageLocaleID")!.Value == "2006").Value);

        var medio = Assert.Single(raiz.Elements(Cac + "PaymentMeans"));
        Assert.Equal("Detraccion", medio.Element(Cbc + "ID")!.Value);
        Assert.Equal("001", medio.Element(Cbc + "PaymentMeansCode")!.Value);
        Assert.Equal("CUENTA-BN-DE-PRUEBA", medio.Element(Cac + "PayeeFinancialAccount")!.Element(Cbc + "ID")!.Value);

        var terminos = raiz.Elements(Cac + "PaymentTerms").ToList();
        Assert.Equal(condicion == CondicionPagoComprobante.Credito ? 4 : 2, terminos.Count);
        Assert.Equal("FormaPago", terminos[0].Element(Cbc + "ID")!.Value);
        Assert.Equal(condicion.ToString(), terminos[0].Element(Cbc + "PaymentMeansID")!.Value);
        if (condicion == CondicionPagoComprobante.Credito)
        {
            Assert.Equal("103.84", terminos[0].Element(Cbc + "Amount")!.Value);
            Assert.Equal(new[] { "Cuota001", "Cuota002" }, terminos.Skip(1).Take(2).Select(t => t.Element(Cbc + "PaymentMeansID")!.Value));
        }
        Assert.Equal("Detraccion", terminos[^1].Element(Cbc + "ID")!.Value);
        Assert.Equal("020", terminos[^1].Element(Cbc + "PaymentMeansID")!.Value);
        Assert.Equal("12.00", terminos[^1].Element(Cbc + "PaymentPercent")!.Value);
        Assert.Equal("14.16", terminos[^1].Element(Cbc + "Amount")!.Value);
        Assert.Equal("PEN", terminos[^1].Element(Cbc + "Amount")!.Attribute("currencyID")!.Value);

        var bloquePago = raiz.Elements().SkipWhile(e => e.Name != Cac + "AccountingCustomerParty").Skip(1)
            .TakeWhile(e => e.Name != Cac + "TaxTotal").ToList();
        Assert.Equal(new[] { medio }.Concat(terminos), bloquePago);
    }

    [Fact]
    public void Invoice_FacturaGravada_LlevaNumeracionTotalesYLeyenda()
    {
        var xml = Parse(GeneradorUbl.GenerarInvoice(Documento(Gravada(100m, 18m, cantidad: 2))));
        var raiz = xml.Root!;

        Assert.Equal("F001-1", raiz.Element(Cbc + "ID")!.Value);
        Assert.Equal("2026-11-30", raiz.Element(Cbc + "IssueDate")!.Value);
        Assert.Equal("10:15:00", raiz.Element(Cbc + "IssueTime")!.Value);
        var tipo = raiz.Element(Cbc + "InvoiceTypeCode")!;
        Assert.Equal("01", tipo.Value);
        Assert.Equal("0101", tipo.Attribute("listID")!.Value);
        Assert.Equal("CIENTO DIECIOCHO CON 00/100 SOLES",
            raiz.Elements(Cbc + "Note").Single(n => n.Attribute("languageLocaleID")!.Value == "1000").Value);

        Assert.Equal("18.00", raiz.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        var totales = raiz.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Equal("100.00", totales.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("118.00", totales.Element(Cbc + "TaxInclusiveAmount")!.Value);
        Assert.Equal("118.00", totales.Element(Cbc + "PayableAmount")!.Value);

        var linea = raiz.Element(Cac + "InvoiceLine")!;
        Assert.Equal("2", linea.Element(Cbc + "InvoicedQuantity")!.Value);
        Assert.Equal("NIU", linea.Element(Cbc + "InvoicedQuantity")!.Attribute("unitCode")!.Value);
        Assert.Equal("59.00", linea.Descendants(Cbc + "PriceTypeCode").Single().ElementsBeforeSelf(Cbc + "PriceAmount").Single().Value);
        Assert.Equal("50.00", linea.Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value);
        Assert.Equal("10", linea.Descendants(Cbc + "TaxExemptionReasonCode").Single().Value);
        Assert.Equal("1000", linea.Descendants(Cac + "TaxScheme").Single().Element(Cbc + "ID")!.Value);

        // El receptor con RUC y el emisor con su código de establecimiento.
        Assert.Equal("6", raiz.Element(Cac + "AccountingCustomerParty")!.Descendants(Cbc + "ID").First().Attribute("schemeID")!.Value);
        Assert.Equal("0000", raiz.Element(Cac + "AccountingSupplierParty")!.Descendants(Cbc + "AddressTypeCode").Single().Value);
    }

    [Fact]
    public void Invoice_LineaGratuita_PrecioCeroValorReferencialYLeyenda1002()
    {
        var gratuita = Linea(TipoAfectacionIgv.GravadoBonificaciones, valorVenta: 50m, igv: 9m);
        var xml = Parse(GeneradorUbl.GenerarInvoice(Documento(Gravada(100m, 18m), gratuita)));
        var raiz = xml.Root!;

        Assert.Contains(raiz.Elements(Cbc + "Note"), n => n.Attribute("languageLocaleID")!.Value == "1002");

        // Lo gratuito no entra al total ni al IGV del documento, pero se informa con 9996.
        Assert.Equal("18.00", raiz.Element(Cac + "TaxTotal")!.Element(Cbc + "TaxAmount")!.Value);
        Assert.Equal("118.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
        var subtotalGratuito = raiz.Element(Cac + "TaxTotal")!.Elements(Cac + "TaxSubtotal")
            .Single(s => s.Descendants(Cac + "TaxScheme").Single().Element(Cbc + "ID")!.Value == "9996");
        Assert.Equal("50.00", subtotalGratuito.Element(Cbc + "TaxableAmount")!.Value);
        Assert.Equal("9.00", subtotalGratuito.Element(Cbc + "TaxAmount")!.Value);

        var linea = raiz.Elements(Cac + "InvoiceLine").ElementAt(1);
        Assert.Equal("0.00", linea.Element(Cac + "Price")!.Element(Cbc + "PriceAmount")!.Value);
        Assert.Equal("02", linea.Descendants(Cbc + "PriceTypeCode").Single().Value);
        Assert.Equal("15", linea.Descendants(Cbc + "TaxExemptionReasonCode").Single().Value);
    }

    [Fact]
    public void Invoice_ExoneradoEInafecto_LlevanSusTributos()
    {
        var xml = Parse(GeneradorUbl.GenerarInvoice(Documento(
            Linea(TipoAfectacionIgv.Exonerado, 40m, 0m, porcentaje: 0m),
            Linea(TipoAfectacionIgv.Inafecto, 10m, 0m, porcentaje: 0m))));

        var esquemas = xml.Root!.Element(Cac + "TaxTotal")!.Elements(Cac + "TaxSubtotal")
            .Select(s => s.Descendants(Cac + "TaxScheme").Single().Element(Cbc + "ID")!.Value)
            .ToList();
        Assert.Equal(new[] { "9997", "9998" }, esquemas);
        Assert.Equal("50.00", xml.Root.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
    }

    // --- Firma ---

    [Theory]
    [InlineData(FacturacionSettings.FirmaSha256, "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256")]
    [InlineData(FacturacionSettings.FirmaSha1, "http://www.w3.org/2000/09/xmldsig#rsa-sha1")]
    public void Firma_EsValidaYQuedaDentroDeExtensionContent(string algoritmo, string metodoEsperado)
    {
        using var certificado = CertificadoDePrueba.Crear();

        var firmado = FirmadorXml.Firmar(GeneradorUbl.GenerarInvoice(Documento(Gravada(100m, 18m))), certificado, algoritmo);

        Assert.True(FirmadorXml.VerificarFirma(firmado.Contenido));
        Assert.Equal(firmado.DigestValue, FirmadorXml.LeerDigestValue(firmado.Contenido));

        var xml = XDocument.Load(new MemoryStream(firmado.Contenido));
        var firma = xml.Descendants(GeneradorUbl.Ext + "ExtensionContent").Single().Elements().Single();
        Assert.Equal("Signature", firma.Name.LocalName);
        Assert.Equal(GeneradorUbl.IdFirma, firma.Attribute("Id")!.Value);
        Assert.Equal(metodoEsperado, firma.Descendants(GeneradorUbl.Ds + "SignatureMethod").Single().Attribute("Algorithm")!.Value);
        Assert.Equal("#" + GeneradorUbl.IdFirma, xml.Root!.Element(Cac + "Signature")!.Descendants(Cbc + "URI").Single().Value);

        // UTF-8 sin BOM.
        Assert.NotEqual(0xEF, firmado.Contenido[0]);
    }

    [Fact]
    public void Firma_XmlAlterado_NoVerifica()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var firmado = FirmadorXml.Firmar(GeneradorUbl.GenerarInvoice(Documento(Gravada(100m, 18m))), certificado);

        var alterado = Encoding.UTF8.GetBytes(
            Encoding.UTF8.GetString(firmado.Contenido).Replace(">118.00<", ">11.80<"));

        Assert.False(FirmadorXml.VerificarFirma(alterado));
    }

    [Fact]
    public void Firma_DosVeces_SeRechaza()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var documento = GeneradorUbl.GenerarInvoice(Documento(Gravada(100m, 18m)));
        FirmadorXml.Firmar(documento, certificado);

        Assert.Throws<InvalidOperationException>(() => FirmadorXml.Firmar(documento, certificado));
    }

    // --- Paquete y CDR ---

    [Fact]
    public void Paquete_NombreYZip_IdaYVuelta()
    {
        var nombre = PaqueteSunat.NombreArchivo(Documento(Gravada(100m, 18m)));
        Assert.Equal("20123456789-01-F001-1", nombre);

        var contenido = Encoding.UTF8.GetBytes("<Invoice/>");
        var extraido = PaqueteSunat.ExtraerXml(PaqueteSunat.Comprimir(nombre, contenido));

        Assert.NotNull(extraido);
        Assert.Equal($"{nombre}.xml", extraido.Value.Nombre);
        Assert.Equal(contenido, extraido.Value.Contenido);
        Assert.Null(PaqueteSunat.ExtraerXml([1, 2, 3]));
    }

    [Fact]
    public void Cdr_LeeCodigoDescripcionYObservaciones()
    {
        const string cdr = """
            <ar:ApplicationResponse xmlns:ar="urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2"
                xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:Note>4252 - El dato ingresado como atributo @listName es incorrecto.</cbc:Note>
              <cac:DocumentResponse>
                <cac:Response>
                  <cbc:ResponseCode>0</cbc:ResponseCode>
                  <cbc:Description>La Factura numero F001-1, ha sido aceptada</cbc:Description>
                </cac:Response>
                <cac:DocumentReference><cbc:ID>F001-1</cbc:ID></cac:DocumentReference>
              </cac:DocumentResponse>
            </ar:ApplicationResponse>
            """;

        var leido = LectorCdr.Leer(PaqueteSunat.Comprimir("R-20123456789-01-F001-1", Encoding.UTF8.GetBytes(cdr)));

        Assert.NotNull(leido);
        Assert.Equal("0", leido.Codigo);
        Assert.Equal("F001-1", leido.ReferenciaDocumento);
        Assert.Single(leido.Observaciones);
        Assert.Equal(ResultadoSunat.AceptadoConObservaciones,
            InterpretacionRespuestaSunat.Interpretar(RespuestaSunat.DesdeCdr(PaqueteSunat.Comprimir("R-x", Encoding.UTF8.GetBytes(cdr)))));
    }

    [Theory]
    [InlineData("0", ResultadoSunat.Excepcion)]
    [InlineData("1033", ResultadoSunat.Excepcion)]
    [InlineData("2335", ResultadoSunat.Rechazado)]
    [InlineData("4252", ResultadoSunat.Excepcion)]
    [InlineData("0109", ResultadoSunat.Excepcion)]
    [InlineData("98", ResultadoSunat.EnProceso)]
    [InlineData("CDR", ResultadoSunat.Excepcion)]
    public void Interpretacion_DeLosCodigosDeSunatSinCdr(string codigo, ResultadoSunat esperado)
    {
        var respuesta = RespuestaSunat.Excepcion(codigo, "Descripción de prueba");
        Assert.Equal(esperado, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Theory]
    [InlineData("0", ResultadoSunat.Aceptado)]
    [InlineData("4252", ResultadoSunat.AceptadoConObservaciones)]
    public void Interpretacion_DeLosCodigosDeAceptacion_ExigeCdrLegible(string codigo, ResultadoSunat esperado)
    {
        var valido = RespuestaSunat.DesdeCdr(SunatSoapTests.CdrZip(codigo));
        var zipCorrupto = valido with { CdrZip = [1, 2, 3] };
        var xmlIlegible = valido with { CdrZip = PaqueteSunat.Comprimir("R-x", Encoding.UTF8.GetBytes("<xml-invalido>")) };

        Assert.Equal(esperado, InterpretacionRespuestaSunat.Interpretar(valido));
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(zipCorrupto));
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(xmlIlegible));
    }

    // --- SUNAT simulado ---

    [Fact]
    public async Task Mock_AceptaElComprobanteFirmado_YElSegundoEnvioResponde1033()
    {
        var (nombre, zip) = ZipFirmado();
        var mock = new SunatProviderMock();

        var primera = await mock.EnviarComprobanteAsync($"{nombre}.zip", zip);
        var segunda = await mock.EnviarComprobanteAsync($"{nombre}.zip", zip);

        Assert.Equal("0", primera.Codigo);
        Assert.NotNull(primera.CdrZip);
        Assert.Equal("F001-1", LectorCdr.Leer(primera.CdrZip!)!.ReferenciaDocumento);
        Assert.Equal(ResultadoSunat.Aceptado, InterpretacionRespuestaSunat.Interpretar(primera));

        Assert.Equal(InterpretacionRespuestaSunat.CodigoYaRegistrado, segunda.Codigo);
        Assert.Null(segunda.CdrZip);
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(segunda));
    }

    [Fact]
    public async Task Mock_FirmaAlterada_Rechaza()
    {
        var (nombre, _, xml) = XmlFirmado();
        var alterado = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(xml).Replace(">118.00<", ">11.80<"));

        var respuesta = await new SunatProviderMock().EnviarComprobanteAsync($"{nombre}.zip", PaqueteSunat.Comprimir(nombre, alterado));

        Assert.Equal("2335", respuesta.Codigo);
        Assert.Equal(ResultadoSunat.Rechazado, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Fact]
    public async Task Mock_NombreQueNoCoincideConElId_EsExcepcion()
    {
        var (_, zip) = ZipFirmado();
        const string otroNombre = "20123456789-01-F001-2";

        var respuesta = await new SunatProviderMock().EnviarComprobanteAsync($"{otroNombre}.zip", zip);

        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Fact]
    public async Task Mock_ResumenDevuelveTicketYLaConsultaElCdr()
    {
        var (nombre, zip) = ZipFirmado();
        var mock = new SunatProviderMock();

        var envio = await mock.EnviarResumenAsync($"{nombre}.zip", zip);
        var estado = await mock.ConsultarTicketAsync(envio.Ticket!);
        var inexistente = await mock.ConsultarTicketAsync("no-existe");

        Assert.NotNull(envio.Ticket);
        Assert.Equal("0", estado.Codigo);
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(inexistente));
    }

    // --- Archivos y certificado ---

    [Fact]
    public async Task Almacenamiento_GuardaLeeYNoSaleDeSuCarpeta()
    {
        var carpeta = CarpetaTemporal();
        var almacenamiento = new AlmacenamientoComprobantesLocal(carpeta);
        var contenido = Encoding.UTF8.GetBytes("<x/>");

        var archivo = await almacenamiento.GuardarAsync("20123456789\\2026/11/a.xml", contenido);

        Assert.Equal("20123456789/2026/11/a.xml", archivo.RutaRelativa);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(contenido)), archivo.HashSha256);
        Assert.Equal(contenido, await almacenamiento.LeerAsync(archivo.RutaRelativa));
        Assert.Null(await almacenamiento.LeerAsync("no/existe.xml"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => almacenamiento.GuardarAsync("../fuera.xml", contenido));
    }

    [Fact]
    public void Certificado_SeCargaDelArchivoYAvisaSiNoSirve()
    {
        var carpeta = CarpetaTemporal();
        File.WriteAllBytes(Path.Combine(carpeta, "vigente.pfx"), CertificadoDePrueba.Pfx());
        File.WriteAllBytes(Path.Combine(carpeta, "vencido.pfx"),
            CertificadoDePrueba.Pfx(DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddDays(-1)));

        var proveedor = new CertificadoDigitalArchivo(carpeta, CertificadoDePrueba.Password);
        using var vigente = proveedor.Obtener(new EmisorElectronico { CertificadoRutaRelativa = "vigente.pfx" });
        Assert.True(vigente.HasPrivateKey);

        var vencido = Assert.Throws<InvalidOperationException>(() =>
            proveedor.Obtener(new EmisorElectronico { CertificadoRutaRelativa = "vencido.pfx" }));
        Assert.Contains("vigente", vencido.Message);

        Assert.Throws<InvalidOperationException>(() =>
            new CertificadoDigitalArchivo(carpeta, "otra-clave").Obtener(new EmisorElectronico { CertificadoRutaRelativa = "vigente.pfx" }));
        Assert.Throws<InvalidOperationException>(() => proveedor.Obtener(new EmisorElectronico()));
    }

    // --- Ayudas ---

    internal static string CarpetaTemporal()
    {
        var carpeta = Path.Combine(Path.GetTempPath(), "crm-facturacion-pruebas", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(carpeta);
        return carpeta;
    }

    private static (string Nombre, byte[] Zip) ZipFirmado()
    {
        var (nombre, _, xml) = XmlFirmado();
        return (nombre, PaqueteSunat.Comprimir(nombre, xml));
    }

    private static (string Nombre, DocumentoElectronico Documento, byte[] Xml) XmlFirmado()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var documento = Documento(Gravada(100m, 18m));
        var firmado = FirmadorXml.Firmar(GeneradorUbl.GenerarInvoice(documento), certificado);
        return (PaqueteSunat.NombreArchivo(documento), documento, firmado.Contenido);
    }

    private static XDocument Parse(XmlDocument documento) => XDocument.Parse(documento.OuterXml);

    private static DocumentoElectronico Documento(params LineaDocumento[] lineas) => new()
    {
        Tipo = TipoComprobante.Factura,
        Serie = "F001",
        Correlativo = 1,
        FechaEmision = new DateTime(2026, 11, 30, 10, 15, 0),
        Moneda = "PEN",
        Emisor = new EmisorDocumento("20123456789", "TEAM BENAVIDES S.R.L.", "Team Benavides", "AV. EJEMPLO 123, AREQUIPA", "040101", "0000"),
        Receptor = new ReceptorDocumento("6", "20100066603", "CLIENTE DE PRUEBA S.A.C.", "AV. CLIENTE 456"),
        Lineas = lineas.Select((l, i) => l with { Orden = i + 1 }).ToList()
    };

    private static LineaDocumento Gravada(decimal valorVenta, decimal igv, int cantidad = 1) =>
        Linea(TipoAfectacionIgv.Gravado, valorVenta, igv, cantidad: cantidad);

    private static LineaDocumento Linea(
        TipoAfectacionIgv afectacion, decimal valorVenta, decimal igv, decimal porcentaje = 18m, int cantidad = 1) => new()
    {
        Orden = 1,
        Descripcion = "ACEITE YAMALUBE 1L",
        CodigoInterno = "90793-AJ412",
        CodigoUnidad = CatalogosSunat.UnidadBien,
        Cantidad = cantidad,
        Afectacion = afectacion,
        ValorVenta = valorVenta,
        Igv = igv,
        PorcentajeIgv = porcentaje
    };
}

using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Xml;
using System.Xml.Linq;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace CRMTeamBenavides.Api.Tests;

public class FacturacionDescuentoGlobalTests : IDisposable
{
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;
    private static readonly byte[] Pfx = CertificadoDePrueba.Pfx();
    private static readonly DateTime FechaUtc = new(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc);
    private static int _secuenciaBeta = 500;

    private readonly ITestOutputHelper _salida;
    private readonly string _carpeta = FacturacionElectronicaTests.CarpetaTemporal();
    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    public FacturacionDescuentoGlobalTests(ITestOutputHelper salida)
    {
        _salida = salida;
    }

    public void Dispose()
    {
        _context.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); }
        catch (IOException) { }
    }

    private sealed class SinAuditoria : IAuditoriaService
    {
        public Task RegistrarEventoAsync(Guid? usuarioId, string accion, string entidad, string entidadId, object? detalle = null, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class CertificadoFijo(byte[] pfx) : ICertificadoDigitalProvider
    {
        public X509Certificate2 Obtener(EmisorElectronico emisor) => CertificadoDePrueba.Cargar(pfx);
    }

    private sealed class ColaFalsa : IColaComprobantesService
    {
        public List<Guid> Encolados { get; } = [];
        public Task EncolarFacturaAsync(Guid comprobanteId, CancellationToken ct = default)
        {
            Encolados.Add(comprobanteId);
            return Task.CompletedTask;
        }
        public Task<int> ProcesarLoteAsync(CancellationToken ct = default, int maximo = 10) => Task.FromResult(0);
    }

    private sealed class NotaNoUsada : INotaElectronicaService
    {
        public Task<ServiceResult<ResultadoNota>> EmitirNotaAsync(Guid comprobanteAfectadoId, EmitirNotaRequest request, Guid? usuarioId = null, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private EmisionElectronicaService CrearEmision(ISunatProvider? sunat = null, string modo = FacturacionSettings.ModoMock, byte[]? pfx = null) => new(
        _context,
        new AlmacenamientoComprobantesLocal(_carpeta),
        new CertificadoFijo(pfx ?? Pfx),
        sunat ?? new SunatProviderMock(),
        new SinAuditoria(),
        Options.Create(new FacturacionSettings { Modo = modo, EmisionAutomatica = false }),
        NullLogger<EmisionElectronicaService>.Instance);

    private static EmisorElectronico CrearEmisor(string ruc = "20123456789") => new()
    {
        Ruc = ruc,
        RazonSocial = "TEAM BENAVIDES S.R.L.",
        NombreComercial = "Team Benavides",
        DireccionFiscal = "AV. EJEMPLO 123, AREQUIPA",
        Ubigeo = "040101",
        Ambiente = AmbienteSunat.Beta,
        CodigoEstablecimiento = "0000",
        CertificadoRutaRelativa = "prueba.pfx",
        Activo = true
    };

    private static Cliente ClienteRuc() => new()
    {
        Id = Guid.NewGuid(),
        TipoDocumento = TipoDocumentoCliente.RUC,
        NumeroDocumento = "20100066603",
        RazonSocial = "CLIENTE DE PRUEBA S.A.C.",
        NombreCompleto = "CLIENTE DE PRUEBA S.A.C.",
        Direccion = "AV. CLIENTE 456",
        Activo = true
    };

    private static Cliente ClienteDni() => new()
    {
        Id = Guid.NewGuid(),
        TipoDocumento = TipoDocumentoCliente.DNI,
        NumeroDocumento = "40112233",
        NombreCompleto = "MARIA LOPEZ",
        Activo = true
    };

    private static Cliente ClienteSinDoc() => new()
    {
        Id = Guid.NewGuid(),
        NombreCompleto = "Cliente mostrador",
        Activo = true
    };

    private static (Venta Venta, Comprobante Comprobante) ConstruirOperacion(
        TipoComprobante tipo,
        string serie,
        string numero,
        Cliente cliente,
        IReadOnlyList<DetalleVenta> detalles,
        SolicitudDescuentoGlobal solicitud,
        DateTime? fechaUtc = null)
    {
        var fecha = fechaUtc ?? FechaUtc;
        var venta = new Venta
        {
            Id = Guid.NewGuid(),
            Cliente = cliente,
            ClienteId = cliente.Id,
            Estado = EstadoVenta.Confirmada,
            Fecha = fecha,
            Activo = true
        };
        foreach (var d in detalles) venta.Detalles.Add(d);

        var brutos = TotalesBrutosVenta.DesdeDetalles(detalles, 18m);
        var calc = DescuentoGlobalCalculator.Calcular(brutos, solicitud);
        Assert.True(calc.IsSuccess, calc.Error);
        DescuentoGlobalCalculator.AplicarAVenta(venta, calc.Data!, Guid.NewGuid(), fecha, actualizarAuditoria: true);

        var comprobante = new Comprobante
        {
            Id = Guid.NewGuid(),
            Venta = venta,
            VentaId = venta.Id,
            Tipo = tipo.ToString(),
            Serie = serie,
            Numero = numero,
            Estado = "Emitido",
            SubtotalGravado = venta.SubtotalGravado,
            SubtotalExonerado = venta.SubtotalExonerado,
            SubtotalInafecto = venta.SubtotalInafecto,
            SubtotalGratuito = venta.SubtotalGratuito,
            PorcentajeIgv = 18m,
            MontoIgv = venta.MontoIgv,
            Total = venta.Total,
            FechaCreacion = fecha,
            Activo = true
        };
        DescuentoGlobalCalculator.CopiarAComprobante(venta, comprobante);
        return (venta, comprobante);
    }

    private static DetalleVenta LineaGravadaConIgv(decimal totalConIgv, string nombre = "ACEITE YAMALUBE 1L", int ordenSeg = 0)
    {
        var baseImp = PrecioLista.QuitarIgv(totalConIgv, 18m);
        var igv = totalConIgv - baseImp;
        var cat = new CategoriaProducto { Id = Guid.NewGuid(), Nombre = "Lubricantes", Activo = true };
        var prod = new Producto { Id = Guid.NewGuid(), Categoria = cat, CategoriaId = cat.Id, Codigo = "YAM-" + ordenSeg, Nombre = nombre, Activo = true };
        return new DetalleVenta
        {
            Id = Guid.NewGuid(),
            Producto = prod,
            ProductoId = prod.Id,
            TipoItem = TipoItemServicio.Repuesto,
            Cantidad = 1,
            PrecioUnitario = baseImp,
            PrecioUnitarioConIgv = totalConIgv,
            TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
            SubtotalGravado = baseImp,
            PorcentajeIgvAplicado = 18m,
            MontoIgv = igv,
            Total = totalConIgv,
            FechaCreacion = FechaUtc.AddSeconds(ordenSeg),
            Activo = true
        };
    }

    private static DetalleVenta LineaServicioExonerado(decimal monto, int ordenSeg = 2) => new()
    {
        Id = Guid.NewGuid(),
        TipoItem = TipoItemServicio.Servicio,
        Cantidad = 1,
        PrecioUnitario = monto,
        TipoAfectacionIgv = TipoAfectacionIgv.Exonerado,
        PorcentajeIgvAplicado = 0m,
        Total = monto,
        FechaCreacion = FechaUtc.AddSeconds(ordenSeg),
        Activo = true
    };

    private static DetalleVenta LineaServicioInafecto(decimal monto, int ordenSeg = 3) => new()
    {
        Id = Guid.NewGuid(),
        TipoItem = TipoItemServicio.Servicio,
        Cantidad = 1,
        PrecioUnitario = monto,
        TipoAfectacionIgv = TipoAfectacionIgv.Inafecto,
        PorcentajeIgvAplicado = 0m,
        Total = monto,
        FechaCreacion = FechaUtc.AddSeconds(ordenSeg),
        Activo = true
    };

    private static DetalleVenta LineaGratuita(decimal valorRefConIgv, int ordenSeg = 4) => new()
    {
        Id = Guid.NewGuid(),
        TipoItem = TipoItemServicio.Servicio,
        Cantidad = 1,
        PrecioUnitario = PrecioLista.QuitarIgv(valorRefConIgv, 18m),
        PrecioUnitarioConIgv = valorRefConIgv,
        TipoAfectacionIgv = TipoAfectacionIgv.GravadoBonificaciones,
        PorcentajeIgvAplicado = 18m,
        Total = 0m,
        FechaCreacion = FechaUtc.AddSeconds(ordenSeg),
        Activo = true
    };

    private static XElement AXElement(XmlDocument xml)
    {
        using var lector = new XmlNodeReader(xml);
        return XDocument.Load(lector).Root!;
    }

    [Theory]
    [InlineData(100, TipoDescuento.MontoFijo, 25, 84.75, 21.19, 63.56, 11.44, 75.00)]
    [InlineData(100, TipoDescuento.Porcentaje, 10, 84.75, 8.48, 76.27, 13.73, 90.00)]
    [InlineData(10, TipoDescuento.MontoFijo, 1, 8.47, 0.84, 7.63, 1.37, 9.00)]
    public void InvoiceUbl_Gravada_EmiteAllowanceChargeCodigo02AntesDeTaxTotalYTotalesNetos(
        decimal brutoConIgv, TipoDescuento tipo, decimal valor,
        decimal baseBruta, decimal descBase, decimal baseNeta, decimal igvNeto, decimal totalNeto)
    {
        var emisor = CrearEmisor();
        var (_, comp) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", "000001", ClienteRuc(),
            [LineaGravadaConIgv(brutoConIgv)],
            new SolicitudDescuentoGlobal(tipo, valor, "Descuento de prueba"));

        var mapeo = MapeadorDocumentoElectronico.Mapear(comp, emisor);
        Assert.True(mapeo.EsValido, string.Join("; ", mapeo.Errores));

        var raiz = AXElement(GeneradorUbl.GenerarInvoice(mapeo.Documento!));
        var hijos = raiz.Elements().ToList();
        var idxDesc = hijos.FindIndex(e => e.Name == Cac + "AllowanceCharge");
        var idxTax = hijos.FindIndex(e => e.Name == Cac + "TaxTotal");
        Assert.True(idxDesc > 0, "Debe emitir cac:AllowanceCharge.");
        Assert.Equal(idxTax - 1, idxDesc);

        var ac = hijos[idxDesc];
        Assert.Equal("false", ac.Element(Cbc + "ChargeIndicator")?.Value);
        var codigo = ac.Element(Cbc + "AllowanceChargeReasonCode");
        Assert.Equal("02", codigo?.Value);
        Assert.Equal("PE:SUNAT", codigo?.Attribute("listAgencyName")?.Value);
        Assert.Equal("urn:pe:gob:sunat:cpe:see:gem:catalogos:catalogo53", codigo?.Attribute("listURI")?.Value);
        Assert.Equal(descBase.ToString("0.00", CultureInfo.InvariantCulture), ac.Element(Cbc + "Amount")?.Value);
        Assert.Equal(baseBruta.ToString("0.00", CultureInfo.InvariantCulture), ac.Element(Cbc + "BaseAmount")?.Value);
        var factorEsperado = decimal.Round(descBase / baseBruta, 5, MidpointRounding.AwayFromZero).ToString("0.00000", CultureInfo.InvariantCulture);
        Assert.Equal(factorEsperado, ac.Element(Cbc + "MultiplierFactorNumeric")?.Value);

        var taxTotal = raiz.Element(Cac + "TaxTotal")!;
        Assert.Equal(igvNeto.ToString("0.00", CultureInfo.InvariantCulture), taxTotal.Element(Cbc + "TaxAmount")?.Value);
        var subIgv = taxTotal.Elements(Cac + "TaxSubtotal").Single();
        Assert.Equal(baseNeta.ToString("0.00", CultureInfo.InvariantCulture), subIgv.Element(Cbc + "TaxableAmount")?.Value);
        Assert.Equal(igvNeto.ToString("0.00", CultureInfo.InvariantCulture), subIgv.Element(Cbc + "TaxAmount")?.Value);

        var lmt = raiz.Element(Cac + "LegalMonetaryTotal")!;
        Assert.Null(lmt.Element(Cbc + "AllowanceTotalAmount"));
        Assert.Equal(baseNeta.ToString("0.00", CultureInfo.InvariantCulture), lmt.Element(Cbc + "LineExtensionAmount")?.Value);
        Assert.Equal(totalNeto.ToString("0.00", CultureInfo.InvariantCulture), lmt.Element(Cbc + "TaxInclusiveAmount")?.Value);
        Assert.Equal(totalNeto.ToString("0.00", CultureInfo.InvariantCulture), lmt.Element(Cbc + "PayableAmount")?.Value);

        var leyenda = raiz.Elements(Cbc + "Note").Single(n => (string?)n.Attribute("languageLocaleID") == "1000").Value;
        Assert.Equal(MontoEnLetras.Convertir(totalNeto, "PEN"), leyenda);
    }

    [Fact]
    public void InvoiceUbl_VentaMixta_SoloReduceParteGravadaYDejaIntactasOtrasOperaciones()
    {
        var emisor = CrearEmisor();
        var (_, comp) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", "000002", ClienteRuc(),
            [
                LineaGravadaConIgv(100m),
                LineaServicioExonerado(30m),
                LineaServicioInafecto(20m),
                LineaGratuita(59m)
            ],
            new SolicitudDescuentoGlobal(TipoDescuento.Porcentaje, 10m, "Promo taller mixta"));

        var mapeo = MapeadorDocumentoElectronico.Mapear(comp, emisor);
        Assert.True(mapeo.EsValido, string.Join("; ", mapeo.Errores));

        var doc = mapeo.Documento!;
        Assert.Equal(84.75m, doc.DescuentoGlobal!.BaseBruta);
        Assert.Equal(8.48m, doc.DescuentoGlobal.MontoBase);
        Assert.Equal(1.52m, doc.DescuentoGlobal.MontoIgv);
        Assert.Equal(10.00m, doc.DescuentoGlobal.MontoConIgv);
        Assert.Equal(76.27m, doc.Totales.Gravadas);
        Assert.Equal(30.00m, doc.Totales.Exoneradas);
        Assert.Equal(20.00m, doc.Totales.Inafectas);
        Assert.Equal(50.00m, doc.Totales.Gratuitas);
        Assert.Equal(13.73m, doc.Totales.Igv);
        Assert.Equal(140.00m, doc.Totales.ImporteTotal);

        var raiz = AXElement(GeneradorUbl.GenerarInvoice(doc));
        Assert.Equal("84.75", raiz.Element(Cac + "AllowanceCharge")!.Element(Cbc + "BaseAmount")!.Value);
        Assert.Equal("126.27", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("140.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);
    }

    [Fact]
    public void Boleta_UmbralSinDocumento_EvaluaTotalNetoDespuesDelDescuento()
    {
        var emisor = CrearEmisor();
        var (_, comp) = ConstruirOperacion(
            TipoComprobante.Boleta, "B001", "000001", ClienteSinDoc(),
            [LineaGravadaConIgv(750m)],
            new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 100m, "Descuento mayorista"));

        var mapeo = MapeadorDocumentoElectronico.Mapear(comp, emisor);
        Assert.True(mapeo.EsValido, string.Join("; ", mapeo.Errores));
        Assert.Equal(650m, mapeo.Documento!.Totales.ImporteTotal);
        Assert.Equal(CatalogosSunat.DocVarios, mapeo.Documento.Receptor.TipoDocumento);
    }

    [Fact]
    public void ComprobanteSinDescuento_NoEmiteAllowanceCharge()
    {
        var emisor = CrearEmisor();
        var (_, comp) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", "000003", ClienteRuc(),
            [LineaGravadaConIgv(100m)],
            SolicitudDescuentoGlobal.Ninguno);

        var mapeo = MapeadorDocumentoElectronico.Mapear(comp, emisor);
        Assert.True(mapeo.EsValido, string.Join("; ", mapeo.Errores));
        Assert.Null(mapeo.Documento!.DescuentoGlobal);
        var raiz = AXElement(GeneradorUbl.GenerarInvoice(mapeo.Documento));
        Assert.Null(raiz.Element(Cac + "AllowanceCharge"));
    }

    [Fact]
    public void Mapeador_RechazaCombinacionesInvalidasDeDescuentoParaSunat()
    {
        var emisor = CrearEmisor();

        // Código 03 no soportado
        var (_, c03) = ConstruirOperacion(TipoComprobante.Factura, "F001", "000010", ClienteRuc(),
            [LineaGravadaConIgv(100m)], new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 10m, "Ok"));
        c03.CodigoDescuentoSunat = "03";
        var r03 = MapeadorDocumentoElectronico.Mapear(c03, emisor);
        Assert.False(r03.EsValido);
        Assert.Contains(r03.Errores, e => e.Contains("03"));

        // Base + IGV != total descontado
        var (_, cDescuadre) = ConstruirOperacion(TipoComprobante.Factura, "F001", "000011", ClienteRuc(),
            [LineaGravadaConIgv(100m)], new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Ok"));
        cDescuadre.MontoDescuentoBase = 20m;
        var rDescuadre = MapeadorDocumentoElectronico.Mapear(cDescuadre, emisor);
        Assert.False(rDescuadre.EsValido);
        Assert.Contains(rDescuadre.Errores, e => e.Contains("no cuadra"));

        // Descuento base >= gravadas brutas
        var (_, cExceso) = ConstruirOperacion(TipoComprobante.Factura, "F001", "000012", ClienteRuc(),
            [LineaGravadaConIgv(100m)], new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Ok"));
        cExceso.MontoDescuentoBase = 84.75m;
        cExceso.MontoDescuentoIgv = 15.25m;
        cExceso.MontoDescuentoGlobal = 100m;
        cExceso.SubtotalGravado = 0m;
        cExceso.MontoIgv = 0m;
        cExceso.Total = 0m;
        Assert.False(MapeadorDocumentoElectronico.Mapear(cExceso, emisor).EsValido);

        // Factor 0
        var (_, cFactor) = ConstruirOperacion(TipoComprobante.Factura, "F001", "000013", ClienteRuc(),
            [LineaGravadaConIgv(100m)], new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Ok"));
        cFactor.FactorDescuentoSunat = 0m;
        Assert.False(MapeadorDocumentoElectronico.Mapear(cFactor, emisor).EsValido);

        // Solo exonerado con descuento forzado
        var (_, cExo) = ConstruirOperacion(TipoComprobante.Factura, "F001", "000014", ClienteRuc(),
            [LineaServicioExonerado(100m)], SolicitudDescuentoGlobal.Ninguno);
        cExo.CodigoDescuentoSunat = "02";
        cExo.MontoDescuentoGlobal = 10m;
        cExo.MontoDescuentoBase = 10m;
        Assert.False(MapeadorDocumentoElectronico.Mapear(cExo, emisor).EsValido);
    }

    [Fact]
    public async Task RegistroComprobanteElectronico_ValidarAsync_AceptaVentaConDescuento()
    {
        _context.EmisoresElectronicos.Add(CrearEmisor());
        var (venta, _) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", "000001", ClienteRuc(),
            [LineaGravadaConIgv(100m)],
            new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Cortesía"));
        _context.Ventas.Add(venta);
        await _context.SaveChangesAsync();

        var registro = new RegistroComprobanteElectronico(
            _context, CrearEmision(), new ColaFalsa(), new NotaNoUsada(),
            Options.Create(new FacturacionSettings { EmisionAutomatica = true }));

        var errorOk = await registro.ValidarAsync(venta.Id, TipoComprobante.Factura, "F001", venta.Total);
        Assert.Null(errorOk);

        var errorDescuadre = await registro.ValidarAsync(venta.Id, TipoComprobante.Factura, "F001", 100m);
        Assert.NotNull(errorDescuadre);
    }

    [Fact]
    public async Task EmisionYRepresentacionFiscal_LeeDescuentoDesdeXmlFirmadoYResumenDiarioUsaNetos()
    {
        _context.EmisoresElectronicos.Add(CrearEmisor());
        var (_, boleta) = ConstruirOperacion(
            TipoComprobante.Boleta, "B001", "000020", ClienteDni(),
            [LineaGravadaConIgv(100m), LineaServicioExonerado(30m), LineaGratuita(59m)],
            new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Cliente frecuente"));
        _context.Comprobantes.Add(boleta);
        await _context.SaveChangesAsync();

        var firma = await CrearEmision().GenerarYFirmarAsync(boleta.Id);
        Assert.True(firma.IsSuccess, firma.Error);

        var xmlBytes = await File.ReadAllBytesAsync(Path.Combine(_carpeta, boleta.XmlRutaRelativa!));
        var repr = RepresentacionFiscal.Leer(xmlBytes);
        Assert.NotNull(repr.DescuentoGlobal);
        Assert.Equal("02", repr.DescuentoGlobal!.Codigo);
        Assert.Equal(84.75m, repr.DescuentoGlobal.BaseBruta);
        Assert.Equal(21.19m, repr.DescuentoGlobal.MontoBase);
        Assert.Equal(3.81m, repr.DescuentoGlobal.MontoIgv);
        Assert.Equal(25.00m, repr.DescuentoGlobal.MontoConIgv);
        Assert.Equal(63.56m, repr.Gravadas);
        Assert.Equal(30.00m, repr.Exoneradas);
        Assert.Equal("11.44", repr.Igv);
        Assert.Equal("105.00", repr.Total);

        var lineaResumen = LectorInvoice.LineaResumen(xmlBytes, CondicionResumen.Adicionar);
        Assert.Equal(105.00m, lineaResumen.Total);
        Assert.Equal(63.56m, lineaResumen.Gravadas);
        Assert.Equal(30.00m, lineaResumen.Exoneradas);
        Assert.Equal(50.00m, lineaResumen.Gratuitas);
        Assert.Equal(11.44m, lineaResumen.Igv);
        Assert.Equal(lineaResumen.Total, lineaResumen.Gravadas + lineaResumen.Exoneradas + lineaResumen.Inafectas + lineaResumen.Igv);

        var resumenXml = GeneradorResumenDiario.Generar(
            new EmisorDocumento("20123456789", "TEAM BENAVIDES S.R.L.", null, "AV. 123", "040101", "0000"),
            "RC-20261210-1", new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10), [lineaResumen]);
        Assert.Contains("105.00", resumenXml.OuterXml);
    }

    [Fact]
    public async Task NotaElectronica_CopiaDescuentoEnNcTotal_RechazaNcParcial07_YPermiteNotaDebito()
    {
        _context.EmisoresElectronicos.Add(CrearEmisor());
        var (_, factura) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", "000030", ClienteRuc(),
            [LineaGravadaConIgv(100m)],
            new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Cortesía"));
        factura.EstadoSunat = EstadoSunat.Aceptado;
        factura.ReceptorTipoDocumento = CatalogosSunat.DocRuc;
        factura.ReceptorNumeroDocumento = "20100066603";
        factura.ReceptorRazonSocial = "CLIENTE DE PRUEBA S.A.C.";
        _context.Comprobantes.Add(factura);
        await _context.SaveChangesAsync();

        var cola = new ColaFalsa();
        var notas = new NotaElectronicaService(_context, CrearEmision(), cola, new SinAuditoria());

        // NC 07 parcial debe rechazarse explícitamente
        var parcial = await notas.EmitirNotaAsync(factura.Id, new EmitirNotaRequest(
            nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcDevolucionPorItem,
            Items: [new ItemNotaCredito(factura.Venta!.Detalles.First().Id, 1)]));
        Assert.False(parcial.IsSuccess);
        Assert.Contains("07", parcial.Error);

        // NC 01 total prorratea el descuento en las líneas gravadas (SUNAT 3277 en CreditNote UBL 2.1)
        // y cuadra exactamente con el total neto de la factura (S/ 75.00), sin AllowanceCharge en cabecera.
        var nc01 = await notas.EmitirNotaAsync(factura.Id, new EmitirNotaRequest(
            nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcAnulacionOperacion, Serie: "FC01"));
        Assert.True(nc01.IsSuccess, nc01.Error);
        Assert.Equal(75.00m, nc01.Data!.Total);

        var notaDb = await _context.Comprobantes.Include(c => c.DetallesNota).SingleAsync(c => c.Id == nc01.Data.NotaId);
        Assert.Equal(0m, notaDb.MontoDescuentoGlobal);
        Assert.Equal(63.56m, notaDb.SubtotalGravado);
        Assert.Equal(11.44m, notaDb.MontoIgv);
        Assert.Equal(63.56m, notaDb.DetallesNota.Single().ValorVenta);
        Assert.Equal(11.44m, notaDb.DetallesNota.Single().Igv);

        var xmlBytes = await File.ReadAllBytesAsync(Path.Combine(_carpeta, notaDb.XmlRutaRelativa!));
        var raiz = XDocument.Load(new MemoryStream(xmlBytes)).Root!;
        Assert.Null(raiz.Element(Cac + "AllowanceCharge"));
        Assert.Equal("63.56", raiz.Element(Cac + "CreditNoteLine")!.Element(Cbc + "LineExtensionAmount")!.Value);
        Assert.Equal("75.00", raiz.Element(Cac + "LegalMonetaryTotal")!.Element(Cbc + "PayableAmount")!.Value);

        // MapeadorNotaElectronica rechaza explícitamente una nota con descuento global en cabecera
        notaDb.MontoDescuentoGlobal = 10m;
        notaDb.CodigoDescuentoSunat = "02";
        notaDb.ComprobanteAfectado = factura;
        var mapeoInvalido = MapeadorNotaElectronica.Mapear(notaDb, CrearEmisor());
        Assert.False(mapeoInvalido.EsValido);
        Assert.Contains(mapeoInvalido.Errores, e => e.Contains("3277"));
        notaDb.MontoDescuentoGlobal = 0m;
        notaDb.CodigoDescuentoSunat = null;

        // ND 02 no hereda ni duplica descuento
        var nd = await notas.EmitirNotaAsync(factura.Id, new EmitirNotaRequest(
            nameof(TipoComprobante.NotaDebito), CatalogosSunat.NdAumentoEnElValor, Serie: "FD01", MontoDebito: 20m, DebitoGravado: true));
        Assert.True(nd.IsSuccess, nd.Error);
        Assert.Equal(20.00m, nd.Data!.Total);
        var ndDb = await _context.Comprobantes.SingleAsync(c => c.Id == nd.Data.NotaId);
        Assert.Equal(0m, ndDb.MontoDescuentoGlobal);
    }

    // --- SUNAT Beta (requiere SUNAT_BETA=1 y salida a internet; usa MODDATOS + certificado autofirmado) ---

    private const string RucTeamBenavides = "20455687765";

    private static string NumeroUnicoBeta()
    {
        var segundos = (long)(DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        return ((Math.Abs(segundos) % 8_000_000) * 10 + Interlocked.Increment(ref _secuenciaBeta) % 10).ToString();
    }

    private async Task<EmisionElectronicaService> ServicioBetaAsync()
    {
        var emisor = CrearEmisor(RucTeamBenavides);
        emisor.DireccionFiscal = "CAL. VILLA HERMOZA NRO. 128 BAR. CERRITO LOS ALVAREZ, CERRO COLORADO - AREQUIPA - AREQUIPA";
        emisor.Ubigeo = "040104";
        _context.EmisoresElectronicos.Add(emisor);
        await _context.SaveChangesAsync();

        var opciones = Options.Create(new FacturacionSettings { Modo = FacturacionSettings.ModoBeta });
        var soap = new SunatProviderSoap(
            new HttpClient { Timeout = TimeSpan.FromSeconds(60) },
            new CredencialesSunatEmisor(_context, opciones),
            opciones,
            NullLogger<SunatProviderSoap>.Instance);
        var pfx = ConfiguracionEmisorService.CertificadoAutofirmado(RucTeamBenavides, "TEAM BENAVIDES S.R.L.", CertificadoDePrueba.Password);
        return CrearEmision(soap, FacturacionSettings.ModoBeta, pfx);
    }

    [FactSunatBeta]
    public async Task Beta_FacturaGravada_ConDescuentoFijo_Codigo02()
    {
        var servicio = await ServicioBetaAsync();
        var (_, factura) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", NumeroUnicoBeta(), ClienteRuc(),
            [LineaGravadaConIgv(218m)],
            new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Cortesía Beta"),
            fechaUtc: DateTime.UtcNow);
        _context.Comprobantes.Add(factura);
        await _context.SaveChangesAsync();

        var res = await servicio.EmitirAsync(factura.Id);
        _salida.WriteLine($"Factura desc fijo: {factura.EstadoSunat} [{factura.SunatCodigoRespuesta}] {factura.SunatDescripcionRespuesta} {res.Error}");
        Assert.True(res.IsSuccess, res.Error);
        Assert.Contains(factura.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }

    [FactSunatBeta]
    public async Task Beta_FacturaMixta_ConDescuentoPorcentual_Codigo02()
    {
        var servicio = await ServicioBetaAsync();
        var (_, factura) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", NumeroUnicoBeta(), ClienteRuc(),
            [LineaGravadaConIgv(100m), LineaServicioExonerado(30m), LineaServicioInafecto(20m), LineaGratuita(59m)],
            new SolicitudDescuentoGlobal(TipoDescuento.Porcentaje, 10m, "Promo mixta Beta"),
            fechaUtc: DateTime.UtcNow);
        _context.Comprobantes.Add(factura);
        await _context.SaveChangesAsync();

        var res = await servicio.EmitirAsync(factura.Id);
        _salida.WriteLine($"Factura mixta desc %: {factura.EstadoSunat} [{factura.SunatCodigoRespuesta}] {factura.SunatDescripcionRespuesta} {res.Error}");
        Assert.True(res.IsSuccess, res.Error);
        Assert.Contains(factura.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }

    [FactSunatBeta]
    public async Task Beta_NotaCreditoTotal01_SobreFacturaConDescuento_Codigo02()
    {
        var servicio = await ServicioBetaAsync();
        var (_, factura) = ConstruirOperacion(
            TipoComprobante.Factura, "F001", NumeroUnicoBeta(), ClienteRuc(),
            [LineaGravadaConIgv(100m, "ACEITE YAMALUBE 1L", 0), LineaGravadaConIgv(118m, "FILTRO ORIGINAL", 1), LineaServicioExonerado(30m, 2)],
            new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, 25m, "Anulación Beta multilínea"),
            fechaUtc: DateTime.UtcNow);
        _context.Comprobantes.Add(factura);
        await _context.SaveChangesAsync();

        var resFac = await servicio.EmitirAsync(factura.Id);
        _salida.WriteLine($"Factura base NC: {factura.EstadoSunat} [{factura.SunatCodigoRespuesta}] {factura.SunatDescripcionRespuesta} {resFac.Error}");
        Assert.True(resFac.IsSuccess, resFac.Error);

        var notas = new NotaElectronicaService(_context, servicio, new ColaFalsa(), new SinAuditoria());
        var resNc = await notas.EmitirNotaAsync(factura.Id, new EmitirNotaRequest(
            nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcAnulacionOperacion, Serie: "FC01"));
        Assert.True(resNc.IsSuccess, resNc.Error);
        Assert.Equal(factura.Total, resNc.Data!.Total);

        var nota = await _context.Comprobantes.SingleAsync(c => c.Id == resNc.Data!.NotaId);
        nota.EstadoSunat = EstadoSunat.Firmado;
        await _context.SaveChangesAsync();

        var envioNc = await servicio.EnviarComprobanteAsync(nota.Id);
        _salida.WriteLine($"NC 01 desc: {nota.EstadoSunat} [{nota.SunatCodigoRespuesta}] {nota.SunatDescripcionRespuesta} {envioNc.Error}");
        Assert.True(envioNc.IsSuccess, envioNc.Error);
        Assert.Contains(nota.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }
}

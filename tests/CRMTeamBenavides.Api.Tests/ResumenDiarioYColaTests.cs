using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml.Linq;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Data.Seed;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Paso 4: emisión automática al registrar, cola de envío con reintentos, Resumen Diario de
/// boletas con su ticket, anulación y avisos a Gerencia.
/// </summary>
public class ResumenDiarioYColaTests : IDisposable
{
    private sealed class SinAuditoria : IAuditoriaService
    {
        public Task RegistrarEventoAsync(Guid? usuarioId, string accion, string entidad, string entidadId, object? detalle = null, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class CertificadoFijo(byte[] pfx) : ICertificadoDigitalProvider
    {
        public X509Certificate2 Obtener(EmisorElectronico emisor) => CertificadoDePrueba.Cargar(pfx);
    }

    /// <summary>El simulado, con respuestas guionadas para el envío de facturas y los tickets.</summary>
    private sealed class ProveedorGuionado(SunatProviderMock mock, ISunatProvider? consultasTicket = null) : ISunatProvider
    {
        public Func<string, byte[], Task<RespuestaSunat>>? AlEnviar { get; set; }
        public Queue<RespuestaSunat> RespuestasTicket { get; } = new();
        public string Modo => FacturacionSettings.ModoMock;
        public bool ConsultaCdrDisponible => true;

        public Task<RespuestaSunat> EnviarComprobanteAsync(string nombreZip, byte[] zip, CancellationToken ct = default) =>
            AlEnviar is null ? mock.EnviarComprobanteAsync(nombreZip, zip, ct) : AlEnviar(nombreZip, zip);

        public Task<RespuestaTicketSunat> EnviarResumenAsync(string nombreZip, byte[] zip, CancellationToken ct = default) =>
            mock.EnviarResumenAsync(nombreZip, zip, ct);

        public Task<RespuestaSunat> ConsultarTicketAsync(string ticket, CancellationToken ct = default) =>
            RespuestasTicket.Count > 0 ? Task.FromResult(RespuestasTicket.Dequeue()) : (consultasTicket ?? mock).ConsultarTicketAsync(ticket, ct);

        public Task<RespuestaSunat> ConsultarCdrAsync(string ruc, string codigoTipo, string serie, int numero, CancellationToken ct = default) =>
            mock.ConsultarCdrAsync(ruc, codigoTipo, serie, numero, ct);
    }

    private static readonly byte[] Pfx = CertificadoDePrueba.Pfx();

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private readonly string _carpeta = FacturacionElectronicaTests.CarpetaTemporal();
    private readonly FacturacionSettings _settings = new() { EmisionAutomatica = true };
    private readonly ITestOutputHelper _salida;
    private ISunatProvider _sunat = new SunatProviderMock();
    private byte[] _pfx = Pfx;

    public ResumenDiarioYColaTests(ITestOutputHelper salida)
    {
        _salida = salida;
    }

    public void Dispose()
    {
        _context.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); }
        catch (IOException) { /* Un archivo tomado por el antivirus: queda en %TEMP%. */ }
    }

    // --- Servicios con la misma base, carpeta y proveedor ---

    private IOptions<FacturacionSettings> Opciones => Options.Create(_settings);
    private AlmacenamientoComprobantesLocal Almacenamiento => new(_carpeta);

    private EmisionElectronicaService Emision() => new(_context, Almacenamiento, new CertificadoFijo(_pfx), _sunat,
        new SinAuditoria(), Opciones, NullLogger<EmisionElectronicaService>.Instance);

    private ColaComprobantesService Cola() => new(_context, Emision(), _sunat, Almacenamiento, new AvisosFacturacion(_context),
        new SinAuditoria(), Opciones, NullLogger<ColaComprobantesService>.Instance);

    private ResumenDiarioService Resumenes() => new(_context, Almacenamiento, new CertificadoFijo(_pfx), new AvisosFacturacion(_context),
        Opciones, NullLogger<ResumenDiarioService>.Instance);

    private NotaElectronicaService Notas() => new(_context, Emision(), Cola(), new SinAuditoria());

    private ComunicacionBajaService Bajas() => new(_context, Almacenamiento, new CertificadoFijo(_pfx),
        new SinAuditoria(), Opciones);

    private VentaService Ventas() => new(_context, new SinAuditoria(),
        new RegistroComprobanteElectronico(_context, Emision(), Cola(), Notas(), Opciones));

    // --- Registro con emisión automática ---

    [Fact]
    public async Task Registrar_Factura_SeFirmaYEntraALaCola()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("EnColaEnvio", resultado.Data!.EstadoSunat);
        var comprobante = await _context.Comprobantes.SingleAsync();
        Assert.Equal("F003", comprobante.Serie);
        Assert.Equal("000001", comprobante.Numero);
        Assert.NotNull(comprobante.XmlRutaRelativa);
        var trabajo = await _context.OutboxComprobantes.SingleAsync();
        Assert.Equal(OperacionSunat.EnviarFactura, trabajo.Operacion);
        Assert.Equal(EstadoOutboxComprobante.Pendiente, trabajo.Estado);
    }

    [Theory]
    [InlineData(null, "020", 12, "26.16", "191.84", "91.84")]
    [InlineData("019", "019", 10, "21.80", "196.20", "96.20")]
    public async Task Registrar_FacturaConDetraccionYCredito_AplicaLaTasaACuotasYFirma(
        string? codigo, string codigoEsperado, int tasa, string importeDetraccion, string netoEsperado, string cuotaFinal)
    {
        await AgregarEmisorAsync();
        var emisor = await _context.EmisoresElectronicos.SingleAsync();
        emisor.CuentaDetracciones = "CUENTA-BN-DE-PRUEBA";
        emisor.MedioPagoDetraccionCodigo = null;
        await _context.SaveChangesAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        var vencimiento = HoraPeru.Hoy().AddDays(30);

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", TieneDetraccion: true, CondicionPago: CondicionPagoComprobante.Credito,
            Cuotas: [new(2, System.Xml.XmlConvert.ToDecimal(cuotaFinal), vencimiento.AddMonths(1)), new(1, 100m, vencimiento)],
            DetraccionCodigoBienServicio: codigo));

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("EnColaEnvio", resultado.Data!.EstadoSunat);
        Assert.Equal((decimal)tasa, resultado.Data.DetraccionPorcentaje);
        Assert.Equal(System.Xml.XmlConvert.ToDecimal(importeDetraccion), resultado.Data.DetraccionMonto);
        Assert.Equal(System.Xml.XmlConvert.ToDecimal(netoEsperado), resultado.Data.MontoNetoPendiente);
        Assert.Equal("001", resultado.Data.DetraccionMedioPagoCodigo);
        var comprobante = await _context.Comprobantes.SingleAsync();
        Assert.Equal(codigoEsperado, comprobante.DetraccionCodigoBienServicio);
        var firmado = await File.ReadAllBytesAsync(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!));
        Assert.True(FirmadorXml.VerificarFirma(firmado));
        var raiz = XDocument.Load(new MemoryStream(firmado)).Root!;
        Assert.Equal("1001", raiz.Element(GeneradorUbl.Cbc + "InvoiceTypeCode")!.Attribute("listID")!.Value);
        Assert.Equal("CUENTA-BN-DE-PRUEBA", raiz.Element(GeneradorUbl.Cac + "PaymentMeans")!
            .Element(GeneradorUbl.Cac + "PayeeFinancialAccount")!.Element(GeneradorUbl.Cbc + "ID")!.Value);
        var terminos = raiz.Elements(GeneradorUbl.Cac + "PaymentTerms").ToList();
        Assert.Equal(new[] { netoEsperado, "100.00", cuotaFinal, importeDetraccion },
            terminos.Select(t => t.Element(GeneradorUbl.Cbc + "Amount")!.Value));
        Assert.Equal(new[] { "Credito", "Cuota001", "Cuota002" },
            terminos.Take(3).Select(t => t.Element(GeneradorUbl.Cbc + "PaymentMeansID")!.Value));
        Assert.Equal(comprobante.Id, (await _context.OutboxComprobantes.SingleAsync()).ComprobanteId);
    }

    [Theory]
    [InlineData(null, "020")]
    [InlineData("", "020")]
    [InlineData("   ", "020")]
    [InlineData("037", "037")]
    [InlineData("022", "022")]
    public async Task Registrar_FacturaConDetraccion_PersisteCodigoYLoIncluyeEnUbl(string? codigo, string esperado)
    {
        await AgregarEmisorAsync();
        var emisor = await _context.EmisoresElectronicos.SingleAsync();
        emisor.CuentaDetracciones = "CUENTA-BN-DE-PRUEBA";
        await _context.SaveChangesAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", TieneDetraccion: true, DetraccionCodigoBienServicio: codigo));

        Assert.True(resultado.IsSuccess, resultado.Error);
        var comprobante = await _context.Comprobantes.AsNoTracking().SingleAsync();
        Assert.Equal(esperado, comprobante.DetraccionCodigoBienServicio);
        var raiz = XDocument.Load(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!)).Root!;
        var terminos = raiz.Elements(GeneradorUbl.Cac + "PaymentTerms").Single(t =>
            t.Element(GeneradorUbl.Cbc + "ID")!.Value == CatalogosSunat.PaymentTermsDetraccion);
        Assert.Equal(esperado, terminos.Element(GeneradorUbl.Cbc + "PaymentMeansID")!.Value);
    }

    [Theory]
    [InlineData("12")]
    [InlineData("ABC")]
    [InlineData("039")]
    public async Task Registrar_FacturaConDetraccionYCodigoInvalido_NoSeRegistra(string codigo)
    {
        await AgregarEmisorAsync();
        var emisor = await _context.EmisoresElectronicos.SingleAsync();
        emisor.CuentaDetracciones = "CUENTA-BN-DE-PRUEBA";
        await _context.SaveChangesAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", TieneDetraccion: true, DetraccionCodigoBienServicio: codigo));

        Assert.False(resultado.IsSuccess);
        Assert.Contains("no está habilitado", resultado.Error);
        Assert.Empty(await _context.Comprobantes.ToListAsync());
    }

    [Fact]
    public async Task Reimpresion_DeFacturaDeTaller_ConservaPlacaYDireccionDelXmlFirmado()
    {
        await AgregarEmisorAsync();
        var cliente = ClienteRuc();
        cliente.Direccion = "Dirección original";
        var venta = await AgregarVentaAsync(cliente);
        var vehiculo = new Vehiculo { ClienteId = cliente.Id, Placa = "A1B-234" };
        var orden = new OrdenServicio
        {
            ClienteId = cliente.Id,
            Vehiculo = vehiculo,
            NumeroOrden = "OS-000024"
        };
        _context.OrdenesServicio.Add(orden);
        venta.OrdenServicio = orden;
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var emitido = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));
        Assert.True(emitido.IsSuccess, emitido.Error);
        var comprobante = await _context.Comprobantes.AsNoTracking().SingleAsync();
        var ruta = comprobante.XmlRutaRelativa!;
        var firmado = (await Almacenamiento.LeerAsync(ruta))!;
        Assert.True(FirmadorXml.VerificarFirma(firmado));
        var xml = XDocument.Load(new MemoryStream(firmado));
        var cac = GeneradorUbl.Cac;
        var cbc = GeneradorUbl.Cbc;
        var propiedad = Assert.Single(xml.Descendants(cac + "AdditionalItemProperty"));
        Assert.Equal("5010", propiedad.Element(cbc + "NameCode")!.Value);
        Assert.Equal("Número de Placa", propiedad.Element(cbc + "Name")!.Value);
        Assert.Equal("A1B-234", propiedad.Element(cbc + "Value")!.Value);

        (await _context.Clientes.SingleAsync()).Direccion = "Dirección editada";
        (await _context.Vehiculos.SingleAsync()).Placa = "Z9Z-999";
        (await _context.OrdenesServicio.SingleAsync()).NumeroOrden = "OS-000025";
        await _context.SaveChangesAsync();

        var reimpresion = RepresentacionFiscal.Leer((await Almacenamiento.LeerAsync(ruta))!);
        Assert.Equal("Dirección original", reimpresion.Receptor.Direccion);
        Assert.Equal("OS-000024", reimpresion.NumeroOrdenServicio);
        Assert.Null(Assert.Single(reimpresion.Lineas, l => l.Unidad == "NIU").Placa);
        Assert.Equal("A1B-234", Assert.Single(reimpresion.Lineas, l => l.Unidad == "ZZ").Placa);
        Assert.Equal(comprobante.HashFirma, reimpresion.DigestValue);
    }

    [Fact]
    public async Task Registrar_Boleta_QuedaFirmadaParaElResumen()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteDni());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"));

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("Firmado", resultado.Data!.EstadoSunat);
        Assert.Empty(_context.OutboxComprobantes);
    }

    [Fact]
    public async Task Registrar_LoQueSunatRechazaria_NoSeRegistra()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteDni());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        Assert.False(resultado.IsSuccess);
        Assert.Contains("RUC", resultado.Error);
        Assert.Empty(_context.Comprobantes);
        Assert.Empty(_context.SeriesComprobante);
    }

    [Fact]
    public async Task Registrar_SinEmisorConfigurado_NoSeRegistra()
    {
        var venta = await AgregarVentaAsync(ClienteRuc());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        Assert.False(resultado.IsSuccess);
        Assert.Contains("emisor", resultado.Error);
    }

    [Fact]
    public async Task Registrar_NumeroAManoSoloEnSeriesDePapel()
    {
        await AgregarEmisorAsync();
        var ventas = Ventas();

        var manualElectronica = await ventas.RegistrarComprobanteAsync(
            (await AgregarVentaAsync(ClienteRuc())).Id, new RegistrarComprobanteRequest("Factura", Serie: "F001", Numero: "50"));
        var papelSinNumero = await ventas.RegistrarComprobanteAsync(
            (await AgregarVentaAsync(ClienteRuc())).Id, new RegistrarComprobanteRequest("Factura", Serie: "0001"));
        var papelConNumero = await ventas.RegistrarComprobanteAsync(
            (await AgregarVentaAsync(ClienteRuc())).Id, new RegistrarComprobanteRequest("Factura", Serie: "0001", Numero: "123"));

        Assert.False(manualElectronica.IsSuccess);
        Assert.Contains("lo pone el sistema", manualElectronica.Error);
        Assert.False(papelSinNumero.IsSuccess);
        Assert.Contains("talonario", papelSinNumero.Error);
        Assert.True(papelConNumero.IsSuccess, papelConNumero.Error);
        Assert.Equal("NoEnviado", papelConNumero.Data!.EstadoSunat);
        Assert.Empty(_context.OutboxComprobantes);
    }

    [Fact]
    public async Task Registrar_BoletaConSerieDeFacturaElectronica_NoSeRegistra()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteDni());

        var resultado = await Ventas().RegistrarComprobanteAsync(
            venta.Id, new RegistrarComprobanteRequest("Boleta", Serie: "F003", Numero: "123"));

        Assert.False(resultado.IsSuccess);
        Assert.Contains("empieza con F", resultado.Error);
        Assert.Empty(_context.Comprobantes);
    }

    [Fact]
    public async Task Registrar_ConLaEmisionApagada_SigueComoAntes()
    {
        _settings.EmisionAutomatica = false;
        var venta = await AgregarVentaAsync(ClienteDni());

        var resultado = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("NoEnviado", resultado.Data!.EstadoSunat);
        Assert.Empty(_context.OutboxComprobantes);
    }

    // --- Cola de envío ---

    [Fact]
    public async Task Cola_FacturaAceptada_GuardaElCdrYDeclaraLaVenta()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        var procesados = await Cola().ProcesarLoteAsync();

        Assert.Equal(1, procesados);
        var comprobante = await _context.Comprobantes.Include(c => c.Venta).SingleAsync();
        Assert.Equal(EstadoSunat.Aceptado, comprobante.EstadoSunat);
        Assert.NotNull(comprobante.CdrRutaRelativa);
        Assert.True(comprobante.Venta.Declarada);
        Assert.Equal(EstadoOutboxComprobante.Enviado, (await _context.OutboxComprobantes.SingleAsync()).Estado);
        Assert.Equal(0, await Cola().ProcesarLoteAsync());
    }

    [Fact]
    public async Task Cola_SinRespuesta_ReintentaConEsperaCreciente_YAlAgotarseAvisaAGerencia()
    {
        _settings.MaxIntentosEnvio = 2;
        await AgregarEmisorAsync();
        var gerencia = await AgregarGerenciaAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));
        _sunat = new ProveedorGuionado(new SunatProviderMock()) { AlEnviar = (_, _) => throw new TaskCanceledException("timeout") };

        await Cola().ProcesarLoteAsync();
        var trabajo = await _context.OutboxComprobantes.SingleAsync();
        Assert.Equal(EstadoOutboxComprobante.Pendiente, trabajo.Estado);
        Assert.Equal(1, trabajo.Intentos);
        Assert.InRange(trabajo.ProximoIntentoUtc!.Value, DateTime.UtcNow.AddSeconds(50), DateTime.UtcNow.AddSeconds(70));

        trabajo.ProximoIntentoUtc = DateTime.UtcNow.AddSeconds(-1);
        await _context.SaveChangesAsync();
        await Cola().ProcesarLoteAsync();

        Assert.Equal(EstadoOutboxComprobante.Fallido, trabajo.Estado);
        Assert.Equal(EstadoSunat.EnColaEnvio, (await _context.Comprobantes.SingleAsync()).EstadoSunat);
        var aviso = await _context.Notificaciones.SingleAsync();
        Assert.Equal(gerencia, aviso.UsuarioId);
        Assert.Equal(TipoNotificacion.ComprobanteSunat, aviso.Tipo);
    }

    [Fact]
    public async Task Cola_FacturaRechazada_AvisaAGerencia()
    {
        await AgregarEmisorAsync();
        await AgregarGerenciaAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));
        _sunat = new ProveedorGuionado(new SunatProviderMock())
        {
            AlEnviar = (_, _) => Task.FromResult(RespuestaSunat.DesdeCdr(CdrZip("2017", "El numero de documento de identidad del receptor debe ser RUC")))
        };

        await Cola().ProcesarLoteAsync();

        Assert.Equal(EstadoSunat.Rechazado, (await _context.Comprobantes.SingleAsync()).EstadoSunat);
        Assert.Equal(EstadoOutboxComprobante.Enviado, (await _context.OutboxComprobantes.SingleAsync()).Estado);
        Assert.Contains("rechazada", (await _context.Notificaciones.SingleAsync()).Titulo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cola_1033_FallaAlPrimerIntentoYAvisaParaConciliar(bool respuestaYaGuardada)
    {
        await AgregarEmisorAsync();
        var gerencia = await AgregarGerenciaAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));
        var comprobante = await _context.Comprobantes.SingleAsync();

        // SUNAT ya tiene esta numeración. El CRM todavía no ha enviado el comprobante.
        var nombre = Path.GetFileNameWithoutExtension(comprobante.XmlRutaRelativa!);
        var xml = (await Almacenamiento.LeerAsync(comprobante.XmlRutaRelativa!))!;
        var previo = await _sunat.EnviarComprobanteAsync($"{nombre}.zip", PaqueteSunat.Comprimir(nombre, xml));
        Assert.Equal("0", previo.Codigo);
        if (respuestaYaGuardada)
        {
            // Simula que se guardó el 1033 antes de que la cola pudiera cerrar el trabajo.
            await Emision().EnviarComprobanteAsync(comprobante.Id);
            Assert.Equal("1033", comprobante.SunatCodigoRespuesta);
            _sunat = new ProveedorGuionado(new SunatProviderMock())
            {
                AlEnviar = (_, _) => Task.FromResult(RespuestaSunat.Excepcion("HTTP503", "Servicio no disponible."))
            };
        }

        await Cola().ProcesarLoteAsync();
        await _context.Entry(comprobante).ReloadAsync();
        var trabajo = await _context.OutboxComprobantes.SingleAsync();
        Assert.Equal(OperacionSunat.EnviarFactura, trabajo.Operacion);
        Assert.Equal(EstadoOutboxComprobante.Fallido, trabajo.Estado);
        Assert.Equal(1, trabajo.Intentos);
        Assert.Null(trabajo.ProximoIntentoUtc);
        Assert.Equal(EstadoSunat.EnColaEnvio, comprobante.EstadoSunat);
        Assert.Equal("1033", comprobante.SunatCodigoRespuesta);
        Assert.Contains("1033", comprobante.SunatDescripcionRespuesta);
        Assert.Contains("colisión de serie y número", comprobante.SunatDescripcionRespuesta);
        Assert.False((await _context.Ventas.AsNoTracking().SingleAsync()).Declarada);
        Assert.Null(comprobante.CdrRutaRelativa);
        Assert.Null(comprobante.CdrHashSha256);
        Assert.Empty(Directory.EnumerateFiles(_carpeta, "*.zip", SearchOption.AllDirectories));

        var aviso = await _context.Notificaciones.SingleAsync();
        Assert.Equal(gerencia, aviso.UsuarioId);
        Assert.Equal($"Factura {comprobante.Serie}-{comprobante.Numero}: conciliar con SUNAT (1033)", aviso.Titulo);
        Assert.Equal(comprobante.SunatDescripcionRespuesta, aviso.Mensaje);
        Assert.Equal($"sunat:1033:{comprobante.Id}", aviso.ClaveAgrupacion);
        Assert.Equal(0, await Cola().ProcesarLoteAsync());
    }

    [Fact]
    public async Task Cola_RespuestaPerdida_ConsultaElCdrYPideConciliacionSinAplicarlo()
    {
        _settings.MaxIntentosEnvio = 1;
        await AgregarEmisorAsync();
        var gerencia = await AgregarGerenciaAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        // SUNAT la recibe y la acepta, pero la respuesta no llega.
        var mock = new SunatProviderMock();
        _sunat = new ProveedorGuionado(mock)
        {
            AlEnviar = async (nombre, zip) =>
            {
                await mock.EnviarComprobanteAsync(nombre, zip);
                throw new TaskCanceledException("timeout");
            }
        };

        await Cola().ProcesarLoteAsync();
        Assert.Contains(_context.OutboxComprobantes, o => o.Operacion == OperacionSunat.EnviarFactura && o.Estado == EstadoOutboxComprobante.Fallido);
        var consulta = await _context.OutboxComprobantes.SingleAsync(o => o.Operacion == OperacionSunat.ConsultarCdr);
        Assert.Equal(EstadoOutboxComprobante.Pendiente, consulta.Estado);

        await Cola().ProcesarLoteAsync();

        var factura = await _context.Comprobantes.AsNoTracking().Include(c => c.Venta).SingleAsync();
        Assert.Equal(EstadoOutboxComprobante.Enviado, consulta.Estado);
        Assert.Equal(EstadoSunat.EnColaEnvio, factura.EstadoSunat);
        Assert.Null(factura.CdrRutaRelativa);
        Assert.Null(factura.CdrHashSha256);
        Assert.Null(factura.SunatCodigoRespuesta);
        Assert.NotNull(factura.Venta);
        Assert.False(factura.Venta.Declarada);
        Assert.Empty(Directory.EnumerateFiles(_carpeta, "*.zip", SearchOption.AllDirectories));
        Assert.Contains($"{factura.Serie}-{factura.Numero} (código 0)", factura.SunatDescripcionRespuesta);
        Assert.Contains("uno anterior con la misma serie y número", factura.SunatDescripcionRespuesta);
        Assert.Contains("Concílialo a mano en SUNAT", factura.SunatDescripcionRespuesta);
        var aviso = await _context.Notificaciones.SingleAsync(n => n.ClaveAgrupacion == $"sunat:conciliar-cdr:{factura.Id}");
        Assert.Equal(gerencia, aviso.UsuarioId);
        Assert.Contains("conciliar CDR con SUNAT", aviso.Titulo);
        Assert.Equal(factura.SunatDescripcionRespuesta, aviso.Mensaje);
    }

    [Fact]
    public void Espera_EsCrecienteHasta32Minutos()
    {
        var esperas = Enumerable.Range(1, 8).Select(i => (int)ColaComprobantesService.Espera(i).TotalMinutes);
        Assert.Equal(new[] { 1, 2, 4, 8, 16, 32, 32, 32 }, esperas);
    }

    // --- Resumen Diario ---

    [Fact]
    public async Task Resumen_AgrupaLasBoletasEnLotesDelMaximo()
    {
        _settings.LineasMaximasResumen = 2;
        await AgregarEmisorAsync();
        for (var i = 0; i < 3; i++)
        {
            var venta = await AgregarVentaAsync(ClienteDni());
            Assert.True((await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"))).IsSuccess);
        }

        var resumenes = await Resumenes().ArmarPendientesAsync();

        var hoy = HoraPeru.Hoy();
        Assert.Equal(new[] { $"RC-{hoy:yyyyMMdd}-1", $"RC-{hoy:yyyyMMdd}-2" }, resumenes.Select(r => r.Identificador));
        Assert.Equal(new[] { 2, 1 }, resumenes.Select(r => r.CantidadLineas));
        Assert.All(_context.Comprobantes, c => Assert.Equal(EstadoSunat.EnColaEnvio, c.EstadoSunat));
        Assert.Equal(2, _context.OutboxComprobantes.Count(o => o.Operacion == OperacionSunat.EnviarResumenBoletas));

        var xml = File.ReadAllBytes(Path.Combine(_carpeta, resumenes[0].XmlRutaRelativa!));
        Assert.True(FirmadorXml.VerificarFirma(xml));
        Assert.Empty(await Resumenes().ArmarPendientesAsync());
    }

    [Fact]
    public async Task Resumen_SeEnviaSeConsultaElTicketYAceptaSusBoletas()
    {
        await AgregarEmisorAsync();
        var proveedor = new ProveedorGuionado(new SunatProviderMock());
        _sunat = proveedor;
        for (var i = 0; i < 2; i++)
        {
            var venta = await AgregarVentaAsync(ClienteDni());
            await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"));
        }
        var resumen = (await Resumenes().ArmarPendientesAsync()).Single();

        await Cola().ProcesarLoteAsync();
        Assert.Equal(EstadoSunat.TicketPendiente, resumen.Estado);
        Assert.NotNull(resumen.Ticket);
        Assert.All(_context.Comprobantes, c => Assert.Equal(EstadoSunat.TicketPendiente, c.EstadoSunat));

        // Primero «en proceso» (98): se vuelve a consultar al minuto.
        proveedor.RespuestasTicket.Enqueue(RespuestaSunat.Excepcion("98", "En proceso"));
        await AdelantarTicketAsync();
        await Cola().ProcesarLoteAsync();
        var ticket = await _context.OutboxComprobantes.SingleAsync(o => o.Operacion == OperacionSunat.ConsultarTicket);
        Assert.Equal(EstadoOutboxComprobante.Pendiente, ticket.Estado);
        Assert.Equal(EstadoSunat.TicketPendiente, resumen.Estado);

        await AdelantarTicketAsync();
        await Cola().ProcesarLoteAsync();

        Assert.Equal(EstadoSunat.Aceptado, resumen.Estado);
        Assert.Equal("0", resumen.SunatCodigoRespuesta);
        var rutaCdr = Assert.IsType<string>(resumen.CdrRutaRelativa);
        var cdr = await File.ReadAllBytesAsync(Path.Combine(_carpeta, rutaCdr));
        Assert.Equal(AlmacenamientoComprobantesLocal.Sha256(cdr), resumen.CdrHashSha256);
        var boletas = await _context.Comprobantes.Include(c => c.Venta).ToListAsync();
        Assert.All(boletas, b =>
        {
            Assert.Equal(EstadoSunat.Aceptado, b.EstadoSunat);
            Assert.Equal(resumen.CdrRutaRelativa, b.CdrRutaRelativa);
            Assert.True(b.Venta.Declarada);
        });
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "")]
    [InlineData(false, "AQID")]
    [InlineData(true, null)]
    [InlineData(true, "")]
    [InlineData(true, "AQID")]
    public async Task Ticket_CodigoCeroSinCdrLegible_DejaPendienteElResumenOLaBaja(bool esBaja, string? contenido)
    {
        await AgregarEmisorAsync();
        _sunat = new ProveedorGuionado(new SunatProviderMock(), SunatSoapTests.ProveedorConEstadoDeTicket("0", contenido));
        var venta = await AgregarVentaAsync(esBaja ? ClienteRuc() : ClienteDni());
        var registro = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(esBaja ? "Factura" : "Boleta"));
        Assert.True(registro.IsSuccess, registro.Error);
        if (esBaja)
        {
            await Cola().ProcesarLoteAsync();
            var baja = await Bajas().DarDeBajaAsync(registro.Data!.Id, "ERROR EN LA OPERACION");
            Assert.True(baja.IsSuccess, baja.Error);
        }
        else
        {
            Assert.Single(await Resumenes().ArmarPendientesAsync());
        }

        await Cola().ProcesarLoteAsync();
        var anterior = await _context.Comprobantes.AsNoTracking().Include(c => c.Venta).SingleAsync();
        Assert.Equal(EstadoSunat.TicketPendiente, anterior.EstadoSunat);
        Assert.NotNull(anterior.Venta);
        Assert.Equal(esBaja, anterior.Venta.Declarada);

        await AdelantarTicketAsync();
        await Cola().ProcesarLoteAsync();

        var guardado = await _context.Comprobantes.AsNoTracking().Include(c => c.Venta).SingleAsync();
        var resumen = await _context.ResumenesDiarios.AsNoTracking().SingleAsync();
        Assert.Equal(esBaja ? TipoLoteResumen.ComunicacionBaja : TipoLoteResumen.ResumenBoletas, resumen.Tipo);
        Assert.Equal(EstadoSunat.TicketPendiente, resumen.Estado);
        Assert.Null(resumen.CdrRutaRelativa);
        Assert.Null(resumen.CdrHashSha256);
        Assert.Equal(anterior.EstadoSunat, guardado.EstadoSunat);
        Assert.Equal(anterior.Estado, guardado.Estado);
        Assert.NotEqual("Anulado", guardado.Estado);
        Assert.NotNull(guardado.Venta);
        Assert.Equal(anterior.Venta.Declarada, guardado.Venta.Declarada);
        Assert.Equal(anterior.CdrRutaRelativa, guardado.CdrRutaRelativa);
        Assert.Equal(anterior.CdrHashSha256, guardado.CdrHashSha256);
        var ticket = await _context.OutboxComprobantes.SingleAsync(o => o.Operacion == OperacionSunat.ConsultarTicket);
        Assert.Equal(EstadoOutboxComprobante.Pendiente, ticket.Estado);
        Assert.True(ticket.ProximoIntentoUtc > DateTime.UtcNow);
        Assert.Contains("CDR", ticket.UltimoError);
    }

    [Fact]
    public async Task Resumen_ConCdrValidoPeroSinRutaParaGuardarlo_SeVuelveAConsultar()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteDni());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"));
        var resumen = Assert.Single(await Resumenes().ArmarPendientesAsync());
        await Cola().ProcesarLoteAsync();
        resumen.XmlRutaRelativa = null;
        await AdelantarTicketAsync();

        await Cola().ProcesarLoteAsync();

        var guardado = await _context.ResumenesDiarios.AsNoTracking().SingleAsync();
        Assert.Equal(EstadoSunat.TicketPendiente, guardado.Estado);
        Assert.Null(guardado.CdrRutaRelativa);
        var boleta = await _context.Comprobantes.AsNoTracking().Include(c => c.Venta).SingleAsync();
        Assert.Equal(EstadoSunat.TicketPendiente, boleta.EstadoSunat);
        Assert.NotNull(boleta.Venta);
        Assert.False(boleta.Venta.Declarada);
        var ticket = await _context.OutboxComprobantes.SingleAsync(o => o.Operacion == OperacionSunat.ConsultarTicket);
        Assert.Equal(EstadoOutboxComprobante.Pendiente, ticket.Estado);
        Assert.True(ticket.ProximoIntentoUtc > DateTime.UtcNow);
        Assert.Contains("No se pudo guardar el CDR", ticket.UltimoError);
    }

    [Fact]
    public async Task Resumen_Rechazado_SusBoletasVuelvenAlSiguienteSoloAlReemitirlas()
    {
        await AgregarEmisorAsync();
        await AgregarGerenciaAsync();
        var proveedor = new ProveedorGuionado(new SunatProviderMock());
        _sunat = proveedor;
        var venta = await AgregarVentaAsync(ClienteDni());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"));
        var primero = (await Resumenes().ArmarPendientesAsync()).Single();
        await Cola().ProcesarLoteAsync();

        proveedor.RespuestasTicket.Enqueue(RespuestaSunat.DesdeCdr(CdrZip("2072", "El dato ingresado en ReferenceDate no es válido")));
        await AdelantarTicketAsync();
        await Cola().ProcesarLoteAsync();

        var boleta = await _context.Comprobantes.SingleAsync();
        Assert.Equal(EstadoSunat.Rechazado, primero.Estado);
        Assert.Equal(EstadoSunat.Rechazado, boleta.EstadoSunat);
        Assert.Contains("rechazado", (await _context.Notificaciones.SingleAsync()).Titulo);
        Assert.Empty(await Resumenes().ArmarPendientesAsync());

        // Corregida y reemitida, entra al siguiente resumen con el mismo número.
        var reemision = await Emision().EmitirAsync(boleta.Id);
        Assert.True(reemision.IsSuccess, reemision.Error);
        Assert.Equal(EstadoSunat.Firmado, boleta.EstadoSunat);
        var segundo = (await Resumenes().ArmarPendientesAsync()).Single();
        Assert.EndsWith("-2", segundo.Identificador);
        Assert.Equal("000001", boleta.Numero);
    }

    [Fact]
    public void Resumen_XmlConLosImportesDeCadaBoleta()
    {
        using var certificado = CertificadoDePrueba.Crear();
        var boleta = new DocumentoElectronico
        {
            Tipo = TipoComprobante.Boleta,
            Serie = "B001",
            Correlativo = 7,
            FechaEmision = new DateTime(2026, 11, 30, 10, 0, 0),
            Moneda = "PEN",
            Emisor = new EmisorDocumento("20455687765", "TEAM BENAVIDES S.R.L.", null, "CAL. VILLA HERMOZA 128", "040104", "0000"),
            Receptor = new ReceptorDocumento("1", "40112233", "JUAN PEREZ", null),
            Lineas =
            [
                Linea(1, TipoAfectacionIgv.Gravado, 100m, 18m, 18m),
                Linea(2, TipoAfectacionIgv.Exonerado, 30m, 0m, 0m),
                Linea(3, TipoAfectacionIgv.Inafecto, 20m, 0m, 0m),
                Linea(4, TipoAfectacionIgv.GravadoBonificaciones, 10m, 1.8m, 18m)
            ]
        };
        var xmlBoleta = FirmadorXml.Firmar(GeneradorUbl.GenerarInvoice(boleta), certificado).Contenido;

        var linea = LectorInvoice.LineaResumen(xmlBoleta, CondicionResumen.Adicionar);
        Assert.Equal(new LineaResumen("03", "B001-7", "1", "40112233", CondicionResumen.Adicionar, "PEN", 168m, 100m, 30m, 20m, 10m, 18m), linea);

        var resumen = GeneradorResumenDiario.Generar(boleta.Emisor, "RC-20261201-1",
            new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 1), [linea]);
        var firmado = FirmadorXml.Firmar(resumen, certificado).Contenido;
        Assert.True(FirmadorXml.VerificarFirma(firmado));

        var xml = XDocument.Load(new MemoryStream(firmado));
        var cbc = GeneradorUbl.Cbc;
        var sac = GeneradorResumenDiario.Sac;
        Assert.Equal("RC-20261201-1", xml.Root!.Element(cbc + "ID")!.Value);
        Assert.Equal("2026-11-30", xml.Root.Element(cbc + "ReferenceDate")!.Value);
        Assert.Equal("2026-12-01", xml.Root.Element(cbc + "IssueDate")!.Value);
        var linea1 = xml.Root.Element(sac + "SummaryDocumentsLine")!;
        Assert.Equal("1", linea1.Descendants(cbc + "ConditionCode").Single().Value);
        Assert.Equal("168.00", linea1.Element(sac + "TotalAmount")!.Value);
        Assert.Equal(new[] { "01:100.00", "02:30.00", "03:20.00", "05:10.00" },
            linea1.Elements(sac + "BillingPayment").Select(p => $"{p.Element(cbc + "InstructionID")!.Value}:{p.Element(cbc + "PaidAmount")!.Value}"));
        Assert.Equal("18.00", linea1.Element(GeneradorUbl.Cac + "TaxTotal")!.Element(cbc + "TaxAmount")!.Value);
    }

    [Theory]
    [InlineData("2026-12-01 10:05", "2026-12-01 10:59", false)]
    [InlineData("2026-12-01 10:59", "2026-12-01 11:00", true)]
    [InlineData("2026-12-01 23:10", "2026-12-01 23:30", true)]
    [InlineData("2026-12-01 23:30", "2026-12-01 23:59", false)]
    public void Programador_CadaHoraYAlCierreDeLas2330(string ultima, string ahora, bool toca)
    {
        var franja = ProgramadorResumen.Franja(DateTime.Parse(ultima));
        Assert.Equal(toca, ProgramadorResumen.Toca(franja, DateTime.Parse(ahora)));
        Assert.True(ProgramadorResumen.Toca(null, DateTime.Parse(ahora)));
    }

    // --- Anulación ---

    [Fact]
    public async Task Anular_FacturaQueNoSalio_SaleDeLaCola()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        var resultado = await Ventas().AnularComprobanteAsync(venta.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(EstadoOutboxComprobante.Cancelado, (await _context.OutboxComprobantes.SingleAsync()).Estado);
        Assert.Equal(0, await Cola().ProcesarLoteAsync());
    }

    [Theory]
    [InlineData("Factura", "F003", "FC03")]
    [InlineData("Boleta", "B003", "BC03")]
    [InlineData("Factura", "F001", "FC03")]
    [InlineData("Boleta", "B001", "BC03")]
    public async Task Anular_ComprobanteAceptado_EmiteNotaDeCreditoConTalonario03(
        string tipo, string serieOriginal, string serieNota)
    {
        await AgregarEmisorAsync();
        await SeriesComprobanteSeeder.SeedAsync(_context);
        var contador = await _context.SeriesComprobante.SingleAsync(s => s.Serie == serieNota);
        contador.NumeroInicial = 16;
        contador.UltimoNumero = 17;
        await _context.SaveChangesAsync();

        var esBoleta = tipo == "Boleta";
        var venta = await AgregarVentaAsync(esBoleta ? ClienteDni() : ClienteRuc());
        var ventas = Ventas();
        var registro = await ventas.RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(tipo, serieOriginal));
        Assert.True(registro.IsSuccess, registro.Error);
        if (esBoleta)
        {
            await Resumenes().ArmarPendientesAsync();
        }

        var cola = Cola();
        await cola.ProcesarLoteAsync();
        if (esBoleta)
        {
            await AdelantarTicketAsync();
            await cola.ProcesarLoteAsync();
        }

        var original = await _context.Comprobantes.SingleAsync();
        Assert.Equal(EstadoSunat.Aceptado, original.EstadoSunat);
        var resultado = await ventas.AnularComprobanteAsync(venta.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("Anulado", original.Estado);
        Assert.Equal(EstadoSunat.Aceptado, original.EstadoSunat); // el original sigue válido ante SUNAT

        var nota = await _context.Comprobantes.Include(c => c.DetallesNota).SingleAsync(c => c.Tipo == "NotaCredito");
        Assert.Equal(original.Id, nota.ComprobanteAfectadoId);
        Assert.Null(nota.VentaId);
        Assert.Equal(CatalogosSunat.NcAnulacionOperacion, nota.CodigoMotivoNota);
        Assert.Equal(serieNota, nota.Serie);
        Assert.Equal("000018", nota.Numero);
        Assert.Equal(18, contador.UltimoNumero);
        Assert.Equal(218m, nota.Total);
        Assert.Equal(2, nota.DetallesNota.Count);
        Assert.Equal(EstadoSunat.EnColaEnvio, nota.EstadoSunat);
        Assert.NotNull(nota.XmlRutaRelativa);
    }

    [Fact]
    public async Task Anular_BoletaEnResumen_SeBloquea()
    {
        await AgregarEmisorAsync();
        var boleta = await AgregarVentaAsync(ClienteDni());
        await Ventas().RegistrarComprobanteAsync(boleta.Id, new RegistrarComprobanteRequest("Boleta"));
        await Resumenes().ArmarPendientesAsync();

        var enResumen = await Ventas().AnularComprobanteAsync(boleta.Id);

        Assert.False(enResumen.IsSuccess);
        Assert.Contains("Resumen Diario", enResumen.Error);
        Assert.DoesNotContain(_context.Comprobantes, c => c.Estado == "Anulado");
    }

    [Fact]
    public async Task Descartar_NoEnviado_EliminaCuotasYColaYPermiteRegistrarDeNuevo()
    {
        _settings.EmisionAutomatica = false;
        var venta = await AgregarVentaAsync(ClienteRuc());
        var ventas = Ventas();
        var registro = await ventas.RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", CondicionPago: CondicionPagoComprobante.Credito,
            Cuotas: [new(1, venta.Total, HoraPeru.Hoy().AddDays(30))]));
        Assert.True(registro.IsSuccess, registro.Error);
        var comprobanteId = registro.Data!.Id;
        _context.OutboxComprobantes.Add(new OutboxComprobante
        {
            ComprobanteId = comprobanteId, Operacion = OperacionSunat.EnviarFactura,
            IdempotencyKey = $"descartar:{comprobanteId}"
        });
        await _context.SaveChangesAsync();

        var resultado = await ventas.DescartarComprobanteAsync(comprobanteId);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.True(resultado.Data);
        Assert.Empty(_context.Comprobantes);
        Assert.Empty(_context.CuotasComprobante);
        Assert.Empty(_context.OutboxComprobantes);
        Assert.Null(venta.Comprobante);
        Assert.Equal(EstadoVenta.Confirmada, venta.Estado);
        var nuevo = await ventas.RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"));
        Assert.True(nuevo.IsSuccess, nuevo.Error);
        Assert.NotEqual(comprobanteId, nuevo.Data!.Id);
    }

    [Theory]
    [InlineData("Anulado", EstadoSunat.NoEnviado, null, null, null, true, "está anulado")]
    [InlineData("Emitido", EstadoSunat.Firmado, null, null, null, true, "nunca se envió a SUNAT")]
    [InlineData("Emitido", EstadoSunat.NoEnviado, "ticket", null, null, true, "nunca se envió a SUNAT")]
    [InlineData("Emitido", EstadoSunat.NoEnviado, null, "cdr.zip", null, true, "nunca se envió a SUNAT")]
    [InlineData("Emitido", EstadoSunat.NoEnviado, null, null, "firmado.xml", true, "nunca se envió a SUNAT")]
    [InlineData("Emitido", EstadoSunat.NoEnviado, null, null, null, false, "de una venta")]
    public async Task Descartar_AnuladoConRastroSunatONota_NoElimina(
        string estado, EstadoSunat estadoSunat, string? ticket, string? cdr, string? xml, bool esVenta, string error)
    {
        var venta = await AgregarVentaAsync(ClienteRuc());
        var comprobante = new Comprobante
        {
            VentaId = esVenta ? venta.Id : null, Tipo = esVenta ? "Factura" : "NotaCredito",
            Estado = estado, EstadoSunat = estadoSunat, SunatTicket = ticket, CdrRutaRelativa = cdr, XmlRutaRelativa = xml
        };
        _context.Comprobantes.Add(comprobante);
        await _context.SaveChangesAsync();

        var resultado = await Ventas().DescartarComprobanteAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Contains(error, resultado.Error);
        Assert.Single(_context.Comprobantes);
    }

    [Fact]
    public async Task Descartar_Inexistente_DevuelveNotFound()
    {
        var resultado = await Ventas().DescartarComprobanteAsync(Guid.NewGuid());

        Assert.Equal(ServiceResultStatus.NotFound, resultado.Status);
    }

    // --- Notas de crédito / débito y comunicación de baja (Paso 5) ---

    [Theory]
    [InlineData("NotaCredito", -40, 178)]
    [InlineData("NotaDebito", 40, 258)]
    public async Task Saldo_NotaVigenteAlCredito_AjustaDetalleYListadoSinCambiarTotalNiCuotas(
        string tipo, int ajusteEsperado, int saldoEsperado)
    {
        _settings.EmisionAutomatica = false;
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        var registro = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", CondicionPago: CondicionPagoComprobante.Credito,
            Cuotas: [new(1, 100m, HoraPeru.Hoy().AddDays(30)), new(2, 118m, HoraPeru.Hoy().AddDays(60))]));
        Assert.True(registro.IsSuccess, registro.Error);
        var comprobanteId = registro.Data!.Id;
        var cuotasAntes = await _context.CuotasComprobante.AsNoTracking()
            .Where(c => c.ComprobanteId == comprobanteId).OrderBy(c => c.Numero)
            .Select(c => new { c.Id, c.ComprobanteId, c.Numero, c.Monto, c.FechaVencimiento, c.Activo, c.FechaCreacion, c.FechaModificacion })
            .ToListAsync();
        Assert.Equal(2, cuotasAntes.Count);
        _context.Comprobantes.Add(new Comprobante
        {
            ComprobanteAfectadoId = comprobanteId, Tipo = tipo, Estado = "Emitido",
            EstadoSunat = EstadoSunat.Aceptado, Total = 40m, Activo = true, Moneda = "PEN"
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var resultado = await Ventas().GetByIdAsync(venta.Id);
        var listado = await Ventas().GetAllAsync(new());

        Assert.True(resultado.IsSuccess, resultado.Error);
        var detalle = resultado.Data!;
        Assert.Equal((decimal)ajusteEsperado, detalle.AjusteNotas);
        Assert.Equal((decimal)saldoEsperado, detalle.Saldo);
        Assert.Equal("Pendiente", detalle.EstadoPago);
        Assert.Equal(218m, detalle.Total);
        Assert.Equal(218m, detalle.Comprobante!.Total);
        var fila = Assert.Single(listado);
        Assert.Equal(detalle.AjusteNotas, fila.AjusteNotas);
        Assert.Equal(detalle.Saldo, fila.Saldo);
        Assert.Equal(detalle.EstadoPago, fila.EstadoPago);
        Assert.Equal(218m, fila.Total);
        Assert.Equal(218m, (await _context.Ventas.AsNoTracking().SingleAsync(v => v.Id == venta.Id)).Total);
        var cuotasDespues = await _context.CuotasComprobante.AsNoTracking()
            .Where(c => c.ComprobanteId == comprobanteId).OrderBy(c => c.Numero)
            .Select(c => new { c.Id, c.ComprobanteId, c.Numero, c.Monto, c.FechaVencimiento, c.Activo, c.FechaCreacion, c.FechaModificacion })
            .ToListAsync();
        Assert.Equal(cuotasAntes, cuotasDespues);
    }

    [Fact]
    public async Task Saldo_NotaCreditoAlContadoPagado_ConservaSaldoCeroYEstadoPagado()
    {
        _settings.EmisionAutomatica = false;
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        var registro = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));
        Assert.True(registro.IsSuccess, registro.Error);
        _context.Pagos.Add(new Pago
        {
            VentaId = venta.Id, Monto = venta.Total,
            MetodoPago = new MetodoPago { Codigo = "EFECTIVO", Nombre = "Efectivo" }, Activo = true
        });
        _context.Comprobantes.Add(new Comprobante
        {
            ComprobanteAfectadoId = registro.Data!.Id, Tipo = "NotaCredito", Estado = "Emitido",
            EstadoSunat = EstadoSunat.Aceptado, Total = 40m, Activo = true, Moneda = "PEN"
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var resultado = await Ventas().GetByIdAsync(venta.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(-40m, resultado.Data!.AjusteNotas);
        Assert.Equal(0m, resultado.Data.Saldo);
        Assert.Equal("Pagado", resultado.Data.EstadoPago);
        Assert.Equal(218m, resultado.Data.Total);
        Assert.Equal(218m, resultado.Data.TotalPagado);
    }

    [Theory]
    [InlineData(true, "Emitido", EstadoSunat.Rechazado)]
    [InlineData(false, "Emitido", EstadoSunat.Aceptado)]
    [InlineData(true, "Anulado", EstadoSunat.Aceptado)]
    public async Task Saldo_NotaCreditoSinVigencia_NoAjustaDetalleNiListado(
        bool activo, string estado, EstadoSunat estadoSunat)
    {
        _settings.EmisionAutomatica = false;
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        var registro = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", CondicionPago: CondicionPagoComprobante.Credito,
            Cuotas: [new(1, venta.Total, HoraPeru.Hoy().AddDays(30))]));
        Assert.True(registro.IsSuccess, registro.Error);
        _context.Comprobantes.Add(new Comprobante
        {
            ComprobanteAfectadoId = registro.Data!.Id, Tipo = "NotaCredito", Estado = estado,
            EstadoSunat = estadoSunat, Total = 40m, Activo = activo, Moneda = "PEN"
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var resultado = await Ventas().GetByIdAsync(venta.Id);
        var listado = await Ventas().GetAllAsync(new());

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(0m, resultado.Data!.AjusteNotas);
        Assert.Equal(218m, resultado.Data.Saldo);
        Assert.Equal("Pendiente", resultado.Data.EstadoPago);
        var fila = Assert.Single(listado);
        Assert.Equal(0m, fila.AjusteNotas);
        Assert.Equal(218m, fila.Saldo);
        Assert.Equal("Pendiente", fila.EstadoPago);
    }

    [Fact]
    public async Task Saldo_VariasNotas_SumaSoloLasDelComprobanteAfectadoYDescuentaPagos()
    {
        _settings.EmisionAutomatica = false;
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        var otraVenta = await AgregarVentaAsync(ClienteDni());
        var registro = await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", CondicionPago: CondicionPagoComprobante.Credito,
            Cuotas: [new(1, venta.Total, HoraPeru.Hoy().AddDays(30))]));
        var otroRegistro = await Ventas().RegistrarComprobanteAsync(otraVenta.Id, new RegistrarComprobanteRequest("Boleta"));
        Assert.True(registro.IsSuccess, registro.Error);
        Assert.True(otroRegistro.IsSuccess, otroRegistro.Error);
        foreach (var (afectadoId, tipo, monto) in new[]
        {
            (registro.Data!.Id, "NotaCredito", 40m),
            (registro.Data.Id, "NotaCredito", 10m),
            (registro.Data.Id, "NotaDebito", 20m),
            (registro.Data.Id, "Boleta", 100m),
            (otroRegistro.Data!.Id, "NotaCredito", 60m)
        })
        {
            _context.Comprobantes.Add(new Comprobante
            {
                ComprobanteAfectadoId = afectadoId, Tipo = tipo, Estado = "Emitido",
                EstadoSunat = EstadoSunat.Aceptado, Total = monto, Activo = true, Moneda = "PEN"
            });
        }
        _context.Pagos.Add(new Pago
        {
            VentaId = venta.Id, Monto = 50m,
            MetodoPago = new MetodoPago { Codigo = "EFECTIVO", Nombre = "Efectivo" }, Activo = true
        });
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var resultado = await Ventas().GetByIdAsync(venta.Id);
        var listado = await Ventas().GetAllAsync(new());

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(-30m, resultado.Data!.AjusteNotas);
        Assert.Equal(138m, resultado.Data.Saldo);
        Assert.Equal("Parcial", resultado.Data.EstadoPago);
        var fila = Assert.Single(listado, v => v.Id == venta.Id);
        Assert.Equal(-30m, fila.AjusteNotas);
        Assert.Equal(138m, fila.Saldo);
        Assert.Equal("Parcial", fila.EstadoPago);
        var otraFila = Assert.Single(listado, v => v.Id == otraVenta.Id);
        Assert.Equal(-60m, otraFila.AjusteNotas);
        Assert.Equal(158m, otraFila.Saldo);
    }

    [Fact]
    public async Task Nota_DevolucionTotal_SeEmiteFirmaYSunatAcepta()
    {
        await AgregarEmisorAsync();
        var factura = await AgregarVentaAsync(ClienteRuc());
        var comp = await Ventas().RegistrarComprobanteAsync(factura.Id, new RegistrarComprobanteRequest("Factura"));
        await Cola().ProcesarLoteAsync(); // SUNAT (mock) acepta la factura

        var res = await Notas().EmitirNotaAsync(comp.Data!.Id,
            new EmitirNotaRequest(nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcDevolucionTotal));

        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal("FC01", res.Data!.Serie);
        Assert.Equal(218m, res.Data.Total);

        var nota = await _context.Comprobantes.Include(c => c.DetallesNota).FirstAsync(c => c.Tipo == "NotaCredito");
        Assert.Null(nota.VentaId);
        Assert.Equal(2, nota.DetallesNota.Count);
        Assert.Equal(EstadoSunat.EnColaEnvio, nota.EstadoSunat);

        await Cola().ProcesarLoteAsync(); // sendBill de la nota
        await _context.Entry(nota).ReloadAsync();
        Assert.Contains(nota.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
        Assert.NotNull(nota.CdrRutaRelativa);

        // El comprobante afectado sigue válido (decisión 8).
        var original = await _context.Comprobantes.FirstAsync(c => c.Tipo == "Factura");
        Assert.Equal(EstadoSunat.Aceptado, original.EstadoSunat);
        Assert.NotEqual("Anulado", original.Estado);
    }

    [Fact]
    public async Task Nota_DevolucionPorItem_EscalaLaCantidad()
    {
        await AgregarEmisorAsync();
        var factura = await AgregarVentaAsync(ClienteRuc());
        var comp = await Ventas().RegistrarComprobanteAsync(factura.Id, new RegistrarComprobanteRequest("Factura"));
        await Cola().ProcesarLoteAsync();

        var repuesto = (await _context.Ventas.Include(v => v.Detalles).FirstAsync(v => v.Id == factura.Id))
            .Detalles.First(d => d.TipoItem == TipoItemServicio.Repuesto); // 2 × S/ 50 + IGV

        var res = await Notas().EmitirNotaAsync(comp.Data!.Id,
            new EmitirNotaRequest(nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcDevolucionPorItem,
                Items: new[] { new ItemNotaCredito(repuesto.Id, 1) }));

        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal(59m, res.Data!.Total); // 1 × 50 + 18%

        var nota = await _context.Comprobantes.Include(c => c.DetallesNota).FirstAsync(c => c.Tipo == "NotaCredito");
        var linea = Assert.Single(nota.DetallesNota);
        Assert.Equal(1m, linea.Cantidad);
        Assert.Equal(50m, linea.ValorVenta);
        Assert.Equal(9m, linea.Igv);
    }

    [Fact]
    public async Task Nota_Debito_PorMonto_UnaLineaConIgv()
    {
        await AgregarEmisorAsync();
        var factura = await AgregarVentaAsync(ClienteRuc());
        var comp = await Ventas().RegistrarComprobanteAsync(factura.Id, new RegistrarComprobanteRequest("Factura"));
        await Cola().ProcesarLoteAsync();

        var res = await Notas().EmitirNotaAsync(comp.Data!.Id,
            new EmitirNotaRequest(nameof(TipoComprobante.NotaDebito), CatalogosSunat.NdInteresesPorMora, MontoDebito: 118m));

        Assert.True(res.IsSuccess, res.Error);
        Assert.Equal("FD01", res.Data!.Serie);
        Assert.Equal(118m, res.Data.Total);

        var nota = await _context.Comprobantes.Include(c => c.DetallesNota).FirstAsync(c => c.Tipo == "NotaDebito");
        var linea = Assert.Single(nota.DetallesNota);
        Assert.Equal(100m, linea.ValorVenta);
        Assert.Equal(18m, linea.Igv);
    }

    [Fact]
    public async Task Nota_SobreComprobanteNoAceptado_SeRechaza()
    {
        await AgregarEmisorAsync();
        var factura = await AgregarVentaAsync(ClienteRuc());
        var comp = await Ventas().RegistrarComprobanteAsync(factura.Id, new RegistrarComprobanteRequest("Factura"));
        // No se procesa la cola: la factura sigue EnColaEnvio, no aceptada.

        var res = await Notas().EmitirNotaAsync(comp.Data!.Id,
            new EmitirNotaRequest(nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcAnulacionOperacion));

        Assert.False(res.IsSuccess);
        Assert.Contains("aceptó", res.Error);
    }

    [Fact]
    public async Task Baja_Factura_LaDejaDadaDeBaja()
    {
        await AgregarEmisorAsync();
        var factura = await AgregarVentaAsync(ClienteRuc());
        var comp = await Ventas().RegistrarComprobanteAsync(factura.Id, new RegistrarComprobanteRequest("Factura"));
        await Cola().ProcesarLoteAsync();

        var res = await Bajas().DarDeBajaAsync(comp.Data!.Id, "ERROR EN LA OPERACION");

        Assert.True(res.IsSuccess, res.Error);
        var original = await _context.Comprobantes.FirstAsync(c => c.Tipo == "Factura");
        Assert.Equal(EstadoSunat.BajaSolicitada, original.EstadoSunat);
        var resumen = await _context.ResumenesDiarios.FirstAsync(r => r.Tipo == TipoLoteResumen.ComunicacionBaja);
        Assert.StartsWith("RA-", resumen.Identificador);

        await Cola().ProcesarLoteAsync(); // sendSummary → ticket
        await AdelantarTicketAsync();
        await Cola().ProcesarLoteAsync(); // getStatus → CDR aceptado

        await _context.Entry(original).ReloadAsync();
        Assert.Equal(EstadoSunat.DadoDeBaja, original.EstadoSunat);
        Assert.Equal("Anulado", original.Estado);
    }

    [Fact]
    public async Task Baja_Boleta_SeRechaza()
    {
        await AgregarEmisorAsync();
        var boleta = await AgregarVentaAsync(ClienteDni());
        var comp = await Ventas().RegistrarComprobanteAsync(boleta.Id, new RegistrarComprobanteRequest("Boleta"));

        var res = await Bajas().DarDeBajaAsync(comp.Data!.Id, "X");

        Assert.False(res.IsSuccess);
        Assert.Contains("factura", res.Error);
    }

    // --- Avisos y seguimiento ---

    [Fact]
    public async Task Aviso_BoletasConDosDiasSinAceptar_UnaVezPorDia()
    {
        await AgregarEmisorAsync();
        await AgregarGerenciaAsync();
        var venta = await AgregarVentaAsync(ClienteDni());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Boleta"));
        (await _context.Comprobantes.SingleAsync()).FechaCreacion = DateTime.UtcNow.AddDays(-3);
        await _context.SaveChangesAsync();

        Assert.Equal(1, await Resumenes().AvisarBoletasAtrasadasAsync());
        Assert.Equal(1, await Resumenes().AvisarBoletasAtrasadasAsync());

        var aviso = await _context.Notificaciones.SingleAsync();
        Assert.Contains("1 boleta", aviso.Titulo);
    }

    [Fact]
    public async Task Pendientes_MuestraLoQueSunatNoAceptoConElEstadoDeLaCola()
    {
        await AgregarEmisorAsync();
        var venta = await AgregarVentaAsync(ClienteRuc());
        await Ventas().RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest("Factura"));

        var pendientes = await SeguimientoFacturacion.ListarAsync(_context);

        var factura = Assert.Single(pendientes.Comprobantes);
        Assert.Equal("EnColaEnvio", factura.EstadoSunat);
        Assert.Equal("Pendiente", factura.EstadoCola);

        await Cola().ProcesarLoteAsync();
        Assert.Empty((await SeguimientoFacturacion.ListarAsync(_context)).Comprobantes);
    }

    // --- Beta real: solo con SUNAT_BETA=1 ---

    [FactSunatBeta]
    public async Task Beta_ResumenDiarioDeBoletas_SendSummaryYGetStatus()
    {
        _settings.Modo = FacturacionSettings.ModoBeta;
        await AgregarEmisorAsync("20455687765", "TEAM BENAVIDES S.R.L.",
            "CAL. VILLA HERMOZA NRO. 128 BAR. CERRITO LOS ALVAREZ, CERRO COLORADO - AREQUIPA - AREQUIPA", "040104");
        _pfx = ConfiguracionEmisorService.CertificadoAutofirmado("20455687765", "TEAM BENAVIDES S.R.L.", CertificadoDePrueba.Password);
        _sunat = new SunatProviderSoap(new HttpClient { Timeout = TimeSpan.FromSeconds(20) },
            new CredencialesSunatEmisor(_context, Opciones), Opciones, NullLogger<SunatProviderSoap>.Instance);

        // Serie propia de la prueba y número único, para no chocar con corridas anteriores.
        var serie = new SerieComprobante { TipoComprobante = TipoComprobante.Boleta, Serie = "B002", Activo = true,
            NumeroInicial = (int)((DateTime.UtcNow - new DateTime(2026, 1, 1)).TotalSeconds % 9_000_000) * 10 };
        _context.SeriesComprobante.Add(serie);
        await _context.SaveChangesAsync();

        await Ventas().RegistrarComprobanteAsync((await AgregarVentaAsync(ClienteDni())).Id, new RegistrarComprobanteRequest("Boleta", Serie: "B002"));
        await Ventas().RegistrarComprobanteAsync((await AgregarVentaAsync(ClienteSinDocumento())).Id, new RegistrarComprobanteRequest("Boleta", Serie: "B002"));
        var resumen = (await Resumenes().ArmarPendientesAsync()).Single();

        await Cola().ProcesarLoteAsync();
        var envio = await _context.OutboxComprobantes.SingleAsync(o => o.Operacion == OperacionSunat.EnviarResumenBoletas);
        _salida.WriteLine($"{resumen.Identificador}: ticket {resumen.Ticket} · cola {envio.Estado} {envio.UltimoError} · " +
            $"{resumen.Estado} [{resumen.SunatCodigoRespuesta}] {resumen.SunatDescripcionRespuesta}");
        Assert.NotNull(resumen.Ticket);

        for (var i = 0; i < 8 && resumen.Estado == EstadoSunat.TicketPendiente; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            await AdelantarTicketAsync();
            var inicio = DateTime.UtcNow;
            await Cola().ProcesarLoteAsync();
            var consulta = await _context.OutboxComprobantes.SingleAsync(o => o.Operacion == OperacionSunat.ConsultarTicket);
            _salida.WriteLine($"Consulta {i + 1} ({(DateTime.UtcNow - inicio).TotalSeconds:0.0} s): {resumen.Estado} " +
                $"[{resumen.SunatCodigoRespuesta}] {resumen.SunatDescripcionRespuesta} · cola {consulta.Estado} {consulta.UltimoError}");
        }

        Assert.Contains(resumen.Estado, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
        Assert.All(_context.Comprobantes, c => Assert.Contains(c.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones }));
    }

    // --- Datos ---

    private async Task AdelantarTicketAsync()
    {
        foreach (var trabajo in _context.OutboxComprobantes.Where(o => o.Operacion == OperacionSunat.ConsultarTicket && o.Estado == EstadoOutboxComprobante.Pendiente))
        {
            trabajo.ProximoIntentoUtc = DateTime.UtcNow.AddSeconds(-1);
        }
        await _context.SaveChangesAsync();
    }

    private static byte[] CdrZip(string codigo, string descripcion) =>
        PaqueteSunat.Comprimir("R-20123456789-01-F001-1", Encoding.UTF8.GetBytes($"""
            <ar:ApplicationResponse xmlns:ar="urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2"
                xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cac:DocumentResponse>
                <cac:Response><cbc:ResponseCode>{codigo}</cbc:ResponseCode><cbc:Description>{descripcion}</cbc:Description></cac:Response>
              </cac:DocumentResponse>
            </ar:ApplicationResponse>
            """));

    private static LineaDocumento Linea(int orden, TipoAfectacionIgv afectacion, decimal valor, decimal igv, decimal porcentaje) => new()
    {
        Orden = orden, Descripcion = "ITEM", CodigoUnidad = CatalogosSunat.UnidadBien, Cantidad = 1,
        Afectacion = afectacion, ValorVenta = valor, Igv = igv, PorcentajeIgv = porcentaje
    };

    private async Task AgregarEmisorAsync(
        string ruc = "20123456789", string razonSocial = "TEAM BENAVIDES S.R.L.",
        string direccion = "AV. EJEMPLO 123, AREQUIPA", string ubigeo = "040101")
    {
        _context.EmisoresElectronicos.Add(new EmisorElectronico
        {
            Ruc = ruc, RazonSocial = razonSocial, DireccionFiscal = direccion, Ubigeo = ubigeo,
            CodigoEstablecimiento = "0000", Ambiente = AmbienteSunat.Beta, CertificadoRutaRelativa = "prueba.pfx", Activo = true
        });
        await _context.SaveChangesAsync();
    }

    private async Task<Guid> AgregarGerenciaAsync()
    {
        var rol = new Rol { Id = Guid.NewGuid(), Nombre = RolesDefinidos.GerenciaAdmin, Activo = true };
        var usuario = new Usuario { Id = Guid.NewGuid(), UserName = "gerencia@prueba.pe", Email = "gerencia@prueba.pe", NombreCompleto = "Gerencia", Activo = true };
        _context.Roles.Add(rol);
        _context.Users.Add(usuario);
        _context.UsuarioRoles.Add(new UsuarioRol { UsuarioId = usuario.Id, RolId = rol.Id });
        await _context.SaveChangesAsync();
        return usuario.Id;
    }

    private static Cliente ClienteRuc() => new()
    {
        Id = Guid.NewGuid(), TipoDocumento = TipoDocumentoCliente.RUC, NumeroDocumento = "20100066603",
        RazonSocial = "CLIENTE DE PRUEBA S.A.C.", NombreCompleto = "CLIENTE DE PRUEBA S.A.C.", Activo = true
    };

    private static Cliente ClienteDni() => new()
    {
        Id = Guid.NewGuid(), TipoDocumento = TipoDocumentoCliente.DNI, NumeroDocumento = "40112233", NombreCompleto = "JUAN PEREZ", Activo = true
    };

    private static Cliente ClienteSinDocumento() => new()
    {
        Id = Guid.NewGuid(), NombreCompleto = "Cliente de mostrador", Activo = true
    };

    /// <summary>Venta confirmada con un repuesto (2 × S/ 50 + IGV) y mano de obra con IGV incluido (S/ 100): S/ 218.</summary>
    private async Task<Venta> AgregarVentaAsync(Cliente cliente)
    {
        var categoria = new CategoriaProducto { Id = Guid.NewGuid(), Nombre = "Lubricantes", Activo = true };
        var producto = new Producto { Id = Guid.NewGuid(), Categoria = categoria, CategoriaId = categoria.Id, Codigo = $"P-{Guid.NewGuid():N}"[..12], Nombre = "ACEITE YAMALUBE 1L", Activo = true };
        var venta = new Venta
        {
            Id = Guid.NewGuid(), Cliente = cliente, ClienteId = cliente.Id, Estado = EstadoVenta.Confirmada, Fecha = DateTime.UtcNow, Activo = true,
            Detalles =
            [
                new DetalleVenta
                {
                    Id = Guid.NewGuid(), Producto = producto, ProductoId = producto.Id, TipoItem = TipoItemServicio.Repuesto,
                    Cantidad = 2, PrecioUnitario = 50m, TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                    SubtotalGravado = 100m, PorcentajeIgvAplicado = 18m, MontoIgv = 18m, Total = 118m, Activo = true
                },
                new DetalleVenta
                {
                    Id = Guid.NewGuid(), TipoItem = TipoItemServicio.ManoDeObra, Cantidad = 1, PrecioUnitario = 84.75m, PrecioUnitarioConIgv = 100m,
                    TipoAfectacionIgv = TipoAfectacionIgv.Gravado, SubtotalGravado = 84.75m, PorcentajeIgvAplicado = 18m, MontoIgv = 15.25m, Total = 100m,
                    FechaCreacion = DateTime.UtcNow.AddSeconds(1), Activo = true
                }
            ]
        };
        venta.Total = 218m;
        venta.SubtotalGravado = 184.75m;
        venta.MontoIgv = 33.25m;
        _context.Ventas.Add(venta);
        await _context.SaveChangesAsync();
        return venta;
    }
}

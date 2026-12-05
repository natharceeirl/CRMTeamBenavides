using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Security.Cryptography.X509Certificates;
using Xunit;
using Xunit.Abstractions;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Prueba contra el ambiente Beta real de SUNAT. Se omite salvo con la variable de entorno
/// <c>SUNAT_BETA=1</c>, porque sale a internet.
/// </summary>
public sealed class FactSunatBetaAttribute : FactAttribute
{
    public FactSunatBetaAttribute()
    {
        if (Environment.GetEnvironmentVariable("SUNAT_BETA") != "1")
        {
            Skip = "Solo con SUNAT_BETA=1: envía comprobantes al ambiente Beta de SUNAT.";
        }
    }
}

/// <summary>
/// Emisión de punta a punta con el SUNAT simulado: firmar, guardar en disco con su hash,
/// enviar la factura, guardar el CDR y declarar la venta (D9).
/// </summary>
public class EmisionElectronicaServiceTests : IDisposable
{
    public void Dispose()
    {
        _context.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); }
        catch (IOException) { /* Un archivo tomado por el antivirus: queda en %TEMP%. */ }
    }

    public EmisionElectronicaServiceTests(ITestOutputHelper salida)
    {
        _salida = salida;
    }

    private readonly ITestOutputHelper _salida;

    [Fact]
    public void Registro_MockUsaElSimulado_BetaYProduccionElClienteSoap_YUnModoDesconocidoFalla()
    {
        using (var mock = ProveedorDeServicios(FacturacionSettings.ModoMock))
        using (var alcance = mock.CreateScope())
        {
            Assert.NotNull(alcance.ServiceProvider.GetRequiredService<IEmisionElectronicaService>());
            Assert.NotNull(alcance.ServiceProvider.GetRequiredService<ConfiguracionEmisorService>());
            Assert.IsType<SunatProviderMock>(alcance.ServiceProvider.GetRequiredService<ISunatProvider>());
        }

        foreach (var modo in new[] { FacturacionSettings.ModoBeta, FacturacionSettings.ModoProduccion })
        {
            using var real = ProveedorDeServicios(modo);
            using var alcance = real.CreateScope();
            Assert.IsType<SunatProviderSoap>(alcance.ServiceProvider.GetRequiredService<ISunatProvider>());
        }

        using var otro = ProveedorDeServicios("Otro");
        using var alcanceOtro = otro.CreateScope();
        Assert.Throws<ConfiguracionFacturacionException>(() => alcanceOtro.ServiceProvider.GetRequiredService<ISunatProvider>());
    }

    private ServiceProvider ProveedorDeServicios(string modo)
    {
        var configuracion = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Facturacion:Modo"] = modo,
                ["Facturacion:RutaArchivos"] = _carpeta,
                ["Facturacion:RutaCertificados"] = _carpeta
            })
            .Build();

        var servicios = new ServiceCollection();
        servicios.AddLogging();
        servicios.AddSingleton<IWebHostEnvironment>(new EntornoDePrueba(_carpeta));
        servicios.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        servicios.AddScoped<IAuditoriaService, SinAuditoria>();
        servicios.AddFacturacionElectronica(configuracion);
        return servicios.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    internal sealed class EntornoDePrueba(string raiz) : IWebHostEnvironment
    {
        public string WebRootPath { get; set; } = raiz;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ApplicationName { get; set; } = "CRMTeamBenavides.Api";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = raiz;
        public string EnvironmentName { get; set; } = "Testing";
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

    private static readonly byte[] Pfx = CertificadoDePrueba.Pfx();
    private static readonly DateTime FechaEmisionUtc = new(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private readonly string _carpeta = FacturacionElectronicaTests.CarpetaTemporal();
    private readonly SunatProviderMock _sunat = new();

    private EmisionElectronicaService Servicio(
        ISunatProvider? sunat = null, string modo = FacturacionSettings.ModoMock, byte[]? pfx = null,
        IAuditoriaService? auditoria = null) => new(
        _context,
        new AlmacenamientoComprobantesLocal(_carpeta),
        new CertificadoFijo(pfx ?? Pfx),
        sunat ?? _sunat,
        auditoria ?? new SinAuditoria(),
        Options.Create(new FacturacionSettings { Modo = modo }),
        NullLogger<EmisionElectronicaService>.Instance);

    private sealed class ProveedorQueFalla(Exception error) : ISunatProvider
    {
        public string Modo => FacturacionSettings.ModoBeta;
        public Task<RespuestaSunat> EnviarComprobanteAsync(string nombreZip, byte[] zip, CancellationToken ct = default) => throw error;
        public Task<RespuestaTicketSunat> EnviarResumenAsync(string nombreZip, byte[] zip, CancellationToken ct = default) => throw error;
        public Task<RespuestaSunat> ConsultarTicketAsync(string ticket, CancellationToken ct = default) => throw error;
        public bool ConsultaCdrDisponible => false;
        public Task<RespuestaSunat> ConsultarCdrAsync(string ruc, string codigoTipo, string serie, int numero, CancellationToken ct = default) => throw error;
    }

    [Fact]
    public async Task Emitir_FirmaYEnviaEnUnSoloPaso()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());

        var resultado = await Servicio().EmitirAsync(comprobante.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(EstadoSunat.Aceptado, comprobante.EstadoSunat);
        Assert.NotNull(comprobante.XmlRutaRelativa);
        Assert.NotNull(comprobante.CdrRutaRelativa);
    }

    [Fact]
    public async Task Enviar_BoletaEnBeta_SeEnviaSolaParaValidarSuXml()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Boleta, "B001", ClienteDni());

        var resultado = await Servicio(modo: FacturacionSettings.ModoBeta).EmitirAsync(comprobante.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(EstadoSunat.Aceptado, comprobante.EstadoSunat);
    }

    [Fact]
    public async Task Enviar_FaltaConfiguracion_NoSeCuentaComoFaltaDeRespuesta()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio(new ProveedorQueFalla(new ConfiguracionFacturacionException("Falta la clave SOL.")));
        await servicio.GenerarYFirmarAsync(comprobante.Id);

        var resultado = await servicio.EnviarComprobanteAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Equal("Falta la clave SOL.", resultado.Error);
        Assert.Null(comprobante.SunatDescripcionRespuesta);
        Assert.Equal(EstadoSunat.Firmado, comprobante.EstadoSunat);
    }

    [Fact]
    public async Task Enviar_TimeoutDeSunat_QuedaFirmadoParaReintentar()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio(new ProveedorQueFalla(new TaskCanceledException("timeout")));
        await servicio.GenerarYFirmarAsync(comprobante.Id);

        var resultado = await servicio.EnviarComprobanteAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Contains("reintentar", resultado.Error);
        Assert.Contains("1033", resultado.Error);
        Assert.Contains("conciliación manual", resultado.Error);
        Assert.Equal(EstadoSunat.Firmado, comprobante.EstadoSunat);
        Assert.Equal(resultado.Error, comprobante.SunatDescripcionRespuesta);
    }

    // --- SUNAT Beta de verdad: solo con SUNAT_BETA=1 (sale a internet con el RUC de Team Benavides) ---

    private const string RucTeamBenavides = "20455687765";
    private static int _secuenciaBeta;

    /// <summary>Correlativo distinto en cada corrida, para que Beta no responda 1033 de entrada.</summary>
    private static string NumeroUnico()
    {
        var segundos = (long)(DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
        return ((segundos % 9_000_000) * 10 + Interlocked.Increment(ref _secuenciaBeta) % 10).ToString();
    }

    private async Task<EmisionElectronicaService> ServicioBetaAsync()
    {
        await AgregarEmisorAsync(RucTeamBenavides, "TEAM BENAVIDES S.R.L.", null,
            "CAL. VILLA HERMOZA NRO. 128 BAR. CERRITO LOS ALVAREZ, CERRO COLORADO - AREQUIPA - AREQUIPA", "040104");

        var opciones = Options.Create(new FacturacionSettings { Modo = FacturacionSettings.ModoBeta });
        var soap = new SunatProviderSoap(
            new HttpClient { Timeout = TimeSpan.FromSeconds(60) },
            new CredencialesSunatEmisor(_context, opciones),
            opciones,
            NullLogger<SunatProviderSoap>.Instance);

        var pfx = ConfiguracionEmisorService.CertificadoAutofirmado(RucTeamBenavides, "TEAM BENAVIDES S.R.L.", CertificadoDePrueba.Password);
        return Servicio(soap, FacturacionSettings.ModoBeta, pfx);
    }

    private void Mostrar(string caso, Comprobante comprobante, ServiceResult<ResultadoEmision> resultado) =>
        _salida.WriteLine($"{caso}: {comprobante.Serie}-{comprobante.Numero} → {comprobante.EstadoSunat} " +
            $"[{comprobante.SunatCodigoRespuesta}] {comprobante.SunatDescripcionRespuesta} {resultado.Error} " +
            string.Join(" | ", resultado.Data?.Observaciones ?? []));

    [FactSunatBeta]
    public async Task Beta_FacturaGravada_RepuestoYManoDeObra()
    {
        var servicio = await ServicioBetaAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc(), NumeroUnico(), fechaUtc: DateTime.UtcNow);

        var resultado = await servicio.EmitirAsync(comprobante.Id);
        Mostrar("Factura gravada", comprobante, resultado);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Contains(comprobante.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
        Assert.NotNull(comprobante.CdrRutaRelativa);
    }

    [FactSunatBeta]
    public async Task Beta_FacturaConExoneradoInafectoYGratuita()
    {
        var servicio = await ServicioBetaAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc(), NumeroUnico(),
            fechaUtc: DateTime.UtcNow, extras: LineasExoneradaInafectaYGratuita());

        var resultado = await servicio.EmitirAsync(comprobante.Id);
        Mostrar("Factura mixta", comprobante, resultado);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Contains(comprobante.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }

    [FactSunatBeta]
    public async Task Beta_BoletaConDni()
    {
        var servicio = await ServicioBetaAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Boleta, "B001", ClienteDni(), NumeroUnico(), fechaUtc: DateTime.UtcNow);

        var resultado = await servicio.EmitirAsync(comprobante.Id);
        Mostrar("Boleta con DNI", comprobante, resultado);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Contains(comprobante.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }

    [FactSunatBeta]
    public async Task Beta_BoletaSinDocumento_ClientesVarios()
    {
        var servicio = await ServicioBetaAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Boleta, "B001", ClienteSinDocumento(), NumeroUnico(), fechaUtc: DateTime.UtcNow);

        var resultado = await servicio.EmitirAsync(comprobante.Id);
        Mostrar("Boleta sin documento", comprobante, resultado);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Contains(comprobante.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }

    [FactSunatBeta]
    public async Task Beta_ReenvioDeUnaFacturaAceptada()
    {
        var servicio = await ServicioBetaAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc(), NumeroUnico(), fechaUtc: DateTime.UtcNow);
        var primero = await servicio.EmitirAsync(comprobante.Id);
        Mostrar("Primer envío", comprobante, primero);
        Assert.True(primero.IsSuccess, primero.Error);

        comprobante.EstadoSunat = EstadoSunat.Firmado;
        await _context.SaveChangesAsync();
        var reenvio = await servicio.EnviarComprobanteAsync(comprobante.Id);
        Mostrar("Reenvío", comprobante, reenvio);

        // Beta no responde igual cada vez: la vuelve a aceptar o contesta HTTP 401 sin SOAP
        // (producción responde 1033). Pase lo que pase, nunca puede quedar rechazada.
        Assert.NotEqual(EstadoSunat.Rechazado, comprobante.EstadoSunat);
        if (!reenvio.IsSuccess)
        {
            Assert.Equal(EstadoSunat.Firmado, comprobante.EstadoSunat);
        }
    }

    [FactSunatBeta]
    public async Task Beta_XmlAlteradoDespuesDeFirmar_NoSeAcepta()
    {
        var servicio = await ServicioBetaAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc(), NumeroUnico(), fechaUtc: DateTime.UtcNow);
        await servicio.GenerarYFirmarAsync(comprobante.Id);

        // Se altera el monto y se actualiza el hash para que pase nuestro control y llegue a SUNAT.
        var ruta = Path.Combine(_carpeta, comprobante.XmlRutaRelativa!);
        var alterado = System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(ruta).Replace(">218.00<", ">21.80<"));
        File.WriteAllBytes(ruta, alterado);
        comprobante.XmlHashSha256 = AlmacenamientoComprobantesLocal.Sha256(alterado);
        await _context.SaveChangesAsync();

        var resultado = await servicio.EnviarComprobanteAsync(comprobante.Id);
        Mostrar("XML alterado", comprobante, resultado);

        Assert.DoesNotContain(comprobante.EstadoSunat, new[] { EstadoSunat.Aceptado, EstadoSunat.AceptadoConObservaciones });
    }

    private static List<DetalleVenta> LineasExoneradaInafectaYGratuita() =>
    [
        new DetalleVenta
        {
            Id = Guid.NewGuid(), TipoItem = TipoItemServicio.Servicio, Cantidad = 1, PrecioUnitario = 30m,
            TipoAfectacionIgv = TipoAfectacionIgv.Exonerado, Total = 30m, FechaCreacion = FechaEmisionUtc.AddSeconds(2), Activo = true
        },
        new DetalleVenta
        {
            Id = Guid.NewGuid(), TipoItem = TipoItemServicio.Terceros, Cantidad = 1, PrecioUnitario = 20m,
            TipoAfectacionIgv = TipoAfectacionIgv.Inafecto, Total = 20m, FechaCreacion = FechaEmisionUtc.AddSeconds(3), Activo = true
        },
        new DetalleVenta
        {
            Id = Guid.NewGuid(), TipoItem = TipoItemServicio.Servicio, Cantidad = 1, PrecioUnitario = 10m,
            TipoAfectacionIgv = TipoAfectacionIgv.GravadoBonificaciones, PorcentajeIgvAplicado = 18m,
            FechaCreacion = FechaEmisionUtc.AddSeconds(4), Activo = true
        }
    ];

    [Fact]
    public async Task Firmar_Factura_GuardaElXmlFirmadoConSuHashYCongelaAlReceptor()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());

        var resultado = await Servicio().GenerarYFirmarAsync(comprobante.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("20123456789-01-F001-1", resultado.Data!.NombreArchivo);
        Assert.Equal(EstadoSunat.Firmado, comprobante.EstadoSunat);
        Assert.Equal("20123456789/2026/11/20123456789-01-F001-1.xml", comprobante.XmlRutaRelativa);

        var xml = File.ReadAllBytes(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!));
        Assert.Equal(AlmacenamientoComprobantesLocal.Sha256(xml), comprobante.XmlHashSha256);
        Assert.True(FirmadorXml.VerificarFirma(xml));
        Assert.Equal(FirmadorXml.LeerDigestValue(xml), comprobante.HashFirma);

        Assert.Equal("6", comprobante.ReceptorTipoDocumento);
        Assert.Equal("20100066603", comprobante.ReceptorNumeroDocumento);
        Assert.Equal("CLIENTE DE PRUEBA S.A.C.", comprobante.ReceptorRazonSocial);
        Assert.False(comprobante.Venta.Declarada);
    }

    [Fact]
    public async Task Enviar_FacturaAceptada_GuardaElCdrYDeclaraLaVenta()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio();
        await servicio.GenerarYFirmarAsync(comprobante.Id);

        var resultado = await servicio.EnviarComprobanteAsync(comprobante.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(EstadoSunat.Aceptado, comprobante.EstadoSunat);
        Assert.Equal("0", comprobante.SunatCodigoRespuesta);
        Assert.Equal("20123456789/2026/11/R-20123456789-01-F001-1.zip", comprobante.CdrRutaRelativa);
        var cdr = File.ReadAllBytes(Path.Combine(_carpeta, comprobante.CdrRutaRelativa!));
        Assert.Equal(AlmacenamientoComprobantesLocal.Sha256(cdr), comprobante.CdrHashSha256);
        Assert.True(comprobante.Venta.Declarada);

        // Lo aceptado ya no se vuelve a enviar ni a firmar.
        Assert.False((await servicio.EnviarComprobanteAsync(comprobante.Id)).IsSuccess);
        Assert.False((await servicio.GenerarYFirmarAsync(comprobante.Id)).IsSuccess);
    }

    [Theory]
    [InlineData(EstadoSunat.Firmado)]
    [InlineData(EstadoSunat.EnColaEnvio)]
    public async Task Enviar_ReintentoQueRecibe1033_ConservaElEstadoYPideConciliacion(EstadoSunat estadoPrevio)
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio(auditoria: new AuditoriaService(_context));
        var firma = await servicio.GenerarYFirmarAsync(comprobante.Id);
        Assert.True(firma.IsSuccess, firma.Error);

        // Registra la numeración en SUNAT sin pasar por el servicio de emisión del CRM.
        var nombre = firma.Data!.NombreArchivo;
        var xml = await File.ReadAllBytesAsync(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!));
        var previo = await _sunat.EnviarComprobanteAsync($"{nombre}.zip", PaqueteSunat.Comprimir(nombre, xml));
        Assert.Equal("0", previo.Codigo);
        comprobante.EstadoSunat = estadoPrevio;
        await _context.SaveChangesAsync();

        var reintento = await servicio.EmitirAsync(comprobante.Id);

        _context.ChangeTracker.Clear();
        var guardado = await _context.Comprobantes.Include(c => c.Venta).SingleAsync();
        Assert.Equal(ServiceResultStatus.ValidationError, reintento.Status);
        Assert.Equal(estadoPrevio, guardado.EstadoSunat);
        Assert.NotNull(guardado.Venta);
        Assert.False(guardado.Venta.Declarada);
        Assert.Null(guardado.CdrRutaRelativa);
        Assert.Null(guardado.CdrHashSha256);
        Assert.Empty(Directory.EnumerateFiles(_carpeta, "*.zip", SearchOption.AllDirectories));
        Assert.Equal("1033", guardado.SunatCodigoRespuesta);
        Assert.Equal(guardado.SunatDescripcionRespuesta, reintento.Error);
        Assert.Contains("1033", reintento.Error);
        Assert.Contains($"{guardado.Serie}-{guardado.Numero}", reintento.Error);
        Assert.Contains("colisión de serie y número", reintento.Error);
        Assert.Contains("registrado previamente con otros datos", reintento.Error);
        var envio = await _context.EventosAuditoria.SingleAsync(e => e.Detalle!.Contains("EnviarComprobanteSunat"));
        Assert.Equal(guardado.Id.ToString(), envio.EntidadId);
        Assert.Contains("\"Codigo\":\"1033\"", envio.Detalle);

        var servicioSinRespuesta = Servicio(new ProveedorQueFalla(new TaskCanceledException("timeout")));
        var sinRespuesta = await servicioSinRespuesta.EnviarComprobanteAsync(guardado.Id);
        Assert.Equal(ServiceResultStatus.ValidationError, sinRespuesta.Status);
        Assert.Contains("No hubo respuesta", sinRespuesta.Error);
        Assert.Equal(reintento.Error, guardado.SunatDescripcionRespuesta);
    }

    [Fact]
    public async Task Enviar_XmlAlteradoEnDisco_NoSeEnvia()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio();
        await servicio.GenerarYFirmarAsync(comprobante.Id);
        File.AppendAllText(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!), " ");

        var resultado = await servicio.EnviarComprobanteAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Equal(EstadoSunat.Firmado, comprobante.EstadoSunat);
    }

    [Fact]
    public async Task Enviar_Boleta_VaPorResumenDiario()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Boleta, "B001", ClienteDni());
        var servicio = Servicio();
        Assert.True((await servicio.GenerarYFirmarAsync(comprobante.Id)).IsSuccess);

        var resultado = await servicio.EnviarComprobanteAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Contains("Resumen Diario", resultado.Error);
    }

    [Fact]
    public async Task Firmar_Rechazado_SeCorrigeYSeVuelveAFirmarConElMismoNumero()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio();
        await servicio.GenerarYFirmarAsync(comprobante.Id);
        comprobante.EstadoSunat = EstadoSunat.Rechazado;
        comprobante.SunatCodigoRespuesta = "2335";
        await _context.SaveChangesAsync();

        var resultado = await servicio.GenerarYFirmarAsync(comprobante.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal("20123456789-01-F001-1", resultado.Data!.NombreArchivo);
        Assert.Equal(EstadoSunat.Firmado, comprobante.EstadoSunat);
        Assert.Null(comprobante.SunatCodigoRespuesta);
    }

    [Fact]
    public async Task Firmar_FacturaAClienteConDni_SeRechaza()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteDni());

        var resultado = await Servicio().GenerarYFirmarAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Contains("RUC", resultado.Error);
        Assert.Equal(EstadoSunat.NoEnviado, comprobante.EstadoSunat);
    }

    [Fact]
    public async Task Firmar_BoletaSinDocumento_ClientesVariosHasta700()
    {
        await AgregarEmisorAsync();
        var menor = await AgregarComprobanteAsync(TipoComprobante.Boleta, "B001", ClienteSinDocumento());
        // 20 × S/ 59 + S/ 100 = S/ 1 280.
        var mayor = await AgregarComprobanteAsync(TipoComprobante.Boleta, "B001", ClienteSinDocumento(), numero: "000002", cantidadRepuesto: 20);

        var resultadoMenor = await Servicio().GenerarYFirmarAsync(menor.Id);
        var resultadoMayor = await Servicio().GenerarYFirmarAsync(mayor.Id);

        Assert.True(resultadoMenor.IsSuccess, resultadoMenor.Error);
        Assert.Equal(CatalogosSunat.DocVarios, menor.ReceptorTipoDocumento);
        Assert.False(resultadoMayor.IsSuccess);
        Assert.Contains("700", resultadoMayor.Error);
    }

    [Fact]
    public async Task Firmar_SinEmisor_SeRechaza()
    {
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());

        var resultado = await Servicio().GenerarYFirmarAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Contains("emisor", resultado.Error);
    }

    [Fact]
    public async Task Firmar_TotalQueNoCuadraConLasLineas_SeRechaza()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        comprobante.Total += 5m;
        await _context.SaveChangesAsync();

        var resultado = await Servicio().GenerarYFirmarAsync(comprobante.Id);

        Assert.False(resultado.IsSuccess);
        Assert.Contains("no cuadra", resultado.Error);
    }

    [Fact]
    public async Task Firmar_LineasDeLaOs_UsanLaDescripcionDeLaOrdenYUnidadZZ()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());

        await Servicio().GenerarYFirmarAsync(comprobante.Id);

        var xml = System.Xml.Linq.XDocument.Load(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!));
        var lineas = xml.Root!.Elements(GeneradorUbl.Cac + "InvoiceLine").ToList();
        Assert.Equal(2, lineas.Count);
        Assert.Equal("NIU", lineas[0].Element(GeneradorUbl.Cbc + "InvoicedQuantity")!.Attribute("unitCode")!.Value);
        Assert.Equal("ZZ", lineas[1].Element(GeneradorUbl.Cbc + "InvoicedQuantity")!.Attribute("unitCode")!.Value);
        Assert.Equal("CAMBIO DE ACEITE Y FILTRO", lineas[1].Descendants(GeneradorUbl.Cbc + "Description").Single().Value);
        Assert.Equal("84.75", lineas[1].Element(GeneradorUbl.Cbc + "LineExtensionAmount")!.Value);
    }

    [Fact]
    public async Task Mapear_DetraccionYCredito_UsaDatosCongeladosYOrdenaCuotas()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F003", ClienteRuc());
        comprobante.TieneDetraccion = true;
        comprobante.CodigoTipoOperacion = "0101";
        comprobante.DetraccionCodigoBienServicio = "022";
        comprobante.DetraccionPorcentaje = 10m;
        comprobante.DetraccionMonto = 21.80m;
        comprobante.DetraccionCuentaBanco = "CUENTA-BN-DE-PRUEBA";
        comprobante.DetraccionMedioPagoCodigo = "003";
        comprobante.CondicionPago = CondicionPagoComprobante.Credito;
        comprobante.MontoNetoPendiente = 196.20m;
        comprobante.Cuotas =
        [
            new() { Numero = 2, Monto = 100m, FechaVencimiento = new DateOnly(2027, 1, 30) },
            new() { Numero = 1, Monto = 96.20m, FechaVencimiento = new DateOnly(2026, 12, 30) }
        ];
        _context.AddRange(comprobante.Cuotas);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var guardado = await _context.Comprobantes.Include(c => c.Cuotas)
            .Include(c => c.Venta).ThenInclude(v => v!.Cliente)
            .Include(c => c.Venta).ThenInclude(v => v!.Detalles).ThenInclude(d => d.Producto)
            .SingleAsync(c => c.Id == comprobante.Id);
        var emisor = await _context.EmisoresElectronicos.SingleAsync();

        var resultado = MapeadorDocumentoElectronico.Mapear(guardado, emisor);

        Assert.True(resultado.EsValido, string.Join(" ", resultado.Errores));
        var documento = resultado.Documento!;
        Assert.Equal("1001", documento.CodigoTipoOperacion);
        Assert.Equal(new DetraccionDocumento("022", 10m, 21.80m, "CUENTA-BN-DE-PRUEBA", "003"), documento.Detraccion);
        Assert.Equal(CondicionPagoComprobante.Credito, documento.CondicionPago);
        Assert.Equal(196.20m, documento.MontoNetoPendiente);
        Assert.Equal(new[] { new CuotaDocumento(1, 96.20m, new DateOnly(2026, 12, 30)),
            new CuotaDocumento(2, 100m, new DateOnly(2027, 1, 30)) }, documento.Cuotas);

        emisor.CuentaDetracciones = "OTRA-CUENTA-DE-PRUEBA";
        emisor.MedioPagoDetraccionCodigo = "001";
        var repetido = MapeadorDocumentoElectronico.Mapear(guardado, emisor);
        Assert.True(repetido.EsValido);
        Assert.Equal(GeneradorUbl.GenerarInvoice(documento).OuterXml,
            GeneradorUbl.GenerarInvoice(repetido.Documento!).OuterXml);
    }

    [Fact]
    public async Task Mapear_Detraccion_UsaCatalogosPorDefectoParaCamposNulos()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F003", ClienteRuc());
        comprobante.TieneDetraccion = true;
        comprobante.DetraccionCuentaBanco = "CUENTA-BN-DE-PRUEBA";

        var resultado = MapeadorDocumentoElectronico.Mapear(comprobante, await _context.EmisoresElectronicos.SingleAsync());

        Assert.True(resultado.EsValido, string.Join(" ", resultado.Errores));
        Assert.Equal(new DetraccionDocumento("020", 12m, 0m, "CUENTA-BN-DE-PRUEBA", "001"), resultado.Documento!.Detraccion);
    }

    [Theory]
    [InlineData(TipoComprobante.Factura)]
    [InlineData(TipoComprobante.Boleta)]
    public async Task Mapear_ContadoSinDetraccion_AdmiteBorradorSinCuotas(TipoComprobante tipo)
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(tipo, tipo == TipoComprobante.Factura ? "F003" : "B003",
            tipo == TipoComprobante.Factura ? ClienteRuc() : ClienteDni());

        var resultado = MapeadorDocumentoElectronico.Mapear(comprobante, await _context.EmisoresElectronicos.SingleAsync());

        Assert.True(resultado.EsValido, string.Join(" ", resultado.Errores));
        Assert.Empty(resultado.Errores);
        Assert.Equal("0101", resultado.Documento!.CodigoTipoOperacion);
        Assert.Equal(CondicionPagoComprobante.Contado, resultado.Documento.CondicionPago);
        Assert.Null(resultado.Documento.Detraccion);
        Assert.Null(resultado.Documento.MontoNetoPendiente);
        Assert.Empty(resultado.Documento.Cuotas);
    }

    [Theory]
    [InlineData(TipoComprobante.Boleta, "CUENTA-BN-DE-PRUEBA", "solo se permite en facturas")]
    [InlineData(TipoComprobante.Factura, null, "Falta la cuenta de detracción del Banco de la Nación")]
    [InlineData(TipoComprobante.Factura, "   ", "Falta la cuenta de detracción del Banco de la Nación")]
    public async Task Mapear_Detraccion_RequiereFacturaYCuenta(TipoComprobante tipo, string? cuenta, string error)
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(tipo, tipo == TipoComprobante.Factura ? "F003" : "B003",
            tipo == TipoComprobante.Factura ? ClienteRuc() : ClienteDni());
        comprobante.TieneDetraccion = true;
        comprobante.DetraccionCuentaBanco = cuenta;

        var resultado = MapeadorDocumentoElectronico.Mapear(comprobante, await _context.EmisoresElectronicos.SingleAsync());

        Assert.False(resultado.EsValido);
        Assert.Contains(resultado.Errores, e => e.Contains(error));
    }

    [Theory]
    [InlineData(0, 1, false, "mayor que cero")]
    [InlineData(-100, 1, false, "mayor que cero")]
    [InlineData(21800, 0, false, "posterior a la fecha de emisión")]
    [InlineData(21800, -1, false, "posterior a la fecha de emisión")]
    [InlineData(21798, 1, false, "suma de las cuotas")]
    [InlineData(21802, 1, false, "suma de las cuotas")]
    [InlineData(21800, 1, true, "al menos una cuota")]
    public async Task Mapear_Credito_RechazaCuotasInvalidas(int centimos, int dias, bool sinCuotas, string error)
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F003", ClienteRuc());
        comprobante.CondicionPago = CondicionPagoComprobante.Credito;
        if (!sinCuotas)
        {
            comprobante.Cuotas.Add(new CuotaComprobante
            {
                Numero = 1, Monto = centimos / 100m,
                FechaVencimiento = DateOnly.FromDateTime(HoraPeru.DesdeUtc(comprobante.FechaCreacion)).AddDays(dias)
            });
        }

        var resultado = MapeadorDocumentoElectronico.Mapear(comprobante, await _context.EmisoresElectronicos.SingleAsync());

        Assert.False(resultado.EsValido);
        Assert.Contains(resultado.Errores, e => e.Contains(error));
    }

    [Theory]
    [InlineData(false, -1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, -1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task Mapear_CreditoSinMontoPendiente_CalculaNetoYToleraUnCentimo(bool detraccion, int diferenciaCentimos)
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F003", ClienteRuc());
        comprobante.TieneDetraccion = detraccion;
        comprobante.DetraccionCuentaBanco = detraccion ? "CUENTA-BN-DE-PRUEBA" : null;
        comprobante.DetraccionMonto = detraccion ? 26.16m : null;
        comprobante.CondicionPago = CondicionPagoComprobante.Credito;
        var neto = comprobante.Total - (comprobante.DetraccionMonto ?? 0m);
        comprobante.Cuotas.Add(new CuotaComprobante
        {
            Numero = 1, Monto = neto + diferenciaCentimos / 100m, FechaVencimiento = new DateOnly(2026, 12, 30)
        });

        var resultado = MapeadorDocumentoElectronico.Mapear(comprobante, await _context.EmisoresElectronicos.SingleAsync());

        Assert.True(resultado.EsValido, string.Join(" ", resultado.Errores));
        var xml = System.Xml.Linq.XDocument.Parse(GeneradorUbl.GenerarInvoice(resultado.Documento!).OuterXml);
        Assert.Equal(GeneradorUbl.Dos(neto), xml.Root!.Elements(GeneradorUbl.Cac + "PaymentTerms").First()
            .Element(GeneradorUbl.Cbc + "Amount")!.Value);
    }

    [Fact]
    public async Task Firmar_DetraccionYCredito_RechazadoConservaXmlAunqueCambieEmisor()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F003", ClienteRuc());
        comprobante.TieneDetraccion = true;
        comprobante.DetraccionMonto = 26.16m;
        comprobante.DetraccionCuentaBanco = "CUENTA-BN-DE-PRUEBA";
        comprobante.CondicionPago = CondicionPagoComprobante.Credito;
        comprobante.MontoNetoPendiente = 191.84m;
        comprobante.Cuotas.Add(new CuotaComprobante
        {
            Numero = 1, Monto = 191.84m, FechaVencimiento = new DateOnly(2026, 12, 1), Activo = true
        });
        _context.AddRange(comprobante.Cuotas);
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();
        var servicio = Servicio();
        var primeraFirma = await servicio.GenerarYFirmarAsync(comprobante.Id);
        Assert.True(primeraFirma.IsSuccess, primeraFirma.Error);
        var guardado = await _context.Comprobantes.SingleAsync(c => c.Id == comprobante.Id);
        var xmlOriginal = await File.ReadAllBytesAsync(Path.Combine(_carpeta, guardado.XmlRutaRelativa!));
        guardado.EstadoSunat = EstadoSunat.Rechazado;
        var emisor = await _context.EmisoresElectronicos.SingleAsync();
        emisor.CuentaDetracciones = "OTRA-CUENTA-DE-PRUEBA";
        emisor.MedioPagoDetraccionCodigo = "003";
        await _context.SaveChangesAsync();
        _context.ChangeTracker.Clear();

        var repetido = await servicio.GenerarYFirmarAsync(comprobante.Id);

        Assert.True(repetido.IsSuccess, repetido.Error);
        Assert.Equal(xmlOriginal, await File.ReadAllBytesAsync(Path.Combine(_carpeta, guardado.XmlRutaRelativa!)));
    }

    // --- Datos ---

    private async Task AgregarEmisorAsync(
        string ruc = "20123456789",
        string razonSocial = "TEAM BENAVIDES S.R.L.",
        string? nombreComercial = "Team Benavides",
        string direccion = "AV. EJEMPLO 123, AREQUIPA",
        string ubigeo = "040101")
    {
        _context.EmisoresElectronicos.Add(new EmisorElectronico
        {
            Ruc = ruc,
            RazonSocial = razonSocial,
            NombreComercial = nombreComercial,
            DireccionFiscal = direccion,
            Ubigeo = ubigeo,
            Ambiente = AmbienteSunat.Beta,
            CodigoEstablecimiento = "0000",
            CertificadoRutaRelativa = "prueba.pfx",
            Activo = true
        });
        await _context.SaveChangesAsync();
    }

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
        NombreCompleto = "JUAN PEREZ",
        Activo = true
    };

    private static Cliente ClienteSinDocumento() => new()
    {
        Id = Guid.NewGuid(),
        NombreCompleto = "Cliente de mostrador",
        Activo = true
    };

    /// <summary>
    /// Venta con un repuesto (2 × S/ 50 + IGV) y la mano de obra de una OS cobrada con IGV
    /// incluido (S/ 100): total S/ 218, como la calcula la venta.
    /// </summary>
    private async Task<Comprobante> AgregarComprobanteAsync(
        TipoComprobante tipo, string serie, Cliente cliente, string numero = "000001", int cantidadRepuesto = 2,
        DateTime? fechaUtc = null, IReadOnlyList<DetalleVenta>? extras = null)
    {
        var fecha = fechaUtc ?? FechaEmisionUtc;
        var categoria = new CategoriaProducto { Id = Guid.NewGuid(), Nombre = "Lubricantes", Activo = true };
        var producto = new Producto
        {
            Id = Guid.NewGuid(), Categoria = categoria, CategoriaId = categoria.Id,
            Codigo = "90793-AJ412", Nombre = "ACEITE YAMALUBE 1L", Activo = true
        };
        var origen = new DetalleServicio
        {
            Id = Guid.NewGuid(), OrdenServicioId = Guid.NewGuid(), TipoItem = TipoItemServicio.ManoDeObra,
            Descripcion = "CAMBIO DE ACEITE Y FILTRO", Cantidad = 1, PrecioUnitario = 84.75m, Activo = true
        };

        var baseRepuesto = cantidadRepuesto * 50m;
        var igvRepuesto = decimal.Round(baseRepuesto * 0.18m, 2);
        var venta = new Venta
        {
            Id = Guid.NewGuid(),
            Cliente = cliente,
            ClienteId = cliente.Id,
            Estado = EstadoVenta.Confirmada,
            Fecha = FechaEmisionUtc,
            Activo = true,
            Detalles =
            [
                new DetalleVenta
                {
                    Id = Guid.NewGuid(), Producto = producto, ProductoId = producto.Id, TipoItem = TipoItemServicio.Repuesto,
                    Cantidad = cantidadRepuesto, PrecioUnitario = 50m, TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                    SubtotalGravado = baseRepuesto, PorcentajeIgvAplicado = 18m, MontoIgv = igvRepuesto, Total = baseRepuesto + igvRepuesto,
                    FechaCreacion = FechaEmisionUtc, Activo = true
                },
                new DetalleVenta
                {
                    Id = Guid.NewGuid(), TipoItem = TipoItemServicio.ManoDeObra, DetalleServicioOrigenId = origen.Id,
                    Cantidad = 1, PrecioUnitario = 84.75m, PrecioUnitarioConIgv = 100m, TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                    SubtotalGravado = 84.75m, PorcentajeIgvAplicado = 18m, MontoIgv = 15.25m, Total = 100m,
                    FechaCreacion = FechaEmisionUtc.AddSeconds(1), Activo = true
                }
            ]
        };
        foreach (var extra in extras ?? [])
        {
            venta.Detalles.Add(extra);
        }
        venta.Total = venta.Detalles.Sum(d => d.Total);

        var comprobante = new Comprobante
        {
            Id = Guid.NewGuid(),
            Venta = venta,
            VentaId = venta.Id,
            Tipo = tipo.ToString(),
            Serie = serie,
            Numero = numero,
            Estado = "Emitido",
            Total = venta.Total,
            PorcentajeIgv = 18m,
            FechaCreacion = fecha,
            Activo = true
        };

        _context.DetallesServicio.Add(origen);
        _context.Comprobantes.Add(comprobante);
        await _context.SaveChangesAsync();
        return comprobante;
    }
}

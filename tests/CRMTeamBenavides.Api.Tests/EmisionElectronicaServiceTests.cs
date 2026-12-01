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

namespace CRMTeamBenavides.Api.Tests;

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

    [Fact]
    public void Registro_ResuelveElServicioEnModoMock_YRechazaUnModoSinProveedor()
    {
        using var mock = ProveedorDeServicios(FacturacionSettings.ModoMock);
        using (var alcance = mock.CreateScope())
        {
            Assert.NotNull(alcance.ServiceProvider.GetRequiredService<IEmisionElectronicaService>());
            Assert.IsType<SunatProviderMock>(alcance.ServiceProvider.GetRequiredService<ISunatProvider>());
        }

        using var beta = ProveedorDeServicios(FacturacionSettings.ModoBeta);
        using var alcanceBeta = beta.CreateScope();
        Assert.Throws<InvalidOperationException>(() => alcanceBeta.ServiceProvider.GetRequiredService<ISunatProvider>());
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

    private sealed class EntornoDePrueba(string raiz) : IWebHostEnvironment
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

    private EmisionElectronicaService Servicio() => new(
        _context,
        new AlmacenamientoComprobantesLocal(_carpeta),
        new CertificadoFijo(Pfx),
        _sunat,
        new SinAuditoria(),
        Options.Create(new FacturacionSettings()),
        NullLogger<EmisionElectronicaService>.Instance);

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

        var resultado = await servicio.EnviarFacturaAsync(comprobante.Id);

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(EstadoSunat.Aceptado, comprobante.EstadoSunat);
        Assert.Equal("0", comprobante.SunatCodigoRespuesta);
        Assert.Equal("20123456789/2026/11/R-20123456789-01-F001-1.zip", comprobante.CdrRutaRelativa);
        var cdr = File.ReadAllBytes(Path.Combine(_carpeta, comprobante.CdrRutaRelativa!));
        Assert.Equal(AlmacenamientoComprobantesLocal.Sha256(cdr), comprobante.CdrHashSha256);
        Assert.True(comprobante.Venta.Declarada);

        // Lo aceptado ya no se vuelve a enviar ni a firmar.
        Assert.False((await servicio.EnviarFacturaAsync(comprobante.Id)).IsSuccess);
        Assert.False((await servicio.GenerarYFirmarAsync(comprobante.Id)).IsSuccess);
    }

    [Fact]
    public async Task Enviar_ReintentoQueRecibe1033_QuedaAceptado()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio();
        await servicio.GenerarYFirmarAsync(comprobante.Id);
        await servicio.EnviarFacturaAsync(comprobante.Id);

        // SUNAT lo aceptó pero la base no alcanzó a guardarlo: el reintento recibe 1033.
        comprobante.EstadoSunat = EstadoSunat.Firmado;
        comprobante.Venta.Declarada = false;
        await _context.SaveChangesAsync();

        var reintento = await servicio.EnviarFacturaAsync(comprobante.Id);

        Assert.True(reintento.IsSuccess, reintento.Error);
        Assert.Equal(EstadoSunat.Aceptado, comprobante.EstadoSunat);
        Assert.Equal(InterpretacionRespuestaSunat.CodigoYaRegistrado, comprobante.SunatCodigoRespuesta);
        Assert.True(comprobante.Venta.Declarada);
    }

    [Fact]
    public async Task Enviar_XmlAlteradoEnDisco_NoSeEnvia()
    {
        await AgregarEmisorAsync();
        var comprobante = await AgregarComprobanteAsync(TipoComprobante.Factura, "F001", ClienteRuc());
        var servicio = Servicio();
        await servicio.GenerarYFirmarAsync(comprobante.Id);
        File.AppendAllText(Path.Combine(_carpeta, comprobante.XmlRutaRelativa!), " ");

        var resultado = await servicio.EnviarFacturaAsync(comprobante.Id);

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

        var resultado = await servicio.EnviarFacturaAsync(comprobante.Id);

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

    // --- Datos ---

    private async Task AgregarEmisorAsync()
    {
        _context.EmisoresElectronicos.Add(new EmisorElectronico
        {
            Ruc = "20123456789",
            RazonSocial = "TEAM BENAVIDES S.R.L.",
            NombreComercial = "Team Benavides",
            DireccionFiscal = "AV. EJEMPLO 123, AREQUIPA",
            Ubigeo = "040101",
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
        TipoComprobante tipo, string serie, Cliente cliente, string numero = "000001", int cantidadRepuesto = 2)
    {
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
            FechaCreacion = FechaEmisionUtc,
            Activo = true
        };

        _context.DetallesServicio.Add(origen);
        _context.Comprobantes.Add(comprobante);
        await _context.SaveChangesAsync();
        return comprobante;
    }
}

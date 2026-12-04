using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Facturacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>Consultas de facturación por HTTP con EF InMemory y archivos en memoria.</summary>
public class FacturacionEndpointsTests
{
    [Theory]
    [InlineData(null, "001")]
    [InlineData("003", "003")]
    public async Task DetraccionConfig_UsaEmisorActivoYCatalogos(string? medioPago, string esperado)
    {
        await using var app = await CrearServidorAsync(context =>
        {
            context.EmisoresElectronicos.Add(new EmisorElectronico { Activo = false, CuentaDetracciones = "CUENTA-INACTIVA" });
            context.EmisoresElectronicos.Add(new EmisorElectronico
            {
                CuentaDetracciones = "CUENTA-BN-DE-PRUEBA",
                MedioPagoDetraccionCodigo = medioPago
            });
        });
        using var cliente = ClienteConPermiso(app, PermisosDefinidos.VentasCrear);

        using var respuesta = await cliente.GetAsync("/api/facturacion/detraccion-config");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var datos = await respuesta.Content.ReadFromJsonAsync<DetraccionConfigResponse>();
        Assert.NotNull(datos);
        Assert.Equal("CUENTA-BN-DE-PRUEBA", datos.CuentaBanco);
        Assert.Equal(esperado, datos.MedioPagoCodigo);
        Assert.Equal("020", datos.CodigoBienServicio);
        Assert.Equal(12m, datos.Porcentaje);
        Assert.Equal(new[] { ("019", 10m), ("020", 12m), ("022", 12m), ("037", 12m) },
            datos.CodigosHabilitados.Select(c => (c.Codigo, c.Porcentaje)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DetraccionConfig_SinEmisorActivo_DevuelveCuentaNula(bool hayEmisorInactivo)
    {
        await using var app = await CrearServidorAsync(context =>
        {
            if (hayEmisorInactivo)
            {
                context.EmisoresElectronicos.Add(new EmisorElectronico
                {
                    Activo = false, CuentaDetracciones = "CUENTA-INACTIVA", MedioPagoDetraccionCodigo = "003"
                });
            }
        });
        using var cliente = ClienteConPermiso(app, PermisosDefinidos.VentasCrear);

        using var respuesta = await cliente.GetAsync("/api/facturacion/detraccion-config");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var datos = await respuesta.Content.ReadFromJsonAsync<DetraccionConfigResponse>();
        Assert.NotNull(datos);
        Assert.Null(datos.CuentaBanco);
        Assert.Equal("001", datos.MedioPagoCodigo);
    }

    [Theory]
    [InlineData("xml", "application/xml", "firmados/20123456789-01-F001-1.xml")]
    [InlineData("cdr", "application/zip", "cdr/R-20123456789-01-F001-1.zip")]
    public async Task Descargar_DevuelveContenidoTipoYNombre(string archivo, string tipo, string ruta)
    {
        byte[] contenido = [1, 2, 3, 4];
        var almacenamiento = new AlmacenamientoDePrueba { Ruta = ruta, Contenido = contenido };
        var comprobante = new Comprobante
        {
            XmlRutaRelativa = archivo == "xml" ? ruta : "otro.xml",
            CdrRutaRelativa = archivo == "cdr" ? ruta : "otro.zip"
        };
        await using var app = await CrearServidorAsync(context => context.Comprobantes.Add(comprobante), almacenamiento);
        using var cliente = ClienteConPermiso(app, PermisosDefinidos.ConfiguracionEditar);

        using var respuesta = await cliente.GetAsync($"/api/comprobantes/{comprobante.Id}/{archivo}");

        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        Assert.Equal(tipo, respuesta.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Path.GetFileName(ruta), respuesta.Content.Headers.ContentDisposition?.FileNameStar);
        Assert.Equal(contenido, await respuesta.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, almacenamiento.Lecturas);
    }

    [Theory]
    [InlineData("xml", "inexistente")]
    [InlineData("xml", "inactivo")]
    [InlineData("xml", null)]
    [InlineData("xml", "")]
    [InlineData("xml", "archivo-ausente.xml")]
    [InlineData("cdr", "inexistente")]
    [InlineData("cdr", "inactivo")]
    [InlineData("cdr", null)]
    [InlineData("cdr", "")]
    [InlineData("cdr", "archivo-ausente.zip")]
    public async Task Descargar_SinArchivoDisponible_Devuelve404(string archivo, string? caso)
    {
        var almacenamiento = new AlmacenamientoDePrueba
        {
            Ruta = caso,
            Contenido = caso?.StartsWith("archivo-ausente") == true ? null : [1, 2, 3]
        };
        var comprobante = new Comprobante
        {
            Activo = caso != "inactivo",
            XmlRutaRelativa = caso,
            CdrRutaRelativa = caso
        };
        await using var app = await CrearServidorAsync(context =>
        {
            if (caso != "inexistente") context.Comprobantes.Add(comprobante);
        }, almacenamiento);
        using var cliente = ClienteConPermiso(app, PermisosDefinidos.ConfiguracionEditar);

        using var respuesta = await cliente.GetAsync($"/api/comprobantes/{comprobante.Id}/{archivo}");

        Assert.Equal(HttpStatusCode.NotFound, respuesta.StatusCode);
        Assert.Equal(caso?.StartsWith("archivo-ausente") == true ? 1 : 0, almacenamiento.Lecturas);
    }

    [Theory]
    [InlineData("/api/facturacion/detraccion-config", PermisosDefinidos.ConfiguracionEditar)]
    [InlineData("/api/comprobantes/00000000-0000-0000-0000-000000000001/xml", PermisosDefinidos.VentasCrear)]
    [InlineData("/api/comprobantes/00000000-0000-0000-0000-000000000001/cdr", PermisosDefinidos.VentasCrear)]
    public async Task Consulta_ConOtroPermiso_Devuelve403(string ruta, string permiso)
    {
        await using var app = await CrearServidorAsync(_ => { });
        using var cliente = ClienteConPermiso(app, permiso);

        using var respuesta = await cliente.GetAsync(ruta);

        Assert.Equal(HttpStatusCode.Forbidden, respuesta.StatusCode);
    }

    private static async Task<WebApplication> CrearServidorAsync(
        Action<ApplicationDbContext> preparar, AlmacenamientoDePrueba? almacenamiento = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var nombreBase = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(nombreBase));
        builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
        builder.Services.AddFacturacionElectronica(builder.Configuration);
        // Estas pruebas solo consultan: no se arranca la cola de envío a SUNAT.
        builder.Services.RemoveAll<IHostedService>();
        builder.Services.RemoveAll<IAlmacenamientoComprobantes>();
        builder.Services.AddSingleton<IAlmacenamientoComprobantes>(almacenamiento ?? new AlmacenamientoDePrueba());
        builder.Services.AddAuthentication(AutenticacionDePrueba.Esquema)
            .AddScheme<AuthenticationSchemeOptions, AutenticacionDePrueba>(AutenticacionDePrueba.Esquema, _ => { });
        builder.Services.AddAuthorization(options =>
        {
            foreach (var permiso in new[] { PermisosDefinidos.VentasCrear, PermisosDefinidos.ConfiguracionEditar, PermisosDefinidos.VentasAnular })
            {
                options.AddPolicy(permiso, policy => policy.RequireClaim("permiso", permiso));
            }
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapFacturacionEndpoints();
        using (var scope = app.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            preparar(context);
            await context.SaveChangesAsync();
        }
        await app.StartAsync();
        return app;
    }

    private static HttpClient ClienteConPermiso(WebApplication app, string permiso)
    {
        var cliente = app.GetTestClient();
        cliente.DefaultRequestHeaders.Add("X-Test-Permiso", permiso);
        return cliente;
    }

    private sealed class AutenticacionDePrueba(
        IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        public const string Esquema = "FacturacionDePrueba";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity([new Claim("permiso", Request.Headers["X-Test-Permiso"].ToString())], Esquema);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Esquema)));
        }
    }

    private sealed class AlmacenamientoDePrueba : IAlmacenamientoComprobantes
    {
        public string? Ruta { get; init; }
        public byte[]? Contenido { get; set; }
        public int Lecturas { get; private set; }

        public Task<byte[]?> LeerAsync(string rutaRelativa, CancellationToken ct = default)
        {
            Lecturas++;
            Assert.Equal(Ruta, rutaRelativa);
            return Task.FromResult(Contenido);
        }

        public Task<ArchivoComprobante> GuardarAsync(string rutaRelativa, byte[] contenido, CancellationToken ct = default) =>
            throw new NotSupportedException("Las consultas no deben guardar archivos.");
    }
}

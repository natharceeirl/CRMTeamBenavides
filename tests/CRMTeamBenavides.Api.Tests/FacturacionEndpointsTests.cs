using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Facturacion;
using CRMTeamBenavides.Api.Features.Portal;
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
using MailKit.Security;
using MimeKit;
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
            XmlRutaRelativa = "firmados/20123456789-01-F001-1.xml",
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

    [Fact]
    public async Task Portal_EntregaArchivosSoloAlTitularYReservaElCdrDelResumenDiario()
    {
        var usuarioA = Guid.NewGuid();
        var usuarioB = Guid.NewGuid();
        var archivos = new AlmacenamientoDePrueba { Archivos = new Dictionary<string, byte[]>() };
        var factura = CrearComprobante(archivos, usuarioA, TipoComprobante.Factura);
        var boleta = CrearComprobante(archivos, usuarioA, TipoComprobante.Boleta, compartido: true, cliente: factura.Venta!.Cliente);
        var ajena = CrearComprobante(archivos, usuarioB, TipoComprobante.Factura);
        var boletaAjena = CrearComprobante(archivos, usuarioB, TipoComprobante.Boleta, compartido: true, cliente: ajena.Venta!.Cliente);
        var nota = new Comprobante
        {
            Tipo = "NotaCredito", Serie = "FC03", Numero = "1", EstadoSunat = EstadoSunat.Aceptado,
            ComprobanteAfectado = factura, ComprobanteAfectadoId = factura.Id,
            XmlRutaRelativa = "firmados/20455687765-07-FC03-1.xml",
            CdrRutaRelativa = "firmados/R-20455687765-07-FC03-1.zip"
        };
        archivos.Archivos[nota.XmlRutaRelativa] = [7];
        archivos.Archivos[nota.CdrRutaRelativa] = [8];
        await using var app = await CrearServidorAsync(context =>
            context.Comprobantes.AddRange(factura, boleta, ajena, boletaAjena, nota), archivos);
        using var cliente = ClienteConPermiso(app, PermisosDefinidos.PortalAcceso, usuarioA, RolesDefinidos.Cliente);

        var lista = await cliente.GetFromJsonAsync<PortalComprobanteResponse[]>("/api/portal/comprobantes");
        Assert.NotNull(lista);
        Assert.Equal(3, lista.Length);
        Assert.DoesNotContain(lista, c => c.Id == ajena.Id || c.Id == boletaAjena.Id);
        Assert.True(Assert.Single(lista, c => c.Id == factura.Id).TieneRepresentacionFiscal);
        Assert.True(Assert.Single(lista, c => c.Id == nota.Id).TieneCdrIndividual);
        var fichaBoleta = Assert.Single(lista, c => c.Id == boleta.Id);
        Assert.True(fichaBoleta.TieneXmlFirmado);
        Assert.False(fichaBoleta.TieneCdrIndividual);
        await AssertArchivo(factura, "xml", factura.XmlRutaRelativa!);
        await AssertArchivo(factura, "cdr", factura.CdrRutaRelativa!);
        await AssertArchivo(nota, "xml", nota.XmlRutaRelativa!);
        await AssertArchivo(nota, "cdr", nota.CdrRutaRelativa!);
        await AssertArchivo(boleta, "xml", boleta.XmlRutaRelativa!);
        var fiscal = await cliente.GetFromJsonAsync<RepresentacionFiscalResponse>(
            $"/api/portal/comprobantes/{factura.Id}/representacion");
        Assert.Equal("F003", fiscal?.Serie);

        var lecturas = archivos.Lecturas;
        foreach (var ruta in new[]
        {
            $"{boleta.Id}/cdr", $"{ajena.Id}/xml", $"{ajena.Id}/cdr", $"{ajena.Id}/representacion", $"{Guid.NewGuid()}/xml"
        })
        {
            using var denegado = await cliente.GetAsync($"/api/portal/comprobantes/{ruta}");
            Assert.Equal(HttpStatusCode.NotFound, denegado.StatusCode);
            Assert.Empty(await denegado.Content.ReadAsByteArrayAsync());
        }
        Assert.Equal(lecturas, archivos.Lecturas);

        async Task AssertArchivo(Comprobante comprobante, string formato, string ruta)
        {
            using var respuesta = await cliente.GetAsync($"/api/portal/comprobantes/{comprobante.Id}/{formato}");
            Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
            Assert.True(respuesta.Headers.CacheControl?.NoStore);
            Assert.Equal(archivos.Archivos[ruta], await respuesta.Content.ReadAsByteArrayAsync());
        }
    }

    [Theory]
    [InlineData(PermisosDefinidos.VentasVer, HttpStatusCode.OK, HttpStatusCode.NotFound)]
    [InlineData(PermisosDefinidos.CajaConsultar, HttpStatusCode.OK, HttpStatusCode.NotFound)]
    [InlineData(PermisosDefinidos.ConfiguracionEditar, HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData(PermisosDefinidos.VentasCrear, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden)]
    public async Task DescargaInterna_ValidaPermisosYReservaElCdrDeLote(
        string permiso, HttpStatusCode individual, HttpStatusCode compartido)
    {
        var archivos = new AlmacenamientoDePrueba { Archivos = new Dictionary<string, byte[]>() };
        var factura = CrearComprobante(archivos, Guid.NewGuid(), TipoComprobante.Factura);
        var boleta = CrearComprobante(archivos, Guid.NewGuid(), TipoComprobante.Boleta, compartido: true);
        await using var app = await CrearServidorAsync(c => c.Comprobantes.AddRange(factura, boleta), archivos);
        using var cliente = ClienteConPermiso(app, permiso);

        using var xml = await cliente.GetAsync($"/api/comprobantes/{factura.Id}/xml");
        using var cdr = await cliente.GetAsync($"/api/comprobantes/{factura.Id}/cdr");
        using var resumen = await cliente.GetAsync($"/api/comprobantes/{boleta.Id}/cdr");
        Assert.Equal(individual, xml.StatusCode);
        Assert.Equal(individual, cdr.StatusCode);
        Assert.Equal(compartido, resumen.StatusCode);

        // Un permiso operativo por sí solo no convierte en personal a una cuenta de cliente.
        using var cuentaCliente = ClienteConPermiso(app, permiso, factura.Venta!.Cliente.UsuarioId, RolesDefinidos.Cliente);
        using var denegado = await cuentaCliente.GetAsync($"/api/comprobantes/{factura.Id}/xml");
        Assert.Equal(HttpStatusCode.Forbidden, denegado.StatusCode);
    }

    [Theory]
    [InlineData(TipoComprobante.Factura, false, PermisosDefinidos.VentasVer, 587, "StartTls", SecureSocketOptions.StartTls)]
    [InlineData(TipoComprobante.Boleta, true, PermisosDefinidos.CajaConsultar, 465, "TlsImplicito", SecureSocketOptions.SslOnConnect)]
    public async Task CorreoManual_EnviaXmlAdjuntaSoloCdrIndividualYExigeElModoTls(
        TipoComprobante tipo, bool compartido, string permiso, int puerto, string modo, SecureSocketOptions seguridad)
    {
        var archivos = new AlmacenamientoDePrueba { Archivos = new Dictionary<string, byte[]>() };
        var comprobante = CrearComprobante(archivos, Guid.NewGuid(), tipo, compartido);
        var smtp = new TransporteSmtpDePrueba();
        await using var app = await CrearServidorAsync(c => c.Comprobantes.Add(comprobante), archivos, smtp, puerto, modo);
        using var cliente = ClienteConPermiso(app, permiso);
        var ruta = $"/api/ventas/{comprobante.VentaId}/comprobante";
        var distribucion = await cliente.GetFromJsonAsync<DistribucionComprobanteResponse>(ruta + "/distribucion");
        Assert.Equal("original@example.test", distribucion?.CorreoCliente);
        Assert.True(distribucion?.TieneXmlFirmado);
        Assert.Equal(!compartido, distribucion?.TieneCdrIndividual);
        Assert.Equal(compartido, distribucion?.TieneCdrAdministrativo);
        Assert.Empty(smtp.Adjuntos);

        using var respuesta = await cliente.PostAsJsonAsync(ruta + "/enviar-correo", new EnviarCorreoComprobanteRequest("envio@example.test"));
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var envio = await respuesta.Content.ReadFromJsonAsync<EnvioComprobanteCorreoResponse>();
        Assert.Equal(new EnvioComprobanteCorreoResponse("envio@example.test", !compartido), envio);
        Assert.Equal(seguridad, smtp.Seguridad);
        Assert.Equal(puerto, smtp.Puerto);
        Assert.Equal("ventas@teambenavides.com", smtp.Remitente);
        Assert.Equal("envio@example.test", smtp.Destino);
        Assert.Contains("TALLER DE PRUEBA", smtp.Cuerpo);
        Assert.Contains("PEN 118.00", smtp.Cuerpo);
        Assert.Contains("https://portal.example.test/", smtp.Cuerpo);
        Assert.Equal(compartido ? 1 : 2, smtp.Adjuntos.Count);
        Assert.Contains(Path.GetFileName(comprobante.XmlRutaRelativa!), smtp.Adjuntos);
        Assert.Equal(!compartido, smtp.Adjuntos.Contains(Path.GetFileName(comprobante.CdrRutaRelativa!)));
        Assert.DoesNotContain(smtp.Adjuntos, a => a.Contains("-RC-", StringComparison.Ordinal));
        Assert.Equal(compartido ? 1 : 2, archivos.Lecturas);
    }

    [Theory]
    [InlineData(PermisosDefinidos.VentasCrear, "envio@example.test", HttpStatusCode.Forbidden, null)]
    [InlineData(PermisosDefinidos.VentasVer, "a@@ejemplo", HttpStatusCode.BadRequest, "dirección de correo")]
    [InlineData(PermisosDefinidos.VentasVer, "a@example.test,b@example.test", HttpStatusCode.BadRequest, "dirección de correo")]
    [InlineData(PermisosDefinidos.VentasVer, "envio@example.test", HttpStatusCode.ServiceUnavailable, "todavía no está configurado")]
    public async Task CorreoManual_RechazaPermisosCorreoInvalidoOSmtpSinConfigurar(
        string permiso, string destino, HttpStatusCode codigo, string? mensaje)
    {
        var archivos = new AlmacenamientoDePrueba { Archivos = new Dictionary<string, byte[]>() };
        var comprobante = CrearComprobante(archivos, Guid.NewGuid(), TipoComprobante.Factura);
        var smtp = new TransporteSmtpDePrueba();
        await using var app = await CrearServidorAsync(c => c.Comprobantes.Add(comprobante), archivos, smtp);
        using var cliente = ClienteConPermiso(app, permiso);

        using var respuesta = await cliente.PostAsJsonAsync($"/api/ventas/{comprobante.VentaId}/comprobante/enviar-correo",
            new EnviarCorreoComprobanteRequest(destino));
        Assert.Equal(codigo, respuesta.StatusCode);
        if (mensaje is not null)
        {
            var cuerpo = await respuesta.Content.ReadFromJsonAsync<Dictionary<string, string>>();
            Assert.Contains(mensaje, cuerpo!["error"]);
        }
        Assert.Empty(smtp.Adjuntos);
    }

    private static Comprobante CrearComprobante(AlmacenamientoDePrueba archivos, Guid usuario, TipoComprobante tipo,
        bool compartido = false, Cliente? cliente = null)
    {
        var comprador = cliente ?? new Cliente { UsuarioId = usuario, NombreCompleto = "Cliente de prueba", Email = "original@example.test" };
        var venta = new Venta { Cliente = comprador, ClienteId = comprador.Id };
        var documento = new DocumentoElectronico
        {
            Tipo = tipo, Serie = tipo == TipoComprobante.Factura ? "F003" : "B003", Correlativo = archivos.Archivos!.Count + 1,
            FechaEmision = new DateTime(2026, 12, 4), Moneda = "PEN",
            Emisor = new EmisorDocumento("20455687765", "TALLER DE PRUEBA", null, "DIRECCIÓN DE PRUEBA", "040104", "0000"),
            Receptor = new ReceptorDocumento("6", "20100066603", "Cliente de prueba", null),
            Lineas = [new LineaDocumento { Orden = 1, Descripcion = "Servicio", CodigoUnidad = "ZZ", Cantidad = 1,
                Afectacion = TipoAfectacionIgv.Gravado, ValorVenta = 100, Igv = 18, PorcentajeIgv = 18 }]
        };
        var nombre = PaqueteSunat.NombreArchivo(documento);
        var comprobante = new Comprobante
        {
            Venta = venta, VentaId = venta.Id, Tipo = tipo.ToString(), Serie = documento.Serie,
            Numero = documento.Correlativo.ToString(), Estado = "Emitido", EstadoSunat = EstadoSunat.Aceptado,
            XmlRutaRelativa = $"firmados/{nombre}.xml",
            CdrRutaRelativa = compartido ? "firmados/R-20455687765-RC-20261204-1.zip" : $"firmados/R-{nombre}.zip"
        };
        using var certificado = CertificadoDePrueba.Crear();
        var xml = FirmadorXml.Firmar(GeneradorUbl.GenerarInvoice(documento), certificado).Contenido;
        archivos.Archivos[comprobante.XmlRutaRelativa] = xml;
        archivos.Archivos[comprobante.CdrRutaRelativa] = [1, 5, 7];
        comprobante.XmlHashSha256 = AlmacenamientoComprobantesLocal.Sha256(xml);
        return comprobante;
    }

    private static async Task<WebApplication> CrearServidorAsync(
        Action<ApplicationDbContext> preparar, AlmacenamientoDePrueba? almacenamiento = null,
        TransporteSmtpDePrueba? smtp = null, int? puerto = null, string? modo = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var nombreBase = Guid.NewGuid().ToString();
        builder.Services.AddDbContext<ApplicationDbContext>(options => options.UseInMemoryDatabase(nombreBase));
        builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
        builder.Services.AddScoped<IPortalService, PortalService>();
        builder.Services.AddFacturacionElectronica(builder.Configuration);
        if (smtp is not null)
        {
            builder.Services.RemoveAll<ITransporteSmtp>();
            builder.Services.AddSingleton<ITransporteSmtp>(smtp);
        }
        if (puerto.HasValue)
        {
            builder.Configuration["Smtp:Host"] = "smtp.example.test";
            builder.Configuration["Smtp:Port"] = puerto.Value.ToString();
            builder.Configuration["Smtp:ModoSeguridad"] = modo;
            builder.Configuration["Smtp:PortalUrl"] = "https://portal.example.test/";
        }
        // Estas pruebas solo consultan: no se arranca la cola de envío a SUNAT.
        builder.Services.RemoveAll<IHostedService>();
        builder.Services.RemoveAll<IAlmacenamientoComprobantes>();
        builder.Services.AddSingleton<IAlmacenamientoComprobantes>(almacenamiento ?? new AlmacenamientoDePrueba());
        builder.Services.AddAuthentication(AutenticacionDePrueba.Esquema)
            .AddScheme<AuthenticationSchemeOptions, AutenticacionDePrueba>(AutenticacionDePrueba.Esquema, _ => { });
        builder.Services.AddAuthorization(options =>
        {
            foreach (var permiso in PermisosDefinidos.Todos)
            {
                options.AddPolicy(permiso, policy => policy.RequireClaim("permiso", permiso));
            }
            options.AddPolicy(FacturacionEndpoints.PoliticaDistribuirComprobantes, policy => policy.RequireAssertion(c =>
                new[] { PermisosDefinidos.VentasVer, PermisosDefinidos.CajaConsultar, PermisosDefinidos.ConfiguracionEditar }
                    .Any(p => c.User.HasClaim("permiso", p))));
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapFacturacionEndpoints();
        app.MapPortalEndpoints();
        using (var scope = app.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            preparar(context);
            await context.SaveChangesAsync();
        }
        await app.StartAsync();
        return app;
    }

    private static HttpClient ClienteConPermiso(
        WebApplication app, string permiso, Guid? id = null, string rol = RolesDefinidos.Vendedor)
    {
        var cliente = app.GetTestClient();
        cliente.DefaultRequestHeaders.Add("X-Test-Permiso", permiso);
        cliente.DefaultRequestHeaders.Add("X-Test-Id", (id ?? Guid.NewGuid()).ToString());
        cliente.DefaultRequestHeaders.Add("X-Test-Rol", rol);
        return cliente;
    }

    private sealed class AutenticacionDePrueba(
        IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        public const string Esquema = "FacturacionDePrueba";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity(
                [new Claim("permiso", Request.Headers["X-Test-Permiso"].ToString()),
                 new Claim(ClaimTypes.NameIdentifier, Request.Headers["X-Test-Id"].ToString()),
                 new Claim(ClaimTypes.Role, Request.Headers["X-Test-Rol"].ToString())], Esquema);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Esquema)));
        }
    }

    private sealed class AlmacenamientoDePrueba : IAlmacenamientoComprobantes
    {
        public string? Ruta { get; init; }
        public Dictionary<string, byte[]>? Archivos { get; init; }
        public byte[]? Contenido { get; set; }
        public int Lecturas { get; private set; }

        public Task<byte[]?> LeerAsync(string rutaRelativa, CancellationToken ct = default)
        {
            Lecturas++;
            if (Archivos is not null)
            {
                return Task.FromResult(Archivos.GetValueOrDefault(rutaRelativa));
            }
            Assert.Equal(Ruta, rutaRelativa);
            return Task.FromResult(Contenido);
        }

        public Task<ArchivoComprobante> GuardarAsync(string rutaRelativa, byte[] contenido, CancellationToken ct = default) =>
            throw new NotSupportedException("Las consultas no deben guardar archivos.");
    }

    private sealed class TransporteSmtpDePrueba : ITransporteSmtp
    {
        internal List<string> Adjuntos { get; private set; } = [];
        internal SecureSocketOptions Seguridad { get; private set; }
        internal int Puerto { get; private set; }
        internal string? Remitente { get; private set; }
        internal string? Destino { get; private set; }
        internal string? Cuerpo { get; private set; }

        public Task EnviarAsync(SmtpOptions opciones, SecureSocketOptions seguridad, MimeMessage mensaje, CancellationToken ct)
        {
            Seguridad = seguridad;
            Puerto = opciones.Port;
            Remitente = mensaje.From.Mailboxes.Single().Address;
            Destino = mensaje.To.Mailboxes.Single().Address;
            Cuerpo = mensaje.TextBody;
            Adjuntos = mensaje.Attachments.OfType<MimePart>().Select(a => a.FileName ?? string.Empty).ToList();
            return Task.CompletedTask;
        }
    }
}

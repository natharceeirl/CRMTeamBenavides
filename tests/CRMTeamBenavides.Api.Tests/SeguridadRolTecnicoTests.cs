using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CRMTeamBenavides.Api.Configuration;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Fotos;
using CRMTeamBenavides.Api.Features.Inventario;
using CRMTeamBenavides.Api.Features.Motos;
using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Almacenamiento;
using CRMTeamBenavides.Api.Services.Exportacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Data.Seed;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Verifica por HTTP (con políticas reales de autorización) las correcciones de seguridad
/// de la Fase 1 para el rol Técnico: pagos de OS, reasignación desde diagnóstico,
/// exposición de costos en inventario/motos y gestión de fotografías.
/// </summary>
public class SeguridadRolTecnicoTests
{
    private sealed record EscenarioSeguridad(
        Guid GerenciaId,
        Guid RecepcionId,
        Guid TecnicoAId,
        Guid TecnicoBId,
        Guid VendedorId,
        Guid ClienteUsuarioId,
        Guid OrdenAsignadaAId,
        Guid OrdenAsignadaBId,
        Guid OrdenEntregadaAId,
        Guid ProductoId,
        Guid FotoDeTecnicoAId,
        Guid FotoDeRecepcionId,
        Guid FotoDeGerenciaId,
        Guid FotoEnEntregadaId);

    // -------------------------------------------------------------------------
    // 5.1. Consulta de pagos en OS
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Pagos_TecnicoNoPuedeConsultarPagosDeSuOrdenNiDeOrdenAjena()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnico = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico, PermisosTecnico());

            using var respPropia = await cliTecnico.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/pagos");
            using var respAjena = await cliTecnico.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaBId}/pagos");

            Assert.Equal(HttpStatusCode.Forbidden, respPropia.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respAjena.StatusCode);

            // Tampoco se filtran los pagos ni costos históricos dentro del detalle de su OS asignada
            using var respDetalle = await cliTecnico.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}");
            Assert.Equal(HttpStatusCode.OK, respDetalle.StatusCode);
            var detalle = await respDetalle.Content.ReadFromJsonAsync<OrdenServicioDetalleResponse>();
            Assert.NotNull(detalle);
            Assert.Empty(detalle.Pagos ?? []);
            Assert.Equal(0m, detalle.TotalPagado);
            Assert.NotEmpty(detalle.Detalles);
            Assert.All(detalle.Detalles, d => Assert.Equal(0m, d.CostoUnitarioHistorico));
        }
    }

    [Fact]
    public async Task A01_TecnicoNoRecibeCostosHistoricosNiDatosFinancierosEnDetalleListadoYFormatoAtencion()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnico = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico, PermisosTecnico());
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin, PermisosDefinidos.Todos);

            // 1. Detalle de OS asignada: oculta costoUnitarioHistorico, pagos, venta y descuento al Técnico
            var detTec = await cliTecnico.GetFromJsonAsync<OrdenServicioDetalleResponse>($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}");
            var detGer = await cliGerencia.GetFromJsonAsync<OrdenServicioDetalleResponse>($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}");
            Assert.NotNull(detTec);
            Assert.NotNull(detGer);
            Assert.Single(detTec!.Detalles);
            Assert.Equal(0m, detTec.Detalles[0].CostoUnitarioHistorico);
            Assert.Equal(22.50m, detGer!.Detalles[0].CostoUnitarioHistorico);
            Assert.Equal(0m, detTec.TotalPagado);
            Assert.Equal(detTec.Total, detTec.Saldo);
            Assert.Equal("Pendiente", detTec.EstadoPago);
            Assert.Empty(detTec.Pagos ?? []);
            Assert.Equal(50m, detGer.TotalPagado);

            // 2. Listado de OS: oculta totalPagado, saldo, venta, comprobante y descuento en orden con adelanto y orden liquidada
            var listaTec = await cliTecnico.GetFromJsonAsync<List<OrdenServicioResponse>>("/api/ordenes-servicio");
            var listaGer = await cliGerencia.GetFromJsonAsync<List<OrdenServicioResponse>>("/api/ordenes-servicio");
            Assert.NotNull(listaTec);
            Assert.NotNull(listaGer);

            var osATec = Assert.Single(listaTec!, o => o.Id == esc.OrdenAsignadaAId);
            Assert.Equal(0m, osATec.TotalPagado);
            Assert.Equal(200m, osATec.Saldo);
            Assert.Equal("Pendiente", osATec.EstadoPago);

            var osEntTec = Assert.Single(listaTec!, o => o.Id == esc.OrdenEntregadaAId);
            Assert.Null(osEntTec.VentaId);
            Assert.Null(osEntTec.ComprobanteSerieNumero);
            Assert.Equal(0m, osEntTec.MontoDescuentoVenta);
            Assert.Null(osEntTec.TotalVenta);
            Assert.Equal(0m, osEntTec.TotalPagado);

            // Gerencia conserva datos financieros completos en listado
            var osAGer = Assert.Single(listaGer!, o => o.Id == esc.OrdenAsignadaAId);
            var osEntGer = Assert.Single(listaGer!, o => o.Id == esc.OrdenEntregadaAId);
            Assert.Equal(50m, osAGer.TotalPagado);
            Assert.NotNull(osEntGer.VentaId);
            Assert.Equal(15m, osEntGer.MontoDescuentoVenta);
            Assert.Equal(135m, osEntGer.TotalVenta);

            // 3. Formato de atención (JSON y HTML): oculta totalPagado y mantiene saldo = total al Técnico
            var fmtTec = await cliTecnico.GetFromJsonAsync<FormatoAtencionResponse>($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/formato-atencion");
            var fmtGer = await cliGerencia.GetFromJsonAsync<FormatoAtencionResponse>($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/formato-atencion");
            Assert.NotNull(fmtTec);
            Assert.NotNull(fmtGer);
            Assert.Equal(0m, fmtTec!.Financiero.TotalPagado);
            Assert.Equal(200m, fmtTec.Financiero.SaldoPendiente);
            Assert.Equal(50m, fmtGer!.Financiero.TotalPagado);
            Assert.Equal(150m, fmtGer.Financiero.SaldoPendiente);

            var htmlTec = await cliTecnico.GetStringAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/formato-atencion/imprimir");
            var htmlGer = await cliGerencia.GetStringAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/formato-atencion/imprimir");
            Assert.DoesNotContain("Pagado / Adelanto", htmlTec);
            Assert.DoesNotContain("SALDO PENDIENTE", htmlTec);
            Assert.Contains("Pagado / Adelanto", htmlGer);
            Assert.Contains("SALDO PENDIENTE", htmlGer);
        }
    }

    [Fact]
    public async Task Pagos_RecepcionGerenciaYClientePropietarioConservanAcceso()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin, PermisosDefinidos.Todos);
            using var cliRecepcion = ClientePara(app, esc.RecepcionId, RolesDefinidos.Recepcion,
                [PermisosDefinidos.VentasVer, PermisosDefinidos.VentasCrear, PermisosDefinidos.OrdenesVerTodas]);
            using var cliCliente = ClientePara(app, esc.ClienteUsuarioId, RolesDefinidos.Cliente,
                [PermisosDefinidos.PortalAcceso, PermisosDefinidos.OrdenesVerAsignadas]);

            using var rGer = await cliGerencia.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/pagos");
            using var rRec = await cliRecepcion.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/pagos");
            using var rCliPropia = await cliCliente.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/pagos");
            using var rCliAjena = await cliCliente.GetAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaBId}/pagos");

            Assert.Equal(HttpStatusCode.OK, rGer.StatusCode);
            Assert.Equal(HttpStatusCode.OK, rRec.StatusCode);
            Assert.Equal(HttpStatusCode.OK, rCliPropia.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, rCliAjena.StatusCode);

            var pagos = await rRec.Content.ReadFromJsonAsync<List<PagoResponse>>();
            Assert.Single(pagos!);
            Assert.Equal(50m, pagos![0].Monto);
        }
    }

    [Fact]
    public async Task PagosService_ConSoloTecnicoIdAislaOrdenAjena()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var scope = app.Services.CreateScope();
            var pagoService = scope.ServiceProvider.GetRequiredService<IPagoService>();

            var ajena = await pagoService.GetPagosByOrdenServicioIdAsync(esc.OrdenAsignadaBId, null, esc.TecnicoAId);
            var propia = await pagoService.GetPagosByOrdenServicioIdAsync(esc.OrdenAsignadaAId, null, esc.TecnicoAId);

            Assert.Equal(ServiceResultStatus.NotFound, ajena.Status);
            Assert.Equal(ServiceResultStatus.Success, propia.Status);
        }
    }

    // -------------------------------------------------------------------------
    // 5.2. Reasignación de técnicos desde diagnóstico
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Diagnostico_TecnicoNoPuedeReasignarOrdenConPutNiPost()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnico = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico, PermisosTecnico());
            var payload = new RegistrarDiagnosticoRequest(
                Diagnostico: "Bujía carbonizada",
                TecnicoAsignadoId: esc.TecnicoBId,
                Observaciones: null);

            using var respPut = await cliTecnico.PutAsJsonAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/diagnostico", payload);
            using var respPost = await cliTecnico.PostAsJsonAsync($"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/diagnostico", payload);

            Assert.Equal(HttpStatusCode.Forbidden, respPut.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respPost.StatusCode);

            using var scope = app.Services.CreateScope();
            var orden = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .OrdenesServicio.FindAsync(esc.OrdenAsignadaAId);
            Assert.Equal(esc.TecnicoAId, orden!.TecnicoAsignadoId);
        }
    }

    [Fact]
    public async Task Diagnostico_TecnicoConservaDiagnosticoYSolucion_YGerenciaPuedeReasignar()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnico = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico, PermisosTecnico());
            using var respDiag = await cliTecnico.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/diagnostico",
                new RegistrarDiagnosticoRequest(Diagnostico: "Falla de carburación", TecnicoAsignadoId: null, Observaciones: null, Solucion: "Limpieza de carburador"));

            Assert.Equal(HttpStatusCode.OK, respDiag.StatusCode);
            var actualizada = await respDiag.Content.ReadFromJsonAsync<OrdenServicioResponse>();
            Assert.Equal("Falla de carburación", actualizada!.Diagnostico);
            Assert.Equal("Limpieza de carburador", actualizada.Solucion);

            // Gerencia/Admin conserva la capacidad de reasignar si tiene ordenes.asignar_tecnico
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin, PermisosDefinidos.Todos);
            using var respReasignar = await cliGerencia.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/diagnostico",
                new RegistrarDiagnosticoRequest(Diagnostico: "Revisión complementaria", TecnicoAsignadoId: esc.TecnicoBId, Observaciones: null));

            Assert.Equal(HttpStatusCode.OK, respReasignar.StatusCode);
            var reasignada = await respReasignar.Content.ReadFromJsonAsync<OrdenServicioResponse>();
            Assert.Equal(esc.TecnicoBId, reasignada!.TecnicoAsignadoId);
        }
    }

    // -------------------------------------------------------------------------
    // 5.3. Exposición de costos en inventario y motos
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Costos_TecnicoNoRecibeCostosEnProductosMovimientosNiMotos_YConservaConsulta()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnico = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico, PermisosTecnico());

            var productos = await cliTecnico.GetFromJsonAsync<List<ProductoResponse>>("/api/productos");
            var prodDetalle = await cliTecnico.GetFromJsonAsync<ProductoResponse>($"/api/productos/{esc.ProductoId}");
            var invProductos = await cliTecnico.GetFromJsonAsync<List<ProductoResponse>>("/api/inventario/productos");
            var movimientos = await cliTecnico.GetFromJsonAsync<List<MovimientoInventarioResponse>>("/api/inventario/movimientos");
            var movProd = await cliTecnico.GetFromJsonAsync<List<MovimientoInventarioResponse>>($"/api/productos/{esc.ProductoId}/movimientos");
            var motos = await cliTecnico.GetFromJsonAsync<List<MotoResponse>>("/api/motos");

            Assert.NotEmpty(productos!);
            Assert.All(productos!, p => Assert.Null(p.Costo));
            Assert.NotNull(prodDetalle);
            Assert.Null(prodDetalle!.Costo);
            Assert.Equal(45m, prodDetalle.PrecioVenta);
            Assert.Equal(10, prodDetalle.StockActual);

            Assert.All(invProductos!, p => Assert.Null(p.Costo));
            Assert.NotEmpty(movimientos!);
            Assert.All(movimientos!, m => Assert.Null(m.CostoUnitario));
            Assert.NotEmpty(movProd!);
            Assert.All(movProd!, m => Assert.Null(m.CostoUnitario));
            Assert.NotEmpty(motos!);
            Assert.All(motos!, m => Assert.Null(m.CostoUnitario));
        }
    }

    [Fact]
    public async Task Costos_GerenciaRecibeCostosRealesEnProductosMovimientosYMotos()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin, PermisosDefinidos.Todos);

            var prodDetalle = await cliGerencia.GetFromJsonAsync<ProductoResponse>($"/api/productos/{esc.ProductoId}");
            var movimientos = await cliGerencia.GetFromJsonAsync<List<MovimientoInventarioResponse>>("/api/inventario/movimientos");
            var motos = await cliGerencia.GetFromJsonAsync<List<MotoResponse>>("/api/motos");

            Assert.Equal(22.50m, prodDetalle!.Costo);
            Assert.Contains(movimientos!, m => m.CostoUnitario == 22.50m);
            Assert.Contains(motos!, m => m.CostoUnitario == 4900m);
        }
    }

    // -------------------------------------------------------------------------
    // 5.4. Fotografías de OS
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Fotos_VendedorNoPuedeSubirNiEliminar_YTecnicoProtegeFotosAjenasYEstadosTerminales()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            // Vendedor (sin permisos de OS) recibe 403 al subir o eliminar
            using var cliVendedor = ClientePara(app, esc.VendedorId, RolesDefinidos.Vendedor,
                [PermisosDefinidos.VentasVer, PermisosDefinidos.VentasCrear]);
            using var respVendSubir = await cliVendedor.PostAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos", CrearFormFoto());
            using var respVendBorrar = await cliVendedor.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos/{esc.FotoDeTecnicoAId}");

            Assert.Equal(HttpStatusCode.Forbidden, respVendSubir.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respVendBorrar.StatusCode);

            using var cliTecnicoA = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico, PermisosTecnico());

            // Técnico NO puede eliminar fotos de Recepción ni de Gerencia en su propia OS
            using var respBorrarRecepcion = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos/{esc.FotoDeRecepcionId}");
            using var respBorrarGerencia = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos/{esc.FotoDeGerenciaId}");
            Assert.Equal(HttpStatusCode.Forbidden, respBorrarRecepcion.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respBorrarGerencia.StatusCode);

            // Técnico NO puede subir ni eliminar fotos en OS Entregada
            using var respSubirEntregada = await cliTecnicoA.PostAsync(
                $"/api/ordenes-servicio/{esc.OrdenEntregadaAId}/fotos", CrearFormFoto());
            using var respBorrarEntregada = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenEntregadaAId}/fotos/{esc.FotoEnEntregadaId}");
            Assert.Equal(HttpStatusCode.BadRequest, respSubirEntregada.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, respBorrarEntregada.StatusCode);

            // Técnico SÍ puede subir foto a su OS activa y eliminar su propia foto
            using var respSubirPropia = await cliTecnicoA.PostAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos", CrearFormFoto());
            Assert.Equal(HttpStatusCode.Created, respSubirPropia.StatusCode);

            using var respBorrarPropia = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos/{esc.FotoDeTecnicoAId}");
            Assert.Equal(HttpStatusCode.NoContent, respBorrarPropia.StatusCode);

            // Recepción NO puede eliminar fotos registradas por Gerencia/Admin
            using var cliRecepcion = ClientePara(app, esc.RecepcionId, RolesDefinidos.Recepcion,
                [PermisosDefinidos.OrdenesVerTodas, PermisosDefinidos.OrdenesEditar]);
            using var respRecBorrarGer = await cliRecepcion.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos/{esc.FotoDeGerenciaId}");
            Assert.Equal(HttpStatusCode.Forbidden, respRecBorrarGer.StatusCode);

            // Gerencia/Admin SÍ puede eliminar fotos de OS activa, pero NO de OS entregada
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin, PermisosDefinidos.Todos);
            using var respGerBorrarEntregada = await cliGerencia.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenEntregadaAId}/fotos/{esc.FotoEnEntregadaId}");
            using var respGerBorrarActiva = await cliGerencia.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAsignadaAId}/fotos/{esc.FotoDeRecepcionId}");
            Assert.Equal(HttpStatusCode.BadRequest, respGerBorrarEntregada.StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, respGerBorrarActiva.StatusCode);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers de infraestructura de pruebas
    // -------------------------------------------------------------------------

    private static string[] PermisosTecnico() =>
    [
        PermisosDefinidos.OrdenesVerAsignadas,
        PermisosDefinidos.OrdenesDiagnostico,
        PermisosDefinidos.OrdenesCambiarEstado,
        PermisosDefinidos.UnidadesVer,
        PermisosDefinidos.InventarioVer,
        PermisosDefinidos.ServiciosVer,
        PermisosDefinidos.CitasVer,
    ];

    private static MultipartFormDataContent CrearFormFoto()
    {
        var form = new MultipartFormDataContent();
        var archivo = new ByteArrayContent([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]);
        archivo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(archivo, "archivo", "evidencia.jpg");
        form.Add(new StringContent(((int)EtapaFotoOrdenServicio.Diagnostico).ToString()), "etapa");
        form.Add(new StringContent("Prueba de foto"), "observacion");
        return form;
    }

    private static HttpClient ClientePara(
        WebApplication app, Guid usuarioId, string rol, IEnumerable<string> permisos)
    {
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-Id", usuarioId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Rol", rol);
        client.DefaultRequestHeaders.Add("X-Test-Permisos", string.Join(",", permisos));
        return client;
    }

    private static async Task<(WebApplication App, EscenarioSeguridad Escenario)> CrearServidorAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        var dbName = Guid.NewGuid().ToString();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddDbContext<ApplicationDbContext>(options => options
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        builder.Services
            .AddIdentityCore<Usuario>(options => SeguridadLogin.ConfigurarBloqueo(options.Lockout))
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
        builder.Services.AddScoped<IConfiguracionService, ConfiguracionService>();
        builder.Services.AddScoped<IExportacionExcelService, ExportacionExcelService>();
        builder.Services.AddScoped<IReporteService, ReporteService>();
        builder.Services.AddScoped<IOrdenServicioService, OrdenServicioService>();
        builder.Services.AddScoped<IPagoService, PagoService>();
        builder.Services.AddScoped<IInventarioService, InventarioService>();
        builder.Services.AddScoped<MotosService>();
        builder.Services.AddSingleton<IAlmacenamientoArchivoService, AlmacenamientoFotosEnMemoria>();
        builder.Services.AddScoped<IFotoOrdenServicioService, FotoOrdenServicioService>();

        builder.Services.AddAuthentication(AuthPrueba.Esquema)
            .AddScheme<AuthenticationSchemeOptions, AuthPrueba>(AuthPrueba.Esquema, _ => { });

        builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(OrdenServicioEndpoints.PoliticaVerOrdenes, policy =>
                policy.Requirements.Add(new PermissionRequirement(PermisosDefinidos.OrdenesVerTodas, PermisosDefinidos.OrdenesVerAsignadas)));
            options.AddPolicy(OrdenServicioEndpoints.PoliticaVerPagosOrden, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.VentasVer,
                    PermisosDefinidos.VentasCrear,
                    PermisosDefinidos.CajaConsultar,
                    PermisosDefinidos.PortalAcceso)));
            options.AddPolicy(OrdenServicioEndpoints.PoliticaAprobacionCliente, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.OrdenesEditar,
                    PermisosDefinidos.PortalAcceso,
                    PermisosDefinidos.VentasCrear)));
            options.AddPolicy(OrdenServicioEndpoints.PoliticaModificarDetalles, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.OrdenesEditar,
                    PermisosDefinidos.OrdenesAgregarItems)));
            options.AddPolicy(FotoEndpoints.PoliticaGestionarFotos, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.OrdenesCrear,
                    PermisosDefinidos.OrdenesEditar,
                    PermisosDefinidos.OrdenesDiagnostico,
                    PermisosDefinidos.OrdenesCambiarEstado)));
            options.AddPolicy(InventarioEndpoints.PoliticaVerCostos, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.InventarioEditar,
                    PermisosDefinidos.InventarioAjustar,
                    PermisosDefinidos.ComprasVer,
                    PermisosDefinidos.ComprasRegistrar,
                    PermisosDefinidos.ReportesVerFinancieros)));

            foreach (var permiso in PermisosDefinidos.Todos)
            {
                options.AddPolicy(permiso, policy =>
                    policy.Requirements.Add(new PermissionRequirement(permiso)));
            }
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapOrdenServicioEndpoints();
        app.MapFotoEndpoints();
        app.MapInventarioEndpoints();
        app.MapMotoEndpoints();

        EscenarioSeguridad escenario;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await RolSeeder.SeedAsync(db);

            var roles = await db.Roles.ToDictionaryAsync(r => r.Nombre, r => r.Id);

            Usuario NuevoUsuario(string nombre, string email, string rol)
            {
                var u = new Usuario
                {
                    Id = Guid.NewGuid(),
                    UserName = email,
                    Email = email,
                    NombreCompleto = nombre,
                    Activo = true
                };
                db.Usuarios.Add(u);
                db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = roles[rol] });
                return u;
            }

            var gerencia = NuevoUsuario("Gerente Prueba", "gerencia@test.local", RolesDefinidos.GerenciaAdmin);
            var recepcion = NuevoUsuario("Recepcion Prueba", "recepcion@test.local", RolesDefinidos.Recepcion);
            var tecnicoA = NuevoUsuario("Tecnico A", "tecnicoa@test.local", RolesDefinidos.Tecnico);
            var tecnicoB = NuevoUsuario("Tecnico B", "tecnicob@test.local", RolesDefinidos.Tecnico);
            var vendedor = NuevoUsuario("Vendedor Prueba", "vendedor@test.local", RolesDefinidos.Vendedor);
            var usuarioCli = NuevoUsuario("Cliente Portal", "cliente@test.local", RolesDefinidos.Cliente);

            var clienteA = new Cliente { Id = Guid.NewGuid(), NombreCompleto = "Cliente Uno", DocumentoIdentidad = "70000001", UsuarioId = usuarioCli.Id, Activo = true };
            var clienteB = new Cliente { Id = Guid.NewGuid(), NombreCompleto = "Cliente Dos", DocumentoIdentidad = "70000002", Activo = true };

            var vehA = new Vehiculo { Id = Guid.NewGuid(), ClienteId = clienteA.Id, Marca = "Yamaha", Modelo = "FZ-S", Placa = "AAA-111", Activo = true };
            var vehB = new Vehiculo { Id = Guid.NewGuid(), ClienteId = clienteB.Id, Marca = "Yamaha", Modelo = "MT-03", Placa = "BBB-222", Activo = true };

            var osA = new OrdenServicio
            {
                Id = Guid.NewGuid(),
                NumeroOrden = "OS-SEG-001",
                ClienteId = clienteA.Id,
                VehiculoId = vehA.Id,
                TecnicoAsignadoId = tecnicoA.Id,
                Estado = EstadoOrdenServicio.EnProceso,
                FechaIngreso = DateTime.UtcNow.AddHours(-4),
                FechaApertura = DateTime.UtcNow.AddHours(-4),
                Total = 200m,
                Activo = true
            };
            var osB = new OrdenServicio
            {
                Id = Guid.NewGuid(),
                NumeroOrden = "OS-SEG-002",
                ClienteId = clienteB.Id,
                VehiculoId = vehB.Id,
                TecnicoAsignadoId = tecnicoB.Id,
                Estado = EstadoOrdenServicio.EnProceso,
                FechaIngreso = DateTime.UtcNow.AddHours(-3),
                FechaApertura = DateTime.UtcNow.AddHours(-3),
                Total = 300m,
                Activo = true
            };
            var osEntregada = new OrdenServicio
            {
                Id = Guid.NewGuid(),
                NumeroOrden = "OS-SEG-003",
                ClienteId = clienteA.Id,
                VehiculoId = vehA.Id,
                TecnicoAsignadoId = tecnicoA.Id,
                Estado = EstadoOrdenServicio.Entregada,
                FechaIngreso = DateTime.UtcNow.AddDays(-2),
                FechaApertura = DateTime.UtcNow.AddDays(-2),
                FechaSalida = DateTime.UtcNow.AddDays(-1),
                FechaCierre = DateTime.UtcNow.AddDays(-1),
                Total = 150m,
                Activo = true
            };

            var metodoEfectivo = new MetodoPago { Id = Guid.NewGuid(), Codigo = "EFECTIVO", Nombre = "Efectivo", Activo = true };
            var pagoA = new Pago
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osA.Id,
                MetodoPagoId = metodoEfectivo.Id,
                Monto = 50m,
                EsAnticipo = true,
                Fecha = DateTime.UtcNow.AddHours(-2),
                UsuarioId = recepcion.Id,
                Activo = true
            };
            var pagoB = new Pago
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osB.Id,
                MetodoPagoId = metodoEfectivo.Id,
                Monto = 100m,
                EsAnticipo = true,
                Fecha = DateTime.UtcNow.AddHours(-2),
                UsuarioId = recepcion.Id,
                Activo = true
            };

            var cat = new CategoriaProducto { Id = Guid.NewGuid(), Nombre = "Filtros", Activo = true };
            var producto = new Producto
            {
                Id = Guid.NewGuid(),
                CategoriaId = cat.Id,
                Codigo = "FLT-01",
                Nombre = "Filtro de aceite",
                Unidad = "UND",
                PrecioVenta = 45m,
                Costo = 22.50m,
                StockActual = 10,
                Tipo = TipoProducto.Repuesto,
                Activo = true
            };
            var movimiento = new MovimientoInventario
            {
                Id = Guid.NewGuid(),
                ProductoId = producto.Id,
                Tipo = TipoMovimientoInventario.Entrada,
                Cantidad = 10,
                CostoUnitario = 22.50m,
                Motivo = "Stock inicial",
                Activo = true
            };
            var modeloMoto = new Producto
            {
                Id = Guid.NewGuid(),
                CategoriaId = cat.Id,
                Codigo = "YB125",
                Nombre = "Yamaha YB125",
                Unidad = "UND",
                PrecioVenta = 6500m,
                Costo = 4900m,
                StockActual = 1,
                Tipo = TipoProducto.Vehiculo,
                Activo = true
            };
            var unidadMoto = new UnidadInventario
            {
                Id = Guid.NewGuid(),
                ProductoId = modeloMoto.Id,
                NumeroSerieVIN = "ME1YB125TEST0001",
                CostoUnitario = 4900m,
                Estado = EstadoUnidadInventario.EnStock,
                Activo = true
            };

            var detalleOsA = new DetalleServicio
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osA.Id,
                ProductoId = producto.Id,
                TipoItem = TipoItemServicio.Repuesto,
                Descripcion = producto.Nombre,
                Cantidad = 1,
                PrecioUnitario = 38.14m,
                PrecioUnitarioConIgv = 45m,
                CostoUnitarioHistorico = 22.50m,
                TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                SubtotalGravado = 38.14m,
                PorcentajeIgvAplicado = 18m,
                MontoIgv = 6.86m,
                Total = 45m,
                Activo = true
            };
            var ventaEntregada = new Venta
            {
                Id = Guid.NewGuid(),
                ClienteId = clienteA.Id,
                OrdenServicioId = osEntregada.Id,
                Estado = EstadoVenta.Confirmada,
                Fecha = DateTime.UtcNow.AddDays(-1),
                SubtotalGravadoBruto = 127.12m,
                SubtotalGravado = 114.41m,
                MontoIgv = 20.59m,
                TipoDescuento = TipoDescuento.MontoFijo,
                ValorDescuento = 15m,
                MontoDescuento = 15m,
                MontoDescuentoBase = 12.71m,
                MontoDescuentoIgv = 2.29m,
                Total = 135m,
                Activo = true
            };

            var fotoTecA = new FotoOrdenServicio
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osA.Id,
                NombreArchivoOriginal = "tec.jpg",
                NombreArchivoAlmacenado = "tec.jpg",
                RutaRelativa = "os/tec.jpg",
                ContentType = "image/jpeg",
                TamanioBytes = 1024,
                Etapa = EtapaFotoOrdenServicio.Diagnostico,
                UsuarioId = tecnicoA.Id,
                Activo = true
            };
            var fotoRec = new FotoOrdenServicio
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osA.Id,
                NombreArchivoOriginal = "rec.jpg",
                NombreArchivoAlmacenado = "rec.jpg",
                RutaRelativa = "os/rec.jpg",
                ContentType = "image/jpeg",
                TamanioBytes = 1024,
                Etapa = EtapaFotoOrdenServicio.Ingreso,
                UsuarioId = recepcion.Id,
                Activo = true
            };
            var fotoGer = new FotoOrdenServicio
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osA.Id,
                NombreArchivoOriginal = "ger.jpg",
                NombreArchivoAlmacenado = "ger.jpg",
                RutaRelativa = "os/ger.jpg",
                ContentType = "image/jpeg",
                TamanioBytes = 1024,
                Etapa = EtapaFotoOrdenServicio.Ingreso,
                UsuarioId = gerencia.Id,
                Activo = true
            };
            var fotoEntregada = new FotoOrdenServicio
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osEntregada.Id,
                NombreArchivoOriginal = "ent.jpg",
                NombreArchivoAlmacenado = "ent.jpg",
                RutaRelativa = "os/ent.jpg",
                ContentType = "image/jpeg",
                TamanioBytes = 1024,
                Etapa = EtapaFotoOrdenServicio.Entrega,
                UsuarioId = tecnicoA.Id,
                Activo = true
            };

            db.AddRange(
                clienteA, clienteB, vehA, vehB, osA, osB, osEntregada, detalleOsA, ventaEntregada,
                metodoEfectivo, pagoA, pagoB,
                cat, producto, movimiento, modeloMoto, unidadMoto,
                fotoTecA, fotoRec, fotoGer, fotoEntregada);
            await db.SaveChangesAsync();

            escenario = new EscenarioSeguridad(
                gerencia.Id, recepcion.Id, tecnicoA.Id, tecnicoB.Id, vendedor.Id, usuarioCli.Id,
                osA.Id, osB.Id, osEntregada.Id, producto.Id,
                fotoTecA.Id, fotoRec.Id, fotoGer.Id, fotoEntregada.Id);
        }

        await app.StartAsync();
        return (app, escenario);
    }

    private sealed class AuthPrueba(
        IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        public const string Esquema = "SeguridadTecnicoPrueba";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, Request.Headers["X-Test-Id"].ToString()),
                new(ClaimTypes.Role, Request.Headers["X-Test-Rol"].ToString()),
            };
            var permisos = Request.Headers["X-Test-Permisos"].ToString();
            foreach (var p in permisos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                claims.Add(new Claim("permission", p));
            }
            var identidad = new ClaimsIdentity(claims, Esquema);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Esquema)));
        }
    }

    private sealed class AlmacenamientoFotosEnMemoria : IAlmacenamientoArchivoService
    {
        public Task<(string rutaRelativa, string nombreAlmacenado)> GuardarFotoAsync(
            Stream stream, string nombreOriginal, string contentType, string subcarpeta, CancellationToken ct = default)
        {
            var nombre = $"{Guid.NewGuid():N}.jpg";
            return Task.FromResult(($"{subcarpeta}/{nombre}", nombre));
        }

        public Task<(Stream stream, string contentType)?> ObtenerArchivoAsync(string rutaRelativa, CancellationToken ct = default)
            => Task.FromResult<(Stream, string)?>((new MemoryStream([0xFF, 0xD8]), "image/jpeg"));

        public Task<bool> EliminarArchivoAsync(string rutaRelativa, CancellationToken ct = default)
            => Task.FromResult(true);
    }
}

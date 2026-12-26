using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CRMTeamBenavides.Api.Configuration;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.BorradoresTrabajo;
using CRMTeamBenavides.Api.Features.Fotos;
using CRMTeamBenavides.Api.Features.Inventario;
using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Almacenamiento;
using CRMTeamBenavides.Api.Services.Exportacion;
using CRMTeamBenavides.Api.Services.Notificaciones;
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
/// Pruebas integrales por HTTP (con autorización real) del módulo de Borradores y notas del técnico,
/// restricción de edición directa del Técnico (Fase 5), aislamiento, notificaciones, auditoría
/// y pase a limpio atómico (Fase 6).
/// </summary>
public class BorradoresTrabajoTecnicoTests
{
    private sealed record Escenario(
        Guid GerenciaId,
        Guid RecepcionId,
        Guid TecnicoAId,
        Guid TecnicoBId,
        Guid OrdenAId,
        Guid OrdenBId,
        Guid DetalleExistenteAId,
        Guid ProductoFiltroId,
        Guid ProductoSinStockId,
        Guid ServicioAfinamientoId);

    // -------------------------------------------------------------------------
    // Fase 5: Restricción de edición directa del Técnico (sin afectar Recepción ni Gerencia)
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Fase5_TecnicoNoPuedeAgregarEditarNiEliminarItemsOficiales_RecepcionYGerenciaConservanTodo()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            // Verificar que RolSeeder revoca ordenes.agregar_items incluso si ya existía en BD
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var rolTec = await db.Roles.SingleAsync(r => r.Nombre == RolesDefinidos.Tecnico);
                var permAgregar = await db.Permisos.SingleAsync(p => p.Codigo == PermisosDefinidos.OrdenesAgregarItems);
                db.RolPermisos.Add(new RolPermiso { RolId = rolTec.Id, PermisoId = permAgregar.Id });
                await db.SaveChangesAsync();

                await RolSeeder.SeedAsync(db);

                var aunTiene = await db.RolPermisos.AnyAsync(rp => rp.RolId == rolTec.Id && rp.PermisoId == permAgregar.Id);
                Assert.False(aunTiene);
            }

            using var cliTecnico = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico);
            using var cliRecepcion = ClientePara(app, esc.RecepcionId, RolesDefinidos.Recepcion);
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);

            // Técnico bloqueado con 403 en POST, PUT y DELETE de detalles oficiales
            using var respTecPost = await cliTecnico.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles",
                new AgregarDetalleServicioRequest(ProductoId: esc.ProductoFiltroId, Descripcion: null, Cantidad: 1, PrecioUnitario: null));
            using var respTecPut = await cliTecnico.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles/{esc.DetalleExistenteAId}",
                new ActualizarDetalleServicioRequest(Cantidad: 2));
            using var respTecDel = await cliTecnico.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles/{esc.DetalleExistenteAId}");

            Assert.Equal(HttpStatusCode.Forbidden, respTecPost.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respTecPut.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respTecDel.StatusCode);

            // Técnico CONSERVA diagnóstico y cambio de estado autorizado
            using var respDiag = await cliTecnico.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/diagnostico",
                new RegistrarDiagnosticoRequest("Cadena destensada", null, null, "Ajuste y lubricación"));
            Assert.Equal(HttpStatusCode.OK, respDiag.StatusCode);

            using var respEstado = await cliTecnico.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/estado",
                new CambiarEstadoOrdenServicioRequest(EstadoOrdenServicio.Lista, "Trabajo culminado"));
            Assert.Equal(HttpStatusCode.OK, respEstado.StatusCode);

            using var respReabrir = await cliTecnico.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/estado",
                new CambiarEstadoOrdenServicioRequest(EstadoOrdenServicio.EnProceso, "Reajuste menor"));
            Assert.Equal(HttpStatusCode.OK, respReabrir.StatusCode);

            // Recepción CONSERVA su flujo normal de ítems oficiales
            using var respRecPost = await cliRecepcion.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles",
                new AgregarDetalleServicioRequest(
                    ProductoId: null,
                    Descripcion: "Mano de obra adicional",
                    Cantidad: 1,
                    PrecioUnitario: 60m,
                    TipoItem: TipoItemServicio.ManoDeObra,
                    PrecioIncluyeIgv: true));
            Assert.Equal(HttpStatusCode.Created, respRecPost.StatusCode);
            var creadoRec = await respRecPost.Content.ReadFromJsonAsync<DetalleServicioResponse>();

            using var respRecPut = await cliRecepcion.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles/{creadoRec!.Id}",
                new ActualizarDetalleServicioRequest(PrecioUnitario: 70m));
            Assert.Equal(HttpStatusCode.OK, respRecPut.StatusCode);

            using var respRecDel = await cliRecepcion.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles/{creadoRec.Id}");
            Assert.Equal(HttpStatusCode.OK, respRecDel.StatusCode);

            // Gerencia CONSERVA su flujo normal
            using var respGerPost = await cliGerencia.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/detalles",
                new AgregarDetalleServicioRequest(
                    ProductoId: null,
                    Descripcion: "Revisión eléctrica",
                    Cantidad: 1,
                    PrecioUnitario: 40m,
                    TipoItem: TipoItemServicio.ManoDeObra,
                    PrecioIncluyeIgv: true));
            Assert.Equal(HttpStatusCode.Created, respGerPost.StatusCode);
        }
    }

    // -------------------------------------------------------------------------
    // Ciclo completo del Técnico + Aislamiento + No-mutación comercial
    // -------------------------------------------------------------------------

    [Fact]
    public async Task FlujoCompleto_TecnicoCreaObservaReenvia_GerenciaApruebaSinAlterarComercial_YRecepcionBloqueada()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnicoA = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico);
            using var cliTecnicoB = ClientePara(app, esc.TecnicoBId, RolesDefinidos.Tecnico);
            using var cliRecepcion = ClientePara(app, esc.RecepcionId, RolesDefinidos.Recepcion);
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);

            // 1. Técnico A NO puede crear borrador en OS asignada a Técnico B
            using var respAjena = await cliTecnicoA.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenBId}/borradores",
                new CrearBorradorTrabajoRequest(Titulo: "Intento ajeno", ObservacionesTecnicas: "No permitido"));
            Assert.Equal(HttpStatusCode.Forbidden, respAjena.StatusCode);

            // 2. Técnico A crea borrador en su OS con múltiples conceptos (catálogo, consumible decimal, trabajo libre, gasto, alerta de precio)
            var crearReq = new CrearBorradorTrabajoRequest(
                Titulo: "Trabajos y consumibles del mantenimiento",
                ObservacionesTecnicas: "Se halló desgaste extra en pernos y aceite bajo",
                Items:
                [
                    new ItemBorradorTrabajoRequest(
                        TipoConcepto: TipoConceptoBorrador.Repuesto,
                        ProductoId: esc.ProductoFiltroId,
                        Cantidad: 2m,
                        UnidadMedida: "UND",
                        Observaciones: "Usados 2 filtros",
                        RequiereRevisionPrecio: true,
                        PrecioSugerido: 52m,
                        MotivoRevisionPrecio: "Nuevo lote del proveedor subió de costo"),
                    new ItemBorradorTrabajoRequest(
                        TipoConcepto: TipoConceptoBorrador.MaterialConsumible,
                        Descripcion: "Aceite sintético 10W-40 a granel",
                        Cantidad: 1.5m,
                        UnidadMedida: "L",
                        Observaciones: "Relleno completo"),
                    new ItemBorradorTrabajoRequest(
                        TipoConcepto: TipoConceptoBorrador.TrabajoRealizado,
                        Descripcion: "Extracción de perno roto en tapa de embrague",
                        Cantidad: 1m,
                        UnidadMedida: "SERV"),
                    new ItemBorradorTrabajoRequest(
                        TipoConcepto: TipoConceptoBorrador.ServicioCatalogo,
                        ServicioId: esc.ServicioAfinamientoId,
                        Cantidad: 1m),
                    new ItemBorradorTrabajoRequest(
                        TipoConcepto: TipoConceptoBorrador.OtroGasto,
                        Descripcion: "Tornería externa de bocina",
                        Cantidad: 1m,
                        UnidadMedida: "UND",
                        Observaciones: "Se mandó al tornero local")
                ],
                EnviarARevision: false);

            using var respCrear = await cliTecnicoA.PostAsJsonAsync($"/api/ordenes-servicio/{esc.OrdenAId}/borradores", crearReq);
            Assert.Equal(HttpStatusCode.Created, respCrear.StatusCode);
            var borrador = await respCrear.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>();
            Assert.NotNull(borrador);
            Assert.Equal(EstadoBorradorTrabajo.Borrador, borrador!.Estado);
            Assert.Equal(5, borrador.Items.Count);
            Assert.Equal(1, borrador.ItemsConAlertaPrecio);
            Assert.Equal(45m, borrador.Items[0].PrecioActualReferencia); // snapshot informativo del catálogo
            Assert.Equal(1.5m, borrador.Items[1].Cantidad);

            // 3. Aislamiento: Técnico B NO puede ver ni consultar el borrador de Técnico A por orden ni por ID
            using var respBAjenoLista = await cliTecnicoB.GetAsync($"/api/ordenes-servicio/{esc.OrdenAId}/borradores");
            using var respBAjenoId = await cliTecnicoB.GetAsync($"/api/borradores-trabajo/{borrador.Id}");
            Assert.Equal(HttpStatusCode.Forbidden, respBAjenoLista.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respBAjenoId.StatusCode);

            // 4. Técnico A envía el borrador a revisión
            using var respEnviar = await cliTecnicoA.PostAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{borrador.Id}/enviar", null);
            Assert.Equal(HttpStatusCode.OK, respEnviar.StatusCode);
            var enviado = await respEnviar.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>();
            Assert.Equal(EstadoBorradorTrabajo.EnviadoRevision, enviado!.Estado);
            Assert.NotNull(enviado.FechaEnvioRevision);

            // 5. Una vez enviado, el Técnico NO puede editarlo ni eliminarlo ni aprobarlo
            using var respEditEnviado = await cliTecnicoA.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{borrador.Id}",
                new ActualizarBorradorTrabajoRequest(Titulo: "Edit prohibido", Items: crearReq.Items));
            using var respDelEnviado = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{borrador.Id}");
            using var respTecAprobar = await cliTecnicoA.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar));
            Assert.Equal(HttpStatusCode.BadRequest, respEditEnviado.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, respDelEnviado.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respTecAprobar.StatusCode);

            // 6. Recepción NO tiene acceso a bandeja, revisión ni aplicación de borradores
            using var respRecBandeja = await cliRecepcion.GetAsync("/api/borradores-trabajo");
            using var respRecOrden = await cliRecepcion.GetAsync($"/api/ordenes-servicio/{esc.OrdenAId}/borradores");
            using var respRecRevisar = await cliRecepcion.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar));
            using var respRecAplicar = await cliRecepcion.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest([new ItemAplicarBorradorRequest(borrador.Items[0].Id, TipoItemServicio.Repuesto, 1)]));
            Assert.Equal(HttpStatusCode.Forbidden, respRecBandeja.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respRecOrden.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respRecRevisar.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, respRecAplicar.StatusCode);

            // 7. Gerencia recibe notificación y consulta la bandeja con filtro de alerta de precio
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var notifGer = await db.Notificaciones
                    .AnyAsync(n => n.UsuarioId == esc.GerenciaId && n.Tipo == TipoNotificacion.BorradorTecnicoEnviado);
                Assert.True(notifGer);
            }

            var bandeja = await cliGerencia.GetFromJsonAsync<List<BorradorTrabajoResumenResponse>>(
                $"/api/borradores-trabajo?estado={(int)EstadoBorradorTrabajo.EnviadoRevision}&soloConAlertaPrecio=true&tecnicoId={esc.TecnicoAId}");
            Assert.Single(bandeja!);
            Assert.Equal(borrador.Id, bandeja![0].Id);

            // 8. Gerencia NO puede observar ni rechazar sin motivo obligatorio
            using var respObsSinMotivo = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Observar, "   "));
            Assert.Equal(HttpStatusCode.BadRequest, respObsSinMotivo.StatusCode);

            // 9. Gerencia observa el borrador con motivo -> Técnico recibe notificación, edita y reenvía
            using var respObs = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Observar, "Confirmar cantidad exacta de filtros"));
            Assert.Equal(HttpStatusCode.OK, respObs.StatusCode);
            var observado = await respObs.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>();
            Assert.Equal(EstadoBorradorTrabajo.Observado, observado!.Estado);
            Assert.Equal("Confirmar cantidad exacta de filtros", observado.MotivoRevision);

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var notifTec = await db.Notificaciones
                    .AnyAsync(n => n.UsuarioId == esc.TecnicoAId && n.Tipo == TipoNotificacion.BorradorTecnicoRevisado);
                Assert.True(notifTec);
            }

            var itemsCorregidos = crearReq.Items!.ToList();
            itemsCorregidos[0] = itemsCorregidos[0] with { Cantidad = 1m, Observaciones = "Confirmado: 1 filtro" };
            using var respReenviar = await cliTecnicoA.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{borrador.Id}",
                new ActualizarBorradorTrabajoRequest(
                    Titulo: crearReq.Titulo,
                    ObservacionesTecnicas: "Cantidad verificada",
                    Items: itemsCorregidos,
                    EnviarARevision: true));
            Assert.Equal(HttpStatusCode.OK, respReenviar.StatusCode);
            var reenviado = await respReenviar.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>();
            Assert.Equal(EstadoBorradorTrabajo.EnviadoRevision, reenviado!.Estado);

            // 10. Gerencia aprueba el borrador -> NO altera OS, stock, catálogo ni ventas
            using var respAprobar = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar, "Validado para revisión comercial"));
            Assert.Equal(HttpStatusCode.OK, respAprobar.StatusCode);
            var aprobado = await respAprobar.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>();
            Assert.Equal(EstadoBorradorTrabajo.Aprobado, aprobado!.Estado);

            // Verificar INTEGRIDAD: aprobar NO modificó totales OS, detalles, stock ni precios del catálogo
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var os = await db.OrdenesServicio.Include(o => o.Detalles).SingleAsync(o => o.Id == esc.OrdenAId);
                var prod = await db.Productos.SingleAsync(p => p.Id == esc.ProductoFiltroId);
                var serv = await db.Servicios.SingleAsync(s => s.Id == esc.ServicioAfinamientoId);
                var movs = await db.MovimientosInventario.Where(m => m.OrdenServicioId == esc.OrdenAId).CountAsync();

                Assert.Equal(100m, os.Total);
                Assert.Single(os.Detalles, d => d.Activo);
                Assert.Equal(10, prod.StockActual);
                Assert.Equal(45m, prod.PrecioVenta);
                Assert.Equal(80m, serv.PrecioSugerido);
                Assert.Equal(0, movs);
            }

            // Técnico NO puede editar un borrador ya aprobado
            using var respEditAprobado = await cliTecnicoA.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{borrador.Id}",
                new ActualizarBorradorTrabajoRequest(Titulo: "Intento post-aprobación", Items: itemsCorregidos));
            Assert.Equal(HttpStatusCode.BadRequest, respEditAprobado.StatusCode);
        }
    }

    // -------------------------------------------------------------------------
    // Fase 6: Pase a limpio transaccional, no duplicación y revisión independiente de precios
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Fase6_AplicarAOrden_UsaReglasOficiales_EvitaDuplicados_YRevisaPrecioIndependientemente()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnicoA = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico);
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);

            // Crear y enviar borrador con repuesto, trabajo libre y repuesto sin stock
            using var respCrear = await cliTecnicoA.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores",
                new CrearBorradorTrabajoRequest(
                    Titulo: "Cierre de reparación",
                    Items:
                    [
                        new ItemBorradorTrabajoRequest(
                            TipoConcepto: TipoConceptoBorrador.Repuesto,
                            ProductoId: esc.ProductoFiltroId,
                            Cantidad: 2m,
                            RequiereRevisionPrecio: true,
                            PrecioSugerido: 55m,
                            MotivoRevisionPrecio: "Precio de distribuidor actualizado"),
                        new ItemBorradorTrabajoRequest(
                            TipoConcepto: TipoConceptoBorrador.TrabajoRealizado,
                            Descripcion: "Regulación de válvulas",
                            Cantidad: 1m),
                        new ItemBorradorTrabajoRequest(
                            TipoConcepto: TipoConceptoBorrador.Repuesto,
                            ProductoId: esc.ProductoSinStockId,
                            Cantidad: 3m)
                    ],
                    EnviarARevision: true));
            Assert.Equal(HttpStatusCode.Created, respCrear.StatusCode);
            var borrador = (await respCrear.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;

            // No se puede aplicar antes de estar Aprobado
            using var respAntesAprobar = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest([new ItemAplicarBorradorRequest(borrador.Items[0].Id, TipoItemServicio.Repuesto, 2)]));
            Assert.Equal(HttpStatusCode.BadRequest, respAntesAprobar.StatusCode);

            // Aprobar borrador
            using var respAprobar = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar));
            Assert.Equal(HttpStatusCode.OK, respAprobar.StatusCode);

            // Intentar aplicar repuesto válido + repuesto sin stock en la misma solicitud -> falla atómicamente sin descontar stock
            using var respFallaStock = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(borrador.Items[0].Id, TipoItemServicio.Repuesto, 2),
                    new ItemAplicarBorradorRequest(borrador.Items[2].Id, TipoItemServicio.Repuesto, 3)
                ]));
            Assert.Equal(HttpStatusCode.BadRequest, respFallaStock.StatusCode);

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var prod = await db.Productos.SingleAsync(p => p.Id == esc.ProductoFiltroId);
                Assert.Equal(10, prod.StockActual); // intacto tras el fallo
            }

            // Aplicar los 2 conceptos válidos (Repuesto usa precio oficial S/ 45 con IGV x 2 = 90; ManoDeObra S/ 50 con IGV)
            using var respAplicar = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(
                        ItemBorradorId: borrador.Items[0].Id,
                        TipoItem: TipoItemServicio.Repuesto,
                        Cantidad: 2,
                        ProductoId: esc.ProductoFiltroId),
                    new ItemAplicarBorradorRequest(
                        ItemBorradorId: borrador.Items[1].Id,
                        TipoItem: TipoItemServicio.ManoDeObra,
                        Cantidad: 1,
                        Descripcion: "Regulación de válvulas",
                        PrecioUnitario: 50m,
                        PrecioIncluyeIgv: true,
                        TipoAfectacionIgv: TipoAfectacionIgv.Gravado)
                ], "Pasado a limpio por Gerencia"));

            Assert.Equal(HttpStatusCode.OK, respAplicar.StatusCode);
            var resultado = (await respAplicar.Content.ReadFromJsonAsync<ResultadoAplicarBorradorResponse>())!;
            Assert.Equal(2, resultado.CantidadAplicadosAhora);
            Assert.Equal(1, resultado.CantidadPendientesRestantes);
            Assert.Equal(2, resultado.DetallesGenerados.Count);

            // Verificar stock, movimiento único, totales oficiales (100 inicial + 90 repuesto + 50 mano de obra = 240) y catálogo sin tocar
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var os = await db.OrdenesServicio.Include(o => o.Detalles).SingleAsync(o => o.Id == esc.OrdenAId);
                var prod = await db.Productos.SingleAsync(p => p.Id == esc.ProductoFiltroId);
                var movs = await db.MovimientosInventario.Where(m => m.OrdenServicioId == esc.OrdenAId && m.ProductoId == esc.ProductoFiltroId).ToListAsync();
                var eventos = await db.EventosAuditoria.Where(e => e.EntidadId == esc.OrdenAId.ToString() && e.Accion == "AplicarBorradorAOrden").ToListAsync();

                Assert.Equal(240m, os.Total);
                Assert.Equal(8, prod.StockActual);
                Assert.Equal(45m, prod.PrecioVenta); // aplicar NO modifica precio de catálogo
                Assert.Single(movs);
                Assert.Equal(2, movs[0].Cantidad);
                Assert.Single(eventos);
            }

            // Reintentar aplicar el mismo concepto -> 409 Conflict, sin duplicar detalles ni movimientos de stock
            using var respDuplicado = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest([new ItemAplicarBorradorRequest(borrador.Items[0].Id, TipoItemServicio.Repuesto, 2)]));
            Assert.Equal(HttpStatusCode.Conflict, respDuplicado.StatusCode);

            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var prod = await db.Productos.SingleAsync(p => p.Id == esc.ProductoFiltroId);
                Assert.Equal(8, prod.StockActual);
            }

            // Revisión independiente de precio (marca alerta revisada sin modificar catálogo)
            using var respPrecio = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borrador.Id}/items/{borrador.Items[0].Id}/marcar-precio-revisado",
                new MarcarPrecioRevisadoItemRequest("Se revisó factura de compra; se mantendrá en S/ 45 este mes."));
            Assert.Equal(HttpStatusCode.OK, respPrecio.StatusCode);
            var revisado = (await respPrecio.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;
            Assert.True(revisado.Items[0].PrecioRevisado);
            Assert.Equal(0, revisado.ItemsPrecioPendienteRevision);

            // Rechazo de borrador con motivo obligatorio queda cerrado e inmutable
            using var respB2 = await cliTecnicoA.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores",
                new CrearBorradorTrabajoRequest(ObservacionesTecnicas: "Borrador duplicado", EnviarARevision: true));
            var b2 = (await respB2.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;
            using var respRechazar = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{b2.Id}/revisar",
                new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Rechazar, "Ya incluido en el borrador #1"));
            Assert.Equal(HttpStatusCode.OK, respRechazar.StatusCode);

            using var respEditRechazado = await cliTecnicoA.PutAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{b2.Id}",
                new ActualizarBorradorTrabajoRequest(ObservacionesTecnicas: "Intento editar rechazado"));
            Assert.Equal(HttpStatusCode.BadRequest, respEditRechazado.StatusCode);
        }
    }

    // -------------------------------------------------------------------------
    // Correcciones de auditoría final: A-02 (IGV), A-03, A-04, M-02, M-04, M-05
    // -------------------------------------------------------------------------

    [Fact]
    public async Task A03_NoSePuedeEnviarNiEliminarBorradorEnOrdenEntregadaOCancelada()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            using var cliTecnicoA = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico);

            // Crear dos borradores en OS abierta (uno para probar en Entregada y otro en Cancelada)
            using var r1 = await cliTecnicoA.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores",
                new CrearBorradorTrabajoRequest(ObservacionesTecnicas: "Borrador antes de entregar"));
            Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
            var bor1 = (await r1.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;

            // Crear un borrador temporal en OS abierta y confirmar que sí puede eliminarse mientras sigue abierta
            using var rTemp = await cliTecnicoA.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores",
                new CrearBorradorTrabajoRequest(ObservacionesTecnicas: "Temporal"));
            var borTemp = (await rTemp.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;
            using var rDelAbierta = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{borTemp.Id}");
            Assert.Equal(HttpStatusCode.NoContent, rDelAbierta.StatusCode);

            // Pasar OS A a Entregada
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var osA = await db.OrdenesServicio.SingleAsync(o => o.Id == esc.OrdenAId);
                osA.Estado = EstadoOrdenServicio.Entregada;
                osA.FechaSalida = DateTime.UtcNow;
                osA.FechaCierre = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }

            // En OS Entregada: ni enviar ni eliminar están permitidos
            using var rEnvEnt = await cliTecnicoA.PostAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{bor1.Id}/enviar", null);
            using var rDelEnt = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{bor1.Id}");
            Assert.Equal(HttpStatusCode.BadRequest, rEnvEnt.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, rDelEnt.StatusCode);

            // Pasar OS A a Cancelada -> tampoco permite enviar ni eliminar
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var osA = await db.OrdenesServicio.SingleAsync(o => o.Id == esc.OrdenAId);
                osA.Estado = EstadoOrdenServicio.Cancelada;
                await db.SaveChangesAsync();
            }

            using var rEnvCan = await cliTecnicoA.PostAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{bor1.Id}/enviar", null);
            using var rDelCan = await cliTecnicoA.DeleteAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores/{bor1.Id}");
            Assert.Equal(HttpStatusCode.BadRequest, rEnvCan.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, rDelCan.StatusCode);

            // Confirmar que no se generó notificación a Gerencia y el borrador sigue intacto
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var borBd = await db.BorradoresTrabajoOrden.SingleAsync(b => b.Id == bor1.Id);
                Assert.True(borBd.Activo);
                Assert.Equal(EstadoBorradorTrabajo.Borrador, borBd.Estado);
                Assert.False(await db.Notificaciones.AnyAsync(n => n.Tipo == TipoNotificacion.BorradorTecnicoEnviado));
            }
        }
    }

    [Fact]
    public async Task A04_AplicacionConcurrenteDeVariosProductos_OrdenaBloqueosDeterministaYProtegeStock()
    {
        // 1. Verificar orden determinista independiente del orden de entrada
        var idMenor = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var idMayor = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var orden1 = BorradorTrabajoService.OrdenarIdsParaBloqueo([idMayor, idMenor, idMayor]);
        var orden2 = BorradorTrabajoService.OrdenarIdsParaBloqueo([idMenor, idMayor]);
        Assert.Equal([idMenor, idMayor], orden1);
        Assert.Equal(orden1, orden2);

        // 2. Dos aplicaciones concurrentes con productos en orden inverso [A, B] vs [B, A] y stock justo (5 cada uno, cada solicitud pide 3)
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            Guid prodBId;
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var prodA = await db.Productos.SingleAsync(p => p.Id == esc.ProductoFiltroId);
                prodA.StockActual = 5;

                var catId = prodA.CategoriaId;
                var prodB = new Producto
                {
                    Id = Guid.NewGuid(),
                    CategoriaId = catId,
                    Codigo = "BUJ-200",
                    Nombre = "Bujía NGK iridium",
                    Unidad = "UND",
                    PrecioVenta = 30m,
                    PrecioIncluyeIgv = true,
                    Costo = 14m,
                    StockActual = 5,
                    Tipo = TipoProducto.Repuesto,
                    Activo = true
                };
                db.Productos.Add(prodB);
                await db.SaveChangesAsync();
                prodBId = prodB.Id;
            }

            using var cliTecA = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico);
            using var cliTecB = ClientePara(app, esc.TecnicoBId, RolesDefinidos.Tecnico);
            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);

            // Borrador 1 en OS A: pide [ProdA, ProdB]
            var b1 = (await (await cliTecA.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenAId}/borradores",
                new CrearBorradorTrabajoRequest(
                    Items:
                    [
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: esc.ProductoFiltroId, Cantidad: 3m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodBId, Cantidad: 3m),
                    ],
                    EnviarARevision: true))).Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;

            // Borrador 2 en OS B: pide [ProdB, ProdA] (orden inverso)
            var b2 = (await (await cliTecB.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenBId}/borradores",
                new CrearBorradorTrabajoRequest(
                    Items:
                    [
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodBId, Cantidad: 3m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: esc.ProductoFiltroId, Cantidad: 3m),
                    ],
                    EnviarARevision: true))).Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;

            await cliGerencia.PostAsJsonAsync($"/api/borradores-trabajo/{b1.Id}/revisar", new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar));
            await cliGerencia.PostAsJsonAsync($"/api/borradores-trabajo/{b2.Id}/revisar", new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar));

            using var cliGer1 = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);
            using var cliGer2 = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);

            var tarea1 = cliGer1.PostAsJsonAsync(
                $"/api/borradores-trabajo/{b1.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(b1.Items[0].Id, TipoItemServicio.Repuesto, 3, ProductoId: esc.ProductoFiltroId),
                    new ItemAplicarBorradorRequest(b1.Items[1].Id, TipoItemServicio.Repuesto, 3, ProductoId: prodBId),
                ]));

            var tarea2 = cliGer2.PostAsJsonAsync(
                $"/api/borradores-trabajo/{b2.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(b2.Items[0].Id, TipoItemServicio.Repuesto, 3, ProductoId: prodBId),
                    new ItemAplicarBorradorRequest(b2.Items[1].Id, TipoItemServicio.Repuesto, 3, ProductoId: esc.ProductoFiltroId),
                ]));

            var respuestas = await Task.WhenAll(tarea1, tarea2);
            var estados = respuestas.Select(r => r.StatusCode).ToList();

            Assert.Single(estados, s => s == HttpStatusCode.OK);
            Assert.Single(estados, s => s == HttpStatusCode.BadRequest);

            // Stock exacto: ambos productos deben quedar en 2 (5 - 3), nunca negativos ni desincronizados
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var stockA = (await db.Productos.SingleAsync(p => p.Id == esc.ProductoFiltroId)).StockActual;
                var stockB = (await db.Productos.SingleAsync(p => p.Id == prodBId)).StockActual;
                Assert.Equal(2, stockA);
                Assert.Equal(2, stockB);
            }
        }
    }

    [Fact]
    public async Task M04_M05_M02_Y_IGV_HoraPeruSecuenciasConcurrentesLiquidadaYPreciosSinIgv()
    {
        var (app, esc) = await CrearServidorAsync();
        await using (app)
        {
            // M-05: 6 creaciones concurrentes sobre la misma OS producen secuencias únicas 1..6 sin colisión
            var tareasCrear = Enumerable.Range(1, 6).Select(async idx =>
            {
                using var cli = ClientePara(app, esc.TecnicoAId, RolesDefinidos.Tecnico);
                using var resp = await cli.PostAsJsonAsync(
                    $"/api/ordenes-servicio/{esc.OrdenAId}/borradores",
                    new CrearBorradorTrabajoRequest(Titulo: $"Concurrente {idx}", ObservacionesTecnicas: $"Obs {idx}"));
                Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
                return (await resp.Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;
            });

            var creados = await Task.WhenAll(tareasCrear);
            var secuencias = creados.Select(b => b.NumeroSecuencia).OrderBy(n => n).ToList();
            Assert.Equal([1, 2, 3, 4, 5, 6], secuencias);

            // M-04: Borrador enviado el 20/12/2026 a las 22:30 hora Perú (= 21/12/2026 03:30 UTC)
            var borFecha = creados[0];
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var entidad = await db.BorradoresTrabajoOrden.SingleAsync(b => b.Id == borFecha.Id);
                entidad.Estado = EstadoBorradorTrabajo.EnviadoRevision;
                entidad.FechaEnvioRevision = new DateTime(2026, 12, 21, 3, 30, 0, DateTimeKind.Utc);
                await db.SaveChangesAsync();
            }

            using var cliGerencia = ClientePara(app, esc.GerenciaId, RolesDefinidos.GerenciaAdmin);
            var del20 = await cliGerencia.GetFromJsonAsync<List<BorradorTrabajoResumenResponse>>(
                "/api/borradores-trabajo?estado=1&fechaDesde=2026-12-20&fechaHasta=2026-12-20");
            var del21 = await cliGerencia.GetFromJsonAsync<List<BorradorTrabajoResumenResponse>>(
                "/api/borradores-trabajo?estado=1&fechaDesde=2026-12-21&fechaHasta=2026-12-21");

            Assert.Contains(del20!, b => b.Id == borFecha.Id);
            Assert.DoesNotContain(del21!, b => b.Id == borFecha.Id);

            // A-02 Backend: Producto sin IGV (100 + 18% = 118), Servicio exonerado (50) y Mano de obra sin IGV (100 -> 118) vs con IGV (118 -> base 100)
            Guid prodSinIgvId;
            Guid servExoneradoId;
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var catId = (await db.Productos.FirstAsync()).CategoriaId;
                var prodSinIgv = new Producto
                {
                    Id = Guid.NewGuid(),
                    CategoriaId = catId,
                    Codigo = "SIN-IGV",
                    Nombre = "Empaquetadura sin IGV",
                    Unidad = "UND",
                    PrecioVenta = 100m,
                    PrecioIncluyeIgv = false,
                    Costo = 40m,
                    StockActual = 5,
                    Tipo = TipoProducto.Repuesto,
                    Activo = true
                };
                var servExonerado = new Servicio
                {
                    Id = Guid.NewGuid(),
                    Nombre = "Revisión exonerada",
                    PrecioSugerido = 50m,
                    PrecioIncluyeIgv = false,
                    TipoAfectacionIgv = TipoAfectacionIgv.Exonerado,
                    Activo = true
                };
                db.AddRange(prodSinIgv, servExonerado);
                await db.SaveChangesAsync();
                prodSinIgvId = prodSinIgv.Id;
                servExoneradoId = servExonerado.Id;
            }

            using var cliTecB = ClientePara(app, esc.TecnicoBId, RolesDefinidos.Tecnico);
            var borIgv = (await (await cliTecB.PostAsJsonAsync(
                $"/api/ordenes-servicio/{esc.OrdenBId}/borradores",
                new CrearBorradorTrabajoRequest(
                    Items:
                    [
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodSinIgvId, Cantidad: 1m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.ServicioCatalogo, ServicioId: servExoneradoId, Cantidad: 1m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.TrabajoRealizado, Descripcion: "Trabajo sin IGV", Cantidad: 1m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.OtroGasto, Descripcion: "Gasto con IGV", Cantidad: 1m),
                    ],
                    EnviarARevision: true))).Content.ReadFromJsonAsync<BorradorTrabajoDetalleResponse>())!;

            await cliGerencia.PostAsJsonAsync($"/api/borradores-trabajo/{borIgv.Id}/revisar", new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar));

            var respIgv = await cliGerencia.PostAsJsonAsync(
                $"/api/borradores-trabajo/{borIgv.Id}/aplicar-a-orden",
                new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(borIgv.Items[0].Id, TipoItemServicio.Repuesto, 1, ProductoId: prodSinIgvId, PrecioUnitario: 100m),
                    new ItemAplicarBorradorRequest(borIgv.Items[1].Id, TipoItemServicio.Servicio, 1, ServicioId: servExoneradoId, PrecioUnitario: 50m, TipoAfectacionIgv: TipoAfectacionIgv.Exonerado),
                    new ItemAplicarBorradorRequest(borIgv.Items[2].Id, TipoItemServicio.ManoDeObra, 1, Descripcion: "Trabajo sin IGV", PrecioUnitario: 100m, PrecioIncluyeIgv: false, TipoAfectacionIgv: TipoAfectacionIgv.Gravado),
                    new ItemAplicarBorradorRequest(borIgv.Items[3].Id, TipoItemServicio.Terceros, 1, Descripcion: "Gasto con IGV", PrecioUnitario: 118m, PrecioIncluyeIgv: true, TipoAfectacionIgv: TipoAfectacionIgv.Gravado),
                ]));

            Assert.Equal(HttpStatusCode.OK, respIgv.StatusCode);
            var resIgv = (await respIgv.Content.ReadFromJsonAsync<ResultadoAplicarBorradorResponse>())!;
            Assert.Equal(4, resIgv.DetallesGenerados.Count);
            // Repuesto sin IGV: base 100 + IGV 18 = 118
            Assert.Equal(100m, resIgv.DetallesGenerados[0].PrecioUnitario);
            Assert.Equal(18m, resIgv.DetallesGenerados[0].MontoIgv);
            Assert.Equal(118m, resIgv.DetallesGenerados[0].Total);
            // Servicio exonerado: sin IGV = 50
            Assert.Equal(0m, resIgv.DetallesGenerados[1].MontoIgv);
            Assert.Equal(50m, resIgv.DetallesGenerados[1].Total);
            // Mano de obra sin IGV: 100 + 18 = 118
            Assert.Equal(100m, resIgv.DetallesGenerados[2].PrecioUnitario);
            Assert.Equal(118m, resIgv.DetallesGenerados[2].Total);
            // Terceros con IGV: 118 -> base 100, IGV 18, total 118
            Assert.Equal(100m, resIgv.DetallesGenerados[3].PrecioUnitario);
            Assert.Equal(18m, resIgv.DetallesGenerados[3].MontoIgv);
            Assert.Equal(118m, resIgv.DetallesGenerados[3].Total);

            // M-02: Verificar flag OrdenLiquidada cuando existe una venta vigente en la OS
            Assert.False(resIgv.Borrador.OrdenLiquidada);
            using (var scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var cliId = (await db.Clientes.FirstAsync()).Id;
                db.Ventas.Add(new Venta
                {
                    Id = Guid.NewGuid(),
                    ClienteId = cliId,
                    OrdenServicioId = esc.OrdenBId,
                    Estado = EstadoVenta.Confirmada,
                    Total = 404m,
                    Activo = true
                });
                await db.SaveChangesAsync();
            }

            var borLiquidado = await cliGerencia.GetFromJsonAsync<BorradorTrabajoDetalleResponse>($"/api/borradores-trabajo/{borIgv.Id}");
            Assert.True(borLiquidado!.OrdenLiquidada);
        }
    }

    // -------------------------------------------------------------------------
    // Helpers de infraestructura de pruebas
    // -------------------------------------------------------------------------

    private static HttpClient ClientePara(WebApplication app, Guid usuarioId, string rol)
    {
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("X-Test-Id", usuarioId.ToString());
        client.DefaultRequestHeaders.Add("X-Test-Rol", rol);
        return client;
    }

    private static async Task<(WebApplication App, Escenario Escenario)> CrearServidorAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();

        var dbName = Guid.NewGuid().ToString();
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddSingleton<NotificacionesInterceptor>();
        builder.Services.AddDbContext<ApplicationDbContext>((sp, options) => options
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(sp.GetRequiredService<NotificacionesInterceptor>()));

        builder.Services
            .AddIdentityCore<Usuario>(options => SeguridadLogin.ConfigurarBloqueo(options.Lockout))
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();

        builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
        builder.Services.AddScoped<IConfiguracionService, ConfiguracionService>();
        builder.Services.AddScoped<IExportacionExcelService, ExportacionExcelService>();
        builder.Services.AddScoped<IReporteService, ReporteService>();
        builder.Services.AddScoped<IOrdenServicioService, OrdenServicioService>();
        builder.Services.AddScoped<IBorradorTrabajoService, BorradorTrabajoService>();
        builder.Services.AddScoped<IPagoService, PagoService>();

        builder.Services.AddAuthentication(AuthPrueba.Esquema)
            .AddScheme<AuthenticationSchemeOptions, AuthPrueba>(AuthPrueba.Esquema, _ => { });

        builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy(OrdenServicioEndpoints.PoliticaVerOrdenes, policy =>
                policy.Requirements.Add(new PermissionRequirement(PermisosDefinidos.OrdenesVerTodas, PermisosDefinidos.OrdenesVerAsignadas)));
            options.AddPolicy(OrdenServicioEndpoints.PoliticaVerPagosOrden, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.VentasVer, PermisosDefinidos.VentasCrear, PermisosDefinidos.CajaConsultar, PermisosDefinidos.PortalAcceso)));
            options.AddPolicy(OrdenServicioEndpoints.PoliticaAprobacionCliente, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.OrdenesEditar, PermisosDefinidos.PortalAcceso, PermisosDefinidos.VentasCrear)));
            options.AddPolicy(OrdenServicioEndpoints.PoliticaModificarDetalles, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.OrdenesEditar, PermisosDefinidos.OrdenesAgregarItems)));
            options.AddPolicy(BorradorTrabajoEndpoints.PoliticaVerBorradoresOrden, policy =>
                policy.Requirements.Add(new PermissionRequirement(
                    PermisosDefinidos.OrdenesBorradoresCrear, PermisosDefinidos.OrdenesBorradoresVerTodos)));

            foreach (var permiso in PermisosDefinidos.Todos)
            {
                options.AddPolicy(permiso, policy => policy.Requirements.Add(new PermissionRequirement(permiso)));
            }
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapOrdenServicioEndpoints();
        app.MapBorradorTrabajoEndpoints();

        Escenario escenario;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await RolSeeder.SeedAsync(db);
            var roles = await db.Roles.ToDictionaryAsync(r => r.Nombre, r => r.Id);

            Usuario CrearUsuario(string nombre, string email, string rol)
            {
                var u = new Usuario { Id = Guid.NewGuid(), UserName = email, Email = email, NombreCompleto = nombre, Activo = true };
                db.Usuarios.Add(u);
                db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = roles[rol] });
                return u;
            }

            var gerencia = CrearUsuario("Gerente General", "gerencia@borradores.local", RolesDefinidos.GerenciaAdmin);
            var recepcion = CrearUsuario("Asesor Recepción", "recepcion@borradores.local", RolesDefinidos.Recepcion);
            var tecA = CrearUsuario("Técnico A", "teca@borradores.local", RolesDefinidos.Tecnico);
            var tecB = CrearUsuario("Técnico B", "tecb@borradores.local", RolesDefinidos.Tecnico);

            var cliente = new Cliente { Id = Guid.NewGuid(), NombreCompleto = "Mario Vargas", DocumentoIdentidad = "40112233", Activo = true };
            var vehiculo = new Vehiculo { Id = Guid.NewGuid(), ClienteId = cliente.Id, Marca = "Yamaha", Modelo = "R15", Placa = "BOR-101", Activo = true };

            var osA = new OrdenServicio
            {
                Id = Guid.NewGuid(),
                NumeroOrden = "OS-BOR-001",
                ClienteId = cliente.Id,
                VehiculoId = vehiculo.Id,
                TecnicoAsignadoId = tecA.Id,
                Estado = EstadoOrdenServicio.EnProceso,
                FechaIngreso = DateTime.UtcNow.AddHours(-5),
                FechaApertura = DateTime.UtcNow.AddHours(-5),
                SubtotalGravado = 84.75m,
                MontoIgv = 15.25m,
                Total = 100m,
                Activo = true
            };
            var detA = new DetalleServicio
            {
                Id = Guid.NewGuid(),
                OrdenServicioId = osA.Id,
                TipoItem = TipoItemServicio.ManoDeObra,
                Descripcion = "Diagnóstico general",
                Cantidad = 1,
                PrecioUnitario = 84.75m,
                PrecioUnitarioConIgv = 100m,
                TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                SubtotalGravado = 84.75m,
                PorcentajeIgvAplicado = 18m,
                MontoIgv = 15.25m,
                Total = 100m,
                Activo = true
            };
            var osB = new OrdenServicio
            {
                Id = Guid.NewGuid(),
                NumeroOrden = "OS-BOR-002",
                ClienteId = cliente.Id,
                VehiculoId = vehiculo.Id,
                TecnicoAsignadoId = tecB.Id,
                Estado = EstadoOrdenServicio.EnProceso,
                FechaIngreso = DateTime.UtcNow.AddHours(-4),
                FechaApertura = DateTime.UtcNow.AddHours(-4),
                Total = 0m,
                Activo = true
            };

            var cat = new CategoriaProducto { Id = Guid.NewGuid(), Nombre = "Repuestos", Activo = true };
            var prodFiltro = new Producto
            {
                Id = Guid.NewGuid(),
                CategoriaId = cat.Id,
                Codigo = "FLT-100",
                Nombre = "Filtro original Yamaha",
                Unidad = "UND",
                PrecioVenta = 45m,
                PrecioIncluyeIgv = true,
                Costo = 20m,
                StockActual = 10,
                Tipo = TipoProducto.Repuesto,
                Activo = true
            };
            var prodSinStock = new Producto
            {
                Id = Guid.NewGuid(),
                CategoriaId = cat.Id,
                Codigo = "KIT-000",
                Nombre = "Kit arrastre agotado",
                Unidad = "JGO",
                PrecioVenta = 120m,
                PrecioIncluyeIgv = true,
                Costo = 70m,
                StockActual = 1,
                Tipo = TipoProducto.Repuesto,
                Activo = true
            };
            var servicio = new Servicio
            {
                Id = Guid.NewGuid(),
                Nombre = "Afinamiento completo",
                PrecioSugerido = 80m,
                PrecioIncluyeIgv = true,
                TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                Activo = true
            };

            db.AddRange(cliente, vehiculo, osA, detA, osB, cat, prodFiltro, prodSinStock, servicio);
            await db.SaveChangesAsync();

            escenario = new Escenario(
                gerencia.Id, recepcion.Id, tecA.Id, tecB.Id,
                osA.Id, osB.Id, detA.Id, prodFiltro.Id, prodSinStock.Id, servicio.Id);
        }

        await app.StartAsync();
        return (app, escenario);
    }

    private sealed class AuthPrueba(
        IOptionsMonitor<AuthenticationSchemeOptions> opciones, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(opciones, logger, encoder)
    {
        public const string Esquema = "BorradoresPrueba";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identidad = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, Request.Headers["X-Test-Id"].ToString()),
                    new Claim(ClaimTypes.Role, Request.Headers["X-Test-Rol"].ToString()),
                ],
                Esquema);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identidad), Esquema)));
        }
    }
}

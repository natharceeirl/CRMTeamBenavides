using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Features.BorradoresTrabajo;

public enum AccionRevisionBorrador
{
    Aprobar = 0,
    Observar = 1,
    Rechazar = 2
}

public record ItemBorradorTrabajoRequest(
    TipoConceptoBorrador TipoConcepto,
    string? Descripcion = null,
    decimal Cantidad = 1m,
    string? UnidadMedida = null,
    Guid? ProductoId = null,
    Guid? ServicioId = null,
    string? Observaciones = null,
    bool RequiereRevisionPrecio = false,
    decimal? PrecioActualReferencia = null,
    decimal? PrecioSugerido = null,
    string? MotivoRevisionPrecio = null);

public record CrearBorradorTrabajoRequest(
    string? Titulo = null,
    string? ObservacionesTecnicas = null,
    List<ItemBorradorTrabajoRequest>? Items = null,
    bool EnviarARevision = false);

public record ActualizarBorradorTrabajoRequest(
    string? Titulo = null,
    string? ObservacionesTecnicas = null,
    List<ItemBorradorTrabajoRequest>? Items = null,
    bool EnviarARevision = false);

public record RevisarBorradorTrabajoRequest(
    AccionRevisionBorrador Accion,
    string? Motivo = null);

public record ItemAplicarBorradorRequest(
    Guid ItemBorradorId,
    TipoItemServicio TipoItem,
    int Cantidad = 1,
    Guid? ProductoId = null,
    Guid? ServicioId = null,
    string? Descripcion = null,
    decimal? PrecioUnitario = null,
    bool? PrecioIncluyeIgv = null,
    TipoAfectacionIgv? TipoAfectacionIgv = null);

public record AplicarBorradorAOrdenRequest(
    List<ItemAplicarBorradorRequest> Items,
    string? Observaciones = null);

public record MarcarPrecioRevisadoItemRequest(
    string? Observacion = null);

public record ItemBorradorTrabajoResponse(
    Guid Id,
    int Orden,
    TipoConceptoBorrador TipoConcepto,
    string TipoConceptoNombre,
    Guid? ProductoId,
    string? ProductoCodigo,
    string? ProductoNombre,
    int? ProductoStockActual,
    decimal? ProductoPrecioListaSoles,
    bool? ProductoPrecioIncluyeIgv,
    Guid? ServicioId,
    string? ServicioNombre,
    decimal? ServicioPrecioSugerido,
    bool? ServicioPrecioIncluyeIgv,
    TipoAfectacionIgv? ServicioTipoAfectacionIgv,
    string Descripcion,
    decimal Cantidad,
    string UnidadMedida,
    string? Observaciones,
    bool RequiereRevisionPrecio,
    decimal? PrecioActualReferencia,
    decimal? PrecioSugerido,
    string? MotivoRevisionPrecio,
    bool PrecioRevisado,
    Guid? PrecioRevisadoPorId,
    string? PrecioRevisadoPorNombre,
    DateTime? FechaPrecioRevisado,
    string? ObservacionRevisionPrecio,
    EstadoAplicacionItemBorrador EstadoAplicacion,
    string EstadoAplicacionNombre,
    Guid? DetalleServicioGeneradoId,
    Guid? AplicadoPorId,
    string? AplicadoPorNombre,
    DateTime? FechaAplicacion);

public record HistorialBorradorTrabajoResponse(
    Guid Id,
    string Accion,
    EstadoBorradorTrabajo? EstadoAnterior,
    string? EstadoAnteriorNombre,
    EstadoBorradorTrabajo EstadoNuevo,
    string EstadoNuevoNombre,
    Guid? UsuarioId,
    string? UsuarioNombre,
    DateTime Fecha,
    string? Observaciones);

public record BorradorTrabajoResumenResponse(
    Guid Id,
    Guid OrdenServicioId,
    string? NumeroOrden,
    EstadoOrdenServicio EstadoOrden,
    string EstadoOrdenNombre,
    string ClienteNombre,
    string VehiculoResumen,
    Guid TecnicoAutorId,
    string TecnicoAutorNombre,
    int NumeroSecuencia,
    string? Titulo,
    string? ObservacionesTecnicas,
    EstadoBorradorTrabajo Estado,
    string EstadoNombre,
    DateTime FechaCreacion,
    DateTime? FechaModificacion,
    DateTime? FechaEnvioRevision,
    DateTime? FechaRevision,
    Guid? UsuarioRevisorId,
    string? UsuarioRevisorNombre,
    string? MotivoRevision,
    int TotalItems,
    int ItemsConAlertaPrecio,
    int ItemsPrecioPendienteRevision,
    int ItemsAplicados,
    int ItemsPendientesAplicar,
    bool OrdenLiquidada = false);

public record BorradorTrabajoDetalleResponse(
    Guid Id,
    Guid OrdenServicioId,
    string? NumeroOrden,
    EstadoOrdenServicio EstadoOrden,
    string EstadoOrdenNombre,
    string ClienteNombre,
    string VehiculoResumen,
    Guid TecnicoAutorId,
    string TecnicoAutorNombre,
    int NumeroSecuencia,
    string? Titulo,
    string? ObservacionesTecnicas,
    EstadoBorradorTrabajo Estado,
    string EstadoNombre,
    DateTime FechaCreacion,
    DateTime? FechaModificacion,
    DateTime? FechaEnvioRevision,
    DateTime? FechaRevision,
    Guid? UsuarioRevisorId,
    string? UsuarioRevisorNombre,
    string? MotivoRevision,
    int TotalItems,
    int ItemsConAlertaPrecio,
    int ItemsPrecioPendienteRevision,
    int ItemsAplicados,
    int ItemsPendientesAplicar,
    List<ItemBorradorTrabajoResponse> Items,
    List<HistorialBorradorTrabajoResponse> Historial,
    bool OrdenLiquidada = false);

public record ResultadoAplicarBorradorResponse(
    BorradorTrabajoDetalleResponse Borrador,
    List<DetalleServicioResponse> DetallesGenerados,
    int CantidadAplicadosAhora,
    int CantidadPendientesRestantes);

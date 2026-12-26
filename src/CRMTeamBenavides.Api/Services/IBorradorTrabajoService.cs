using CRMTeamBenavides.Api.Features.BorradoresTrabajo;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services;

public interface IBorradorTrabajoService
{
    Task<ServiceResult<List<BorradorTrabajoDetalleResponse>>> ListarPorOrdenAsync(
        Guid ordenServicioId,
        Guid? soloAutorId = null,
        CancellationToken ct = default);

    Task<List<BorradorTrabajoResumenResponse>> ListarBandejaAsync(
        EstadoBorradorTrabajo? estado = null,
        Guid? ordenServicioId = null,
        Guid? tecnicoId = null,
        bool? soloConAlertaPrecio = null,
        string? busqueda = null,
        DateTime? fechaDesde = null,
        DateTime? fechaHasta = null,
        CancellationToken ct = default);

    Task<ServiceResult<BorradorTrabajoDetalleResponse>> ObtenerPorIdAsync(
        Guid borradorId,
        Guid? soloAutorId = null,
        CancellationToken ct = default);

    Task<ServiceResult<BorradorTrabajoDetalleResponse>> CrearAsync(
        Guid ordenServicioId,
        CrearBorradorTrabajoRequest request,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default);

    Task<ServiceResult<BorradorTrabajoDetalleResponse>> ActualizarAsync(
        Guid ordenServicioId,
        Guid borradorId,
        ActualizarBorradorTrabajoRequest request,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default);

    Task<ServiceResult<bool>> EliminarAsync(
        Guid ordenServicioId,
        Guid borradorId,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default);

    Task<ServiceResult<BorradorTrabajoDetalleResponse>> EnviarARevisionAsync(
        Guid ordenServicioId,
        Guid borradorId,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default);

    Task<ServiceResult<BorradorTrabajoDetalleResponse>> RevisarAsync(
        Guid borradorId,
        RevisarBorradorTrabajoRequest request,
        Guid revisorId,
        CancellationToken ct = default);

    Task<ServiceResult<ResultadoAplicarBorradorResponse>> AplicarAOrdenAsync(
        Guid borradorId,
        AplicarBorradorAOrdenRequest request,
        Guid usuarioId,
        bool puedeModificarPrecios,
        CancellationToken ct = default);

    Task<ServiceResult<BorradorTrabajoDetalleResponse>> MarcarPrecioRevisadoAsync(
        Guid borradorId,
        Guid itemId,
        MarcarPrecioRevisadoItemRequest request,
        Guid usuarioId,
        CancellationToken ct = default);
}

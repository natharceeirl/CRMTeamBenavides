using CRMTeamBenavides.Api.Features.Portal;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services;

public interface IPortalService
{
    Task<ServiceResult<PortalResumenResponse>> GetResumenAsync(Guid clienteId);
    Task<ServiceResult<List<PortalComprobanteResponse>>> GetComprobantesAsync(Guid clienteId);
    Task<Comprobante?> ObtenerComprobanteElectronicoAsync(Guid clienteId, Guid comprobanteId, CancellationToken ct = default);
    Task<ServiceResult<List<AtencionServicioUnidadResponse>>> GetHistorialServicioUnidadAsync(Guid vehiculoId, Guid? soloClienteId = null);
}

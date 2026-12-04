using System.Security.Claims;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Facturacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;

namespace CRMTeamBenavides.Api.Features.Portal;

public static class PortalEndpoints
{
    public static void MapPortalEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/portal").RequireAuthorization();

        // -------------------------------------------------------------------
        // Resumen Ejecutivo del Portal
        // -------------------------------------------------------------------
        group.MapGet("/resumen", async (
            ClaimsPrincipal user,
            IPortalService portalService,
            ApplicationDbContext dbContext) =>
        {
            var isolation = await UserIsolationHelper.ResolverContextoAsync(user, dbContext);
            if (isolation.DebeDenegarAcceso || !isolation.ClienteId.HasValue)
            {
                return Results.Json(new { error = "Usuario sin cuenta de cliente activa asociada." }, statusCode: StatusCodes.Status403Forbidden);
            }

            var result = await portalService.GetResumenAsync(isolation.ClienteId.Value);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.PortalAcceso)
        .WithName("GetPortalResumen");

        // -------------------------------------------------------------------
        // Comprobantes Consolidados del Cliente
        // -------------------------------------------------------------------
        group.MapGet("/comprobantes", async (
            ClaimsPrincipal user,
            IPortalService portalService,
            ApplicationDbContext dbContext) =>
        {
            var isolation = await UserIsolationHelper.ResolverContextoAsync(user, dbContext);
            if (isolation.DebeDenegarAcceso || !isolation.ClienteId.HasValue)
            {
                return Results.Json(new { error = "Usuario sin cuenta de cliente activa asociada." }, statusCode: StatusCodes.Status403Forbidden);
            }

            var result = await portalService.GetComprobantesAsync(isolation.ClienteId.Value);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.PortalAcceso)
        .WithName("GetPortalComprobantes");

        group.MapGet("/comprobantes/{id:guid}/{formato}", ObtenerArchivoComprobanteAsync)
            .RequireAuthorization(PermisosDefinidos.PortalAcceso)
            .WithName("ObtenerArchivoComprobantePortal");
    }

    private static async Task<IResult> ObtenerArchivoComprobanteAsync(
        Guid id, string formato, HttpContext http, IPortalService portalService,
        ApplicationDbContext dbContext, ArchivosDistribucionComprobante archivos, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var acceso = await UserIsolationHelper.ResolverContextoAsync(http.User, dbContext, ct);
        if (acceso.DebeDenegarAcceso || acceso.ClienteId is not { } clienteId)
        {
            return Results.Forbid();
        }

        var comprobante = await portalService.ObtenerComprobanteElectronicoAsync(clienteId, id, ct);
        if (comprobante is null)
        {
            return Results.NotFound();
        }

        switch (formato)
        {
            case "xml":
                return FacturacionEndpoints.ResponderArchivo(http.Response, await archivos.LeerXmlAsync(comprobante, ct));
            case "cdr":
                return FacturacionEndpoints.ResponderArchivo(http.Response, await archivos.LeerCdrAsync(comprobante, ct));
            case "representacion" when comprobante.Tipo is "Factura" or "Boleta":
                var xml = await archivos.LeerXmlAsync(comprobante, ct);
                return xml is null ? Results.NotFound() : FacturacionEndpoints.ResponderRepresentacion(
                    xml.Contenido, comprobante.Estado, comprobante.EstadoSunat);
            default:
                return Results.NotFound();
        }
    }
}

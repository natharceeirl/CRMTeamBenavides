using System.Security.Claims;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;

namespace CRMTeamBenavides.Api.Features.Facturacion;

/// <summary>
/// Emisión electrónica manual mientras no exista la cola (Paso 4): solo Gerencia, que tiene
/// <c>configuracion.editar</c>. Con <c>Facturacion:Modo=Mock</c> no sale nada a SUNAT.
/// </summary>
public static class FacturacionEndpoints
{
    public static void MapFacturacionEndpoints(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/api/comprobantes")
            .WithTags("Facturación electrónica");

        grupo.MapPost("/{id:guid}/emitir", async (Guid id, ClaimsPrincipal usuario, IEmisionElectronicaService servicio, CancellationToken ct) =>
        {
            var resultado = await servicio.EmitirAsync(id, UsuarioId(usuario), ct);
            return resultado.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(resultado.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = resultado.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.ConfiguracionEditar)
        .WithName("EmitirComprobanteElectronico");

        app.MapGet("/api/facturacion/pendientes", async (ApplicationDbContext context, CancellationToken ct) =>
                Results.Ok(await SeguimientoFacturacion.ListarAsync(context, ct)))
            .WithTags("Facturación electrónica")
            .RequireAuthorization(PermisosDefinidos.ConfiguracionEditar)
            .WithName("ListarPendientesSunat");
    }

    private static Guid? UsuarioId(ClaimsPrincipal usuario)
    {
        var id = usuario.FindFirstValue(ClaimTypes.NameIdentifier) ?? usuario.FindFirstValue("sub");
        return Guid.TryParse(id, out var valor) ? valor : null;
    }
}

using System.Security.Claims;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Authorization;

namespace CRMTeamBenavides.Api.Features.BorradoresTrabajo;

public static class BorradorTrabajoEndpoints
{
    public const string PoliticaVerBorradoresOrden = "PoliticaVerBorradoresOrden";

    public static void MapBorradorTrabajoEndpoints(this IEndpointRouteBuilder app)
    {
        // --- Borradores vinculados a una Orden de Servicio ---
        var groupOrden = app.MapGroup("/api/ordenes-servicio/{ordenId:guid}/borradores")
            .RequireAuthorization();

        groupOrden.MapGet("/", async (
            Guid ordenId,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var veTodos = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.OrdenesBorradoresVerTodos)).Succeeded;
            var soloAutorId = veTodos ? null : usuarioId;

            var result = await service.ListarPorOrdenAsync(ordenId, soloAutorId, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PoliticaVerBorradoresOrden)
        .WithName("GetBorradoresOrdenServicio");

        groupOrden.MapPost("/", async (
            Guid ordenId,
            CrearBorradorTrabajoRequest request,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var veTodos = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.OrdenesBorradoresVerTodos)).Succeeded;
            var result = await service.CrearAsync(ordenId, request, usuarioId.Value, soloOrdenAsignada: !veTodos, ct);
            return result.Status == ServiceResultStatus.Success
                ? Results.Created($"/api/borradores-trabajo/{result.Data!.Id}", result.Data)
                : MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresCrear)
        .WithName("CrearBorradorTrabajoOrden");

        groupOrden.MapPut("/{borradorId:guid}", async (
            Guid ordenId,
            Guid borradorId,
            ActualizarBorradorTrabajoRequest request,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var veTodos = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.OrdenesBorradoresVerTodos)).Succeeded;
            var result = await service.ActualizarAsync(ordenId, borradorId, request, usuarioId.Value, soloOrdenAsignada: !veTodos, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresCrear)
        .WithName("ActualizarBorradorTrabajoOrden");

        groupOrden.MapDelete("/{borradorId:guid}", async (
            Guid ordenId,
            Guid borradorId,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var veTodos = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.OrdenesBorradoresVerTodos)).Succeeded;
            var result = await service.EliminarAsync(ordenId, borradorId, usuarioId.Value, soloOrdenAsignada: !veTodos, ct);
            return result.Status == ServiceResultStatus.Success
                ? Results.NoContent()
                : MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresCrear)
        .WithName("EliminarBorradorTrabajoOrden");

        groupOrden.MapPost("/{borradorId:guid}/enviar", async (
            Guid ordenId,
            Guid borradorId,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var veTodos = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.OrdenesBorradoresVerTodos)).Succeeded;
            var result = await service.EnviarARevisionAsync(ordenId, borradorId, usuarioId.Value, soloOrdenAsignada: !veTodos, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresCrear)
        .WithName("EnviarBorradorTrabajoRevision");

        // --- Bandeja global y acciones de Gerencia/Admin ---
        var groupGlobal = app.MapGroup("/api/borradores-trabajo")
            .RequireAuthorization();

        groupGlobal.MapGet("/", async (
            EstadoBorradorTrabajo? estado,
            Guid? ordenServicioId,
            Guid? tecnicoId,
            bool? soloConAlertaPrecio,
            string? busqueda,
            DateTime? fechaDesde,
            DateTime? fechaHasta,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var lista = await service.ListarBandejaAsync(
                estado, ordenServicioId, tecnicoId, soloConAlertaPrecio, busqueda, fechaDesde, fechaHasta, ct);
            return Results.Ok(lista);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresVerTodos)
        .WithName("GetBorradoresTrabajoBandeja");

        groupGlobal.MapGet("/{borradorId:guid}", async (
            Guid borradorId,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var veTodos = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.OrdenesBorradoresVerTodos)).Succeeded;
            var soloAutorId = veTodos ? null : usuarioId;
            var result = await service.ObtenerPorIdAsync(borradorId, soloAutorId, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PoliticaVerBorradoresOrden)
        .WithName("GetBorradorTrabajoById");

        groupGlobal.MapPost("/{borradorId:guid}/revisar", async (
            Guid borradorId,
            RevisarBorradorTrabajoRequest request,
            ClaimsPrincipal user,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var result = await service.RevisarAsync(borradorId, request, usuarioId.Value, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresRevisar)
        .WithName("RevisarBorradorTrabajo");

        groupGlobal.MapPost("/{borradorId:guid}/aplicar-a-orden", async (
            Guid borradorId,
            AplicarBorradorAOrdenRequest request,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var puedeModificarPrecios = (await autorizacion.AuthorizeAsync(user, PermisosDefinidos.PreciosModificar)).Succeeded;
            var result = await service.AplicarAOrdenAsync(borradorId, request, usuarioId.Value, puedeModificarPrecios, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresAplicar)
        .WithName("AplicarBorradorTrabajoAOrden");

        groupGlobal.MapPost("/{borradorId:guid}/items/{itemId:guid}/marcar-precio-revisado", async (
            Guid borradorId,
            Guid itemId,
            MarcarPrecioRevisadoItemRequest request,
            ClaimsPrincipal user,
            IBorradorTrabajoService service,
            CancellationToken ct) =>
        {
            var usuarioId = UserIsolationHelper.ObtenerUsuarioId(user);
            if (!usuarioId.HasValue) return Results.Unauthorized();

            var result = await service.MarcarPrecioRevisadoAsync(borradorId, itemId, request, usuarioId.Value, ct);
            return MapResultado(result);
        })
        .RequireAuthorization(PermisosDefinidos.OrdenesBorradoresRevisar)
        .WithName("MarcarPrecioRevisadoItemBorrador");
    }

    private static IResult MapResultado<T>(ServiceResult<T> result) => result.Status switch
    {
        ServiceResultStatus.Success => Results.Ok(result.Data),
        ServiceResultStatus.NotFound => Results.NotFound(new { error = result.Error }),
        ServiceResultStatus.Forbidden => Results.Json(new { error = result.Error }, statusCode: StatusCodes.Status403Forbidden),
        ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
        ServiceResultStatus.Conflict => Results.Conflict(new { error = result.Error }),
        _ => Results.Problem(result.Error)
    };
}

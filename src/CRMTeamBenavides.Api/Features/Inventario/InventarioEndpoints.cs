using System.Security.Claims;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Authorization;

namespace CRMTeamBenavides.Api.Features.Inventario;

public static class InventarioEndpoints
{
    public const string PoliticaVerCostos = "PoliticaVerCostos";

    public static void MapInventarioEndpoints(this IEndpointRouteBuilder app)
    {
        // --- Endpoints de Productos y operaciones sobre productos ---
        var groupProductos = app.MapGroup("/api/productos").RequireAuthorization();

        groupProductos.MapGet("/", async (
            Guid? categoriaId,
            string? busqueda,
            bool? bajoStock,
            string? marca,
            TipoProducto? tipo,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IInventarioService service) =>
        {
            var incluirCostos = (await autorizacion.AuthorizeAsync(user, PoliticaVerCostos)).Succeeded;
            var productos = await service.GetAllProductosAsync(categoriaId, busqueda, bajoStock, marca, tipo, incluirCostos);
            return Results.Ok(productos);
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetProductos");

        groupProductos.MapGet("/marcas", async (IInventarioService service) =>
        {
            var marcas = await service.ObtenerMarcasAsync();
            return Results.Ok(marcas);
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetMarcasProductos");

        groupProductos.MapPost("/{id:guid}/foto", async (
            Guid id,
            ActualizarFotoProductoRequest request,
            IInventarioService service) =>
        {
            var result = await service.ActualizarFotoAsync(id, request.FotoUrl);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioEditar)
        .WithName("ActualizarFotoProducto");

        groupProductos.MapGet("/{id:guid}", async (
            Guid id,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IInventarioService service) =>
        {
            var incluirCostos = (await autorizacion.AuthorizeAsync(user, PoliticaVerCostos)).Succeeded;
            var result = await service.GetProductoByIdAsync(id, incluirCostos);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetProductoById");

        groupProductos.MapPost("/", async (CreateProductoRequest request, IInventarioService service) =>
        {
            var result = await service.CreateProductoAsync(request);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Created($"/api/productos/{result.Data!.Id}", result.Data),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioCrear)
        .WithName("CreateProducto");

        groupProductos.MapPost("/alta-rapida", async (AltaRapidaProductoRequest request, IInventarioService service) =>
        {
            var result = await service.AltaRapidaProductoAsync(request);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Created($"/api/productos/{result.Data!.Id}", result.Data),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioCrear)
        .WithName("AltaRapidaProducto");

        groupProductos.MapPut("/{id:guid}", async (Guid id, UpdateProductoRequest request, IInventarioService service) =>
        {
            var result = await service.UpdateProductoAsync(id, request);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioEditar)
        .WithName("UpdateProducto");

        groupProductos.MapDelete("/{id:guid}", async (Guid id, IInventarioService service) =>
        {
            var result = await service.DeleteProductoAsync(id);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.NoContent(),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { mensaje = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioEliminar)
        .WithName("DeleteProducto");

        groupProductos.MapPost("/{id:guid}/entradas", async (Guid id, RegistrarEntradaRequest request, IInventarioService service) =>
        {
            var result = await service.RegistrarEntradaAsync(id, request);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioAjustar)
        .WithName("RegistrarEntradaInventario");

        groupProductos.MapPost("/{id:guid}/salidas", async (Guid id, RegistrarSalidaRequest request, IInventarioService service) =>
        {
            var result = await service.RegistrarSalidaAsync(id, request);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioAjustar)
        .WithName("RegistrarSalidaInventario");

        groupProductos.MapPost("/{id:guid}/ajustes", async (
            Guid id,
            RegistrarAjusteRequest request,
            ClaimsPrincipal user,
            IInventarioService service) =>
        {
            var usuarioId = ObtenerUsuarioId(user);
            var result = await service.RegistrarAjusteAsync(id, request, usuarioId);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = result.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioAjustar)
        .WithName("RegistrarAjusteInventario");

        groupProductos.MapGet("/{id:guid}/movimientos", async (
            Guid id,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IInventarioService service) =>
        {
            var incluirCostos = (await autorizacion.AuthorizeAsync(user, PoliticaVerCostos)).Succeeded;
            var result = await service.GetMovimientosByProductoAsync(id, incluirCostos);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetMovimientosByProducto");

        // --- Endpoints globales de Inventario ---
        var groupInventario = app.MapGroup("/api/inventario").RequireAuthorization();

        groupInventario.MapGet("/movimientos", async (
            Guid? productoId,
            TipoMovimientoInventario? tipo,
            DateTime? fechaDesde,
            DateTime? fechaHasta,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IInventarioService service) =>
        {
            var incluirCostos = (await autorizacion.AuthorizeAsync(user, PoliticaVerCostos)).Succeeded;
            var movimientos = await service.GetAllMovimientosAsync(productoId, tipo, fechaDesde, fechaHasta, incluirCostos);
            return Results.Ok(movimientos);
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetMovimientosInventario");

        groupInventario.MapGet("/productos", async (
            Guid? categoriaId,
            string? busqueda,
            bool? bajoStock,
            string? marca,
            ClaimsPrincipal user,
            IAuthorizationService autorizacion,
            IInventarioService service) =>
        {
            var incluirCostos = (await autorizacion.AuthorizeAsync(user, PoliticaVerCostos)).Succeeded;
            var productos = await service.GetAllProductosAsync(categoriaId, busqueda, bajoStock, marca, incluirCostos: incluirCostos);
            return Results.Ok(productos);
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetInventarioProductos");

        groupInventario.MapGet("/productos/marcas", async (IInventarioService service) =>
        {
            var marcas = await service.ObtenerMarcasAsync();
            return Results.Ok(marcas);
        })
        .RequireAuthorization(PermisosDefinidos.InventarioVer)
        .WithName("GetInventarioMarcas");

        groupInventario.MapPost("/productos/{id:guid}/foto", async (
            Guid id,
            ActualizarFotoProductoRequest request,
            IInventarioService service) =>
        {
            var result = await service.ActualizarFotoAsync(id, request.FotoUrl);
            return result.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(result.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.InventarioEditar)
        .WithName("ActualizarInventarioFotoProducto");
    }

    private static Guid? ObtenerUsuarioId(ClaimsPrincipal user)
    {
        var idStr = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue("sub")
            ?? user.FindFirstValue("uid");

        return Guid.TryParse(idStr, out var id) ? id : null;
    }
}

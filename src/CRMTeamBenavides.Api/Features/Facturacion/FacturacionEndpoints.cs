using System.Security.Claims;
using System.Xml;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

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

        grupo.MapGet("/{id:guid}/xml", async (Guid id, ApplicationDbContext context, IAlmacenamientoComprobantes almacenamiento, CancellationToken ct) =>
        {
            var comprobante = await context.Comprobantes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.Activo, ct);
            if (comprobante is null || string.IsNullOrEmpty(comprobante.XmlRutaRelativa))
            {
                return Results.NotFound();
            }

            var bytes = await almacenamiento.LeerAsync(comprobante.XmlRutaRelativa, ct);
            return bytes is null
                ? Results.NotFound()
                : Results.File(bytes, "application/xml", fileDownloadName: Path.GetFileName(comprobante.XmlRutaRelativa));
        })
        .RequireAuthorization(PermisosDefinidos.ConfiguracionEditar)
        .WithName("DescargarXmlComprobante");

        grupo.MapGet("/{id:guid}/cdr", async (Guid id, ApplicationDbContext context, IAlmacenamientoComprobantes almacenamiento, CancellationToken ct) =>
        {
            var comprobante = await context.Comprobantes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.Activo, ct);
            if (comprobante is null || string.IsNullOrEmpty(comprobante.CdrRutaRelativa))
            {
                return Results.NotFound();
            }

            var bytes = await almacenamiento.LeerAsync(comprobante.CdrRutaRelativa, ct);
            return bytes is null
                ? Results.NotFound()
                : Results.File(bytes, "application/zip", fileDownloadName: Path.GetFileName(comprobante.CdrRutaRelativa));
        })
        .RequireAuthorization(PermisosDefinidos.ConfiguracionEditar)
        .WithName("DescargarCdrComprobante");

        // Paso 5: emitir una nota de crédito/débito sobre el comprobante {id}. Solo Gerencia (ventas.anular).
        grupo.MapPost("/{id:guid}/notas", async (Guid id, EmitirNotaRequest request, ClaimsPrincipal usuario, INotaElectronicaService servicio, CancellationToken ct) =>
        {
            var resultado = await servicio.EmitirNotaAsync(id, request, UsuarioId(usuario), ct);
            return resultado.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(resultado.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = resultado.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.VentasAnular)
        .WithName("EmitirNotaElectronica");

        // Paso 5: comunicación de baja del comprobante {id} (solo facturas, dentro de 7 días). Solo Gerencia.
        grupo.MapPost("/{id:guid}/baja", async (Guid id, ComunicacionBajaRequest request, ClaimsPrincipal usuario, IComunicacionBajaService servicio, CancellationToken ct) =>
        {
            var resultado = await servicio.DarDeBajaAsync(id, request.Motivo, UsuarioId(usuario), ct);
            return resultado.Status switch
            {
                ServiceResultStatus.Success => Results.Ok(resultado.Data),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = resultado.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.VentasAnular)
        .WithName("ComunicacionBajaComprobante");

        // Descarta un comprobante que nunca salió a SUNAT (NoEnviado) para poder registrar el correcto. Solo Gerencia (ventas.anular).
        grupo.MapPost("/{id:guid}/descartar", async (Guid id, ClaimsPrincipal usuario, IVentaService servicio, CancellationToken ct) =>
        {
            var resultado = await servicio.DescartarComprobanteAsync(id, UsuarioId(usuario));
            return resultado.Status switch
            {
                ServiceResultStatus.Success => Results.NoContent(),
                ServiceResultStatus.NotFound => Results.NotFound(),
                ServiceResultStatus.ValidationError => Results.BadRequest(new { error = resultado.Error }),
                _ => Results.Problem()
            };
        })
        .RequireAuthorization(PermisosDefinidos.VentasAnular)
        .WithName("DescartarComprobante");

        app.MapGet("/api/facturacion/pendientes", async (ApplicationDbContext context, CancellationToken ct) =>
                Results.Ok(await SeguimientoFacturacion.ListarAsync(context, ct)))
            .WithTags("Facturación electrónica")
            .RequireAuthorization(PermisosDefinidos.ConfiguracionEditar)
            .WithName("ListarPendientesSunat");

        app.MapGet("/api/facturacion/detraccion-config", async (ApplicationDbContext context, CancellationToken ct) =>
        {
            var emisor = await context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo, ct);
            return Results.Ok(new DetraccionConfigResponse(
                emisor?.CuentaDetracciones,
                emisor?.MedioPagoDetraccionCodigo ?? CatalogosSunat.DetraccionMedioPagoDefecto,
                CatalogosSunat.DetraccionPorcentajeDefecto,
                CatalogosSunat.DetraccionCodigoBienServicioDefecto,
                CatalogosSunat.DetraccionesHabilitadas));
        })
        .WithTags("Facturación electrónica")
        .RequireAuthorization(PermisosDefinidos.VentasCrear)
        .WithName("ObtenerDetraccionConfig");

        app.MapGet("/api/ventas/{id:guid}/comprobante/representacion", async (
            Guid id, ClaimsPrincipal usuario, ApplicationDbContext context,
            IAlmacenamientoComprobantes almacenamiento, CancellationToken ct) =>
        {
            var acceso = await UserIsolationHelper.ResolverContextoAsync(usuario, context, ct);
            if (!acceso.EsStaff)
            {
                return Results.Forbid();
            }

            var comprobante = await context.Comprobantes.AsNoTracking()
                .Where(c => c.Activo && c.VentaId == id && c.Venta != null && c.Venta.Activo)
                .Select(c => new { c.Estado, c.EstadoSunat, c.XmlRutaRelativa, c.XmlHashSha256 })
                .SingleOrDefaultAsync(ct);
            if (comprobante is null)
            {
                return Results.NotFound();
            }
            if (string.IsNullOrEmpty(comprobante.XmlRutaRelativa))
            {
                return comprobante.EstadoSunat == EstadoSunat.NoEnviado ? Results.NoContent() : Results.NotFound();
            }

            var xml = await almacenamiento.LeerAsync(comprobante.XmlRutaRelativa, ct);
            if (xml is null || !string.Equals(AlmacenamientoComprobantesLocal.Sha256(xml),
                    comprobante.XmlHashSha256, StringComparison.OrdinalIgnoreCase))
            {
                return Results.Problem("El XML firmado no está disponible o su integridad no coincide.");
            }

            var estado = comprobante.Estado == "Anulado" ? "ANULADO" : comprobante.EstadoSunat switch
            {
                EstadoSunat.Rechazado => "RECHAZADO POR SUNAT",
                EstadoSunat.DadoDeBaja => "DADO DE BAJA",
                _ => null
            };
            try
            {
                return Results.Ok(RepresentacionFiscal.Leer(xml, estado));
            }
            catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException or OverflowException)
            {
                return Results.Problem("No se pudo leer la representación fiscal del XML firmado.");
            }
        })
        .WithTags("Facturación electrónica")
        .RequireAuthorization(PermisosDefinidos.VentasVer)
        .WithName("ObtenerRepresentacionFiscal");
    }

    private static Guid? UsuarioId(ClaimsPrincipal usuario)
    {
        var id = usuario.FindFirstValue(ClaimTypes.NameIdentifier) ?? usuario.FindFirstValue("sub");
        return Guid.TryParse(id, out var valor) ? valor : null;
    }
}

/// <summary>Cuerpo de la comunicación de baja: el motivo que va en <c>sac:VoidReasonDescription</c>.</summary>
public sealed record ComunicacionBajaRequest(string Motivo);

/// <summary>Datos de detracción del emisor para registrar un comprobante.</summary>
public sealed record DetraccionConfigResponse(
    string? CuentaBanco, string MedioPagoCodigo, decimal Porcentaje, string CodigoBienServicio,
    IReadOnlyList<CatalogosSunat.BienServicioDetraccion> CodigosHabilitados);

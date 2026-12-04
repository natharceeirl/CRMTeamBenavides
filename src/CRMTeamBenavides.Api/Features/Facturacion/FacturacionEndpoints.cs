using System.Security.Claims;
using System.Xml;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Features.Facturacion;

/// <summary>
/// Emisión electrónica manual mientras no exista la cola (Paso 4): solo Gerencia, que tiene
/// <c>configuracion.editar</c>. Con <c>Facturacion:Modo=Mock</c> no sale nada a SUNAT.
/// </summary>
public static class FacturacionEndpoints
{
    public const string PoliticaDistribuirComprobantes = "DistribuirComprobantes";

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

        grupo.MapGet("/{id:guid}/xml", (Guid id, HttpContext http, ApplicationDbContext context,
            ArchivosDistribucionComprobante archivos, IAuthorizationService autorizacion, CancellationToken ct) =>
            DescargarInternoAsync(id, http, context, archivos, autorizacion, cdr: false, ct))
        .RequireAuthorization(PoliticaDistribuirComprobantes)
        .WithName("DescargarXmlComprobante");

        grupo.MapGet("/{id:guid}/cdr", (Guid id, HttpContext http, ApplicationDbContext context,
            ArchivosDistribucionComprobante archivos, IAuthorizationService autorizacion, CancellationToken ct) =>
            DescargarInternoAsync(id, http, context, archivos, autorizacion, cdr: true, ct))
        .RequireAuthorization(PoliticaDistribuirComprobantes)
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

            return ResponderRepresentacion(xml, comprobante.Estado, comprobante.EstadoSunat);
        })
        .WithTags("Facturación electrónica")
        .RequireAuthorization(PermisosDefinidos.VentasVer)
        .WithName("ObtenerRepresentacionFiscal");

        app.MapPost("/api/ventas/{id:guid}/comprobante/enviar-correo", EnviarCorreoAsync)
            .WithTags("Facturación electrónica")
            .RequireAuthorization(PoliticaDistribuirComprobantes)
            .WithName("EnviarComprobantePorCorreo");

        app.MapGet("/api/ventas/{id:guid}/comprobante/distribucion", async (
            Guid id, HttpContext http, ApplicationDbContext context, CancellationToken ct) =>
        {
            var acceso = await UserIsolationHelper.ResolverContextoAsync(http.User, context, ct);
            if (!acceso.EsStaff)
            {
                return Results.Forbid();
            }

            var comprobante = await ComprobanteActivoDeVenta(context, id)
                .Include(c => c.Venta).ThenInclude(v => v!.Cliente).SingleOrDefaultAsync(ct);
            if (comprobante is null)
            {
                return Results.NotFound();
            }

            var cdrIndividual = ArchivosDistribucionComprobante.TieneCdrIndividual(comprobante);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(new DistribucionComprobanteResponse(
                comprobante.Venta?.Cliente.Email,
                !string.IsNullOrWhiteSpace(comprobante.XmlRutaRelativa),
                cdrIndividual,
                !cdrIndividual && !string.IsNullOrWhiteSpace(comprobante.CdrRutaRelativa)));
        })
        .WithTags("Facturación electrónica")
        .RequireAuthorization(PoliticaDistribuirComprobantes)
        .WithName("ObtenerDistribucionComprobante");
    }

    private static async Task<IResult> DescargarInternoAsync(Guid id, HttpContext http, ApplicationDbContext context,
        ArchivosDistribucionComprobante archivos, IAuthorizationService autorizacion, bool cdr, CancellationToken ct)
    {
        var acceso = await UserIsolationHelper.ResolverContextoAsync(http.User, context, ct);
        if (!acceso.EsStaff)
        {
            return Results.Forbid();
        }

        var comprobante = await context.Comprobantes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id && c.Activo, ct);
        if (comprobante is null)
        {
            return Results.NotFound();
        }

        if (!cdr)
        {
            return ResponderArchivo(http.Response, await archivos.LeerXmlAsync(comprobante, ct));
        }

        var cdrAdministrativo = !ArchivosDistribucionComprobante.TieneCdrIndividual(comprobante)
            && (await autorizacion.AuthorizeAsync(http.User, PermisosDefinidos.ConfiguracionEditar)).Succeeded;
        return ResponderArchivo(http.Response, await archivos.LeerCdrAsync(comprobante, ct, cdrAdministrativo));
    }

    private static async Task<IResult> EnviarCorreoAsync(Guid id, EnviarCorreoComprobanteRequest request,
        ClaimsPrincipal usuario, ApplicationDbContext context, ArchivosDistribucionComprobante archivos,
        IEnviadorCorreoComprobante enviador, CancellationToken ct)
    {
        var acceso = await UserIsolationHelper.ResolverContextoAsync(usuario, context, ct);
        if (!acceso.EsStaff)
        {
            return Results.Forbid();
        }

        var destino = request.CorreoDestino?.Trim() ?? string.Empty;
        if (!EnviadorCorreoComprobante.EsCorreoSimple(destino))
        {
            return Results.BadRequest(new { error = "Ingresa una dirección de correo electrónico válida." });
        }

        var comprobante = await ComprobanteActivoDeVenta(context, id).SingleOrDefaultAsync(ct);
        if (comprobante is null)
        {
            return Results.NotFound();
        }
        var xml = await archivos.LeerXmlAsync(comprobante, ct);
        if (xml is null)
        {
            return Results.BadRequest(new { error = "El comprobante no tiene un XML firmado disponible." });
        }

        var fiscal = LeerRepresentacion(xml.Contenido, comprobante.Estado, comprobante.EstadoSunat);
        if (fiscal is null)
        {
            return Results.BadRequest(new { error = "No se pudo verificar la representación del XML firmado." });
        }

        var cdr = await archivos.LeerCdrAsync(comprobante, ct);
        var resultado = await enviador.EnviarAsync(new CorreoComprobante(
            destino, fiscal.Emisor.RazonSocial,
            fiscal.TipoDocumento == CatalogosSunat.TipoBoleta ? "Boleta de venta electrónica" : "Factura electrónica",
            $"{fiscal.Serie}-{fiscal.Numero}", fiscal.FechaEmision, fiscal.Moneda, fiscal.Total, xml, cdr), ct);

        return resultado switch
        {
            ResultadoCorreoComprobante.Enviado => Results.Ok(new EnvioComprobanteCorreoResponse(destino, cdr is not null)),
            ResultadoCorreoComprobante.SinConfiguracion => Results.Json(
                new { error = "El envío de comprobantes por correo todavía no está configurado." }, statusCode: 503),
            ResultadoCorreoComprobante.ConfiguracionInvalida => Results.Json(
                new { error = "Revisa la configuración del servidor de correo." }, statusCode: 503),
            _ => Results.Json(new { error = "El servidor de correo no confirmó el envío." }, statusCode: 503)
        };
    }

    private static IQueryable<Comprobante> ComprobanteActivoDeVenta(ApplicationDbContext context, Guid id) =>
        context.Comprobantes.AsNoTracking().Where(c => c.VentaId == id && c.Activo && c.Venta != null && c.Venta.Activo);

    internal static IResult ResponderArchivo(HttpResponse respuesta, ArchivoDistribucionComprobante? archivo)
    {
        respuesta.Headers.CacheControl = "private, no-store";
        return archivo is null ? Results.NotFound() : Results.File(archivo.Contenido, archivo.TipoContenido, archivo.Nombre);
    }

    internal static IResult ResponderRepresentacion(byte[] xml, string estado, EstadoSunat estadoSunat) =>
        LeerRepresentacion(xml, estado, estadoSunat) is { } fiscal
            ? Results.Ok(fiscal)
            : Results.Problem("No se pudo leer la representación fiscal del XML firmado.");

    private static RepresentacionFiscalResponse? LeerRepresentacion(byte[] xml, string estado, EstadoSunat estadoSunat)
    {
        var marca = estado == "Anulado" ? "ANULADO" : estadoSunat switch
        {
            EstadoSunat.Rechazado => "RECHAZADO POR SUNAT",
            EstadoSunat.DadoDeBaja => "DADO DE BAJA",
            _ => null
        };
        try
        {
            return RepresentacionFiscal.Leer(xml, marca);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException or FormatException
            or OverflowException or InvalidOperationException)
        {
            return null;
        }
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

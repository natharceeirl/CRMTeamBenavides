using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public sealed record ComprobantePendienteSunat(
    Guid Id,
    Guid? VentaId,
    string Tipo,
    string? Serie,
    string? Numero,
    DateTime FechaCreacion,
    decimal Total,
    string EstadoSunat,
    string? CodigoRespuesta,
    string? DescripcionRespuesta,
    string? Resumen,
    string? EstadoCola,
    int? Intentos,
    DateTime? ProximoIntentoUtc,
    string? UltimoError);

public sealed record ResumenPendienteSunat(
    Guid Id,
    string Identificador,
    DateOnly FechaReferencia,
    int Lineas,
    string Estado,
    string? Ticket,
    string? CodigoRespuesta,
    string? DescripcionRespuesta,
    string? EstadoCola,
    string? UltimoError);

public sealed record PendientesSunatResponse(
    IReadOnlyList<ComprobantePendienteSunat> Comprobantes,
    IReadOnlyList<ResumenPendienteSunat> Resumenes);

/// <summary>
/// Lo que SUNAT todavía no aceptó, para que Gerencia lo vigile hasta tener la pantalla del
/// Paso 6: comprobantes firmados, en cola, con ticket pendiente o rechazados, y los resúmenes
/// que no terminaron.
/// </summary>
public static class SeguimientoFacturacion
{
    private const int Limite = 200;

    private static readonly EstadoSunat[] EstadosPendientes =
    [
        EstadoSunat.Firmado, EstadoSunat.EnColaEnvio, EstadoSunat.TicketPendiente, EstadoSunat.Rechazado, EstadoSunat.BajaSolicitada
    ];

    public static async Task<PendientesSunatResponse> ListarAsync(ApplicationDbContext context, CancellationToken ct = default)
    {
        var comprobantes = await context.Comprobantes.AsNoTracking()
            .Where(c => c.Activo && c.Estado != "Anulado" && EstadosPendientes.Contains(c.EstadoSunat))
            .OrderBy(c => c.FechaCreacion)
            .Take(Limite)
            .ToListAsync(ct);

        var ids = comprobantes.Select(c => c.Id).ToList();
        var trabajos = (await context.OutboxComprobantes.AsNoTracking()
                .Where(o => o.Activo && o.ComprobanteId != null && ids.Contains(o.ComprobanteId.Value))
                .ToListAsync(ct))
            .GroupBy(o => o.ComprobanteId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.FechaModificacion ?? o.FechaCreacion).First());

        var resumenPorBoleta = (await context.ResumenDiarioDetalles.AsNoTracking()
                .Where(d => ids.Contains(d.ComprobanteId))
                .Select(d => new { d.ComprobanteId, d.ResumenDiario.Identificador, d.ResumenDiario.FechaCreacion })
                .ToListAsync(ct))
            .GroupBy(d => d.ComprobanteId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(d => d.FechaCreacion).First().Identificador);

        var resumenes = await context.ResumenesDiarios.AsNoTracking()
            .Where(r => r.Activo && (r.Estado == EstadoSunat.EnColaEnvio || r.Estado == EstadoSunat.Firmado
                || r.Estado == EstadoSunat.TicketPendiente || r.Estado == EstadoSunat.Rechazado))
            .OrderBy(r => r.FechaCreacion)
            .Take(Limite)
            .ToListAsync(ct);

        var idsResumen = resumenes.Select(r => r.Id).ToList();
        var trabajosResumen = (await context.OutboxComprobantes.AsNoTracking()
                .Where(o => o.Activo && o.ResumenDiarioId != null && idsResumen.Contains(o.ResumenDiarioId.Value))
                .ToListAsync(ct))
            .GroupBy(o => o.ResumenDiarioId!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.FechaModificacion ?? o.FechaCreacion).First());

        return new PendientesSunatResponse(
            comprobantes.Select(c =>
            {
                trabajos.TryGetValue(c.Id, out var trabajo);
                resumenPorBoleta.TryGetValue(c.Id, out var resumen);
                return new ComprobantePendienteSunat(
                    c.Id, c.VentaId, c.Tipo, c.Serie, c.Numero, c.FechaCreacion, c.Total, c.EstadoSunat.ToString(),
                    c.SunatCodigoRespuesta, c.SunatDescripcionRespuesta, resumen,
                    trabajo?.Estado.ToString(), trabajo?.Intentos, trabajo?.ProximoIntentoUtc, trabajo?.UltimoError);
            }).ToList(),
            resumenes.Select(r =>
            {
                trabajosResumen.TryGetValue(r.Id, out var trabajo);
                return new ResumenPendienteSunat(
                    r.Id, r.Identificador, r.FechaReferencia, r.CantidadLineas, r.Estado.ToString(), r.Ticket,
                    r.SunatCodigoRespuesta, r.SunatDescripcionRespuesta, trabajo?.Estado.ToString(), trabajo?.UltimoError);
            }).ToList());
    }
}

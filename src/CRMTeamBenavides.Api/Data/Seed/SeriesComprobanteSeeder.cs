using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Data.Seed;

/// <summary>
/// Siembra las series estándar del facturador para el ambiente Beta. El número inicial
/// queda en 1 y es configurable después, cuando el cliente confirme su correlativo actual.
/// </summary>
public static class SeriesComprobanteSeeder
{
    public static async Task SeedAsync(ApplicationDbContext context)
    {
        var seriesDefault = new (TipoComprobante Tipo, string Serie, string Descripcion)[]
        {
            (TipoComprobante.Factura, "F001", "Factura electrónica"),
            (TipoComprobante.Boleta, "B001", "Boleta de venta electrónica"),
            (TipoComprobante.NotaCredito, "FC01", "Nota de crédito electrónica"),
            (TipoComprobante.NotaDebito, "BC01", "Nota de débito electrónica")
        };

        var existentes = await context.SeriesComprobante
            .Where(s => s.Activo)
            .Select(s => new { s.TipoComprobante, s.Serie })
            .ToListAsync();

        var set = existentes
            .Select(e => (e.TipoComprobante, e.Serie))
            .ToHashSet();

        foreach (var (tipo, serie, descripcion) in seriesDefault)
        {
            if (set.Contains((tipo, serie)))
            {
                continue;
            }

            context.SeriesComprobante.Add(new SerieComprobante
            {
                TipoComprobante = tipo,
                Serie = serie,
                NumeroInicial = 1,
                UltimoNumero = 0,
                Descripcion = descripcion,
                Activo = true,
                FechaCreacion = DateTime.UtcNow
            });
        }

        await context.SaveChangesAsync();
    }
}

using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Data.Seed;

/// <summary>
/// Siembra las series estándar del facturador. El número inicial
/// queda en 1 y es configurable después, cuando el cliente confirme su correlativo actual.
/// Un contador que todavía no se usó arranca desde el último número ya registrado en
/// <c>Comprobantes</c> para esa serie, para no repetir números heredados.
/// </summary>
public static class SeriesComprobanteSeeder
{
    // Las notas que modifican una factura llevan serie con F y las que modifican una
    // boleta, con B: FC03 y BC03 son las dos series de notas de crédito.
    private static readonly (TipoComprobante Tipo, string Serie, string Descripcion)[] SeriesDefault =
    {
        (TipoComprobante.Factura, "F003", "Factura electrónica"),
        (TipoComprobante.Boleta, "B003", "Boleta de venta electrónica"),
        (TipoComprobante.NotaCredito, SerieComprobanteService.SerieNotaCreditoFactura, "Nota de crédito electrónica (facturas)"),
        (TipoComprobante.NotaCredito, SerieComprobanteService.SerieNotaCreditoBoleta, "Nota de crédito electrónica (boletas)"),
        (TipoComprobante.NotaDebito, "FD03", "Nota de débito electrónica (facturas)"),
        (TipoComprobante.NotaDebito, "BD03", "Nota de débito electrónica (boletas)")
    };

    public static async Task SeedAsync(ApplicationDbContext context)
    {
        var existentes = await context.SeriesComprobante
            .Where(s => s.Activo)
            .ToListAsync();

        await CorregirBc01SembradaComoDebitoAsync(context, existentes);

        foreach (var (tipo, serie, descripcion) in SeriesDefault)
        {
            var contador = existentes.FirstOrDefault(s => s.TipoComprobante == tipo && s.Serie == serie);
            if (contador is null)
            {
                context.SeriesComprobante.Add(new SerieComprobante
                {
                    TipoComprobante = tipo,
                    Serie = serie,
                    NumeroInicial = 1,
                    UltimoNumero = await SerieComprobanteService.UltimoNumeroHeredadoAsync(context, tipo, serie),
                    Descripcion = descripcion,
                    Activo = true,
                    FechaCreacion = DateTime.UtcNow
                });
                continue;
            }

            if (contador.UltimoNumero == 0)
            {
                // Sembrado antes de que el seeder mirara los comprobantes previos.
                var heredado = await SerieComprobanteService.UltimoNumeroHeredadoAsync(context, tipo, serie);
                if (heredado > 0)
                {
                    contador.UltimoNumero = heredado;
                    contador.FechaModificacion = DateTime.UtcNow;
                }
            }
        }

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// La primera versión del seeder (30/11) sembró BC01 como nota de débito. Si esa fila
    /// nunca se usó, pasa a nota de crédito en lugar de dejar dos contadores para BC01.
    /// </summary>
    private static async Task CorregirBc01SembradaComoDebitoAsync(
        ApplicationDbContext context, List<SerieComprobante> existentes)
    {
        var bc01Debito = existentes.FirstOrDefault(s =>
            s.TipoComprobante == TipoComprobante.NotaDebito && s.Serie == "BC01" && s.UltimoNumero == 0);

        if (bc01Debito is null ||
            existentes.Any(s => s.TipoComprobante == TipoComprobante.NotaCredito && s.Serie == "BC01"))
        {
            return;
        }

        var tipoDebito = TipoComprobante.NotaDebito.ToString();
        if (await context.Comprobantes.AnyAsync(c => c.Tipo == tipoDebito && c.Serie == "BC01"))
        {
            return;
        }

        bc01Debito.TipoComprobante = TipoComprobante.NotaCredito;
        bc01Debito.Descripcion = "Nota de crédito electrónica (boletas)";
        bc01Debito.FechaModificacion = DateTime.UtcNow;
    }
}

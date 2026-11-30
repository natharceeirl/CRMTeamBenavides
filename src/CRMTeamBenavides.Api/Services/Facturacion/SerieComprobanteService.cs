using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public interface ISerieComprobanteService
{
    /// <summary>
    /// Reserva y devuelve el siguiente número correlativo de la serie, bloqueando la fila
    /// del contador (<see cref="SerieComprobante"/>) con <c>SELECT ... FOR UPDATE</c>. Debe
    /// invocarse dentro de la transacción de emisión del comprobante: nunca usa MAX()+1.
    /// </summary>
    Task<int> ReservarSiguienteNumeroAsync(TipoComprobante tipo, string serie, CancellationToken ct = default);
}

public sealed class SerieComprobanteService : ISerieComprobanteService
{
    private readonly ApplicationDbContext _context;

    public SerieComprobanteService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<int> ReservarSiguienteNumeroAsync(TipoComprobante tipo, string serie, CancellationToken ct = default)
    {
        var serieNormalizada = (serie ?? string.Empty).Trim().ToUpperInvariant();
        if (serieNormalizada.Length == 0)
        {
            throw new ArgumentException("La serie del comprobante es obligatoria.", nameof(serie));
        }

        if (_context.Database.IsNpgsql())
        {
            // Serializa la creación del contador entre transacciones concurrentes de esta serie.
            var lockKey = $"serie_comprobante_{tipo.ToString().ToLowerInvariant()}_{serieNormalizada.ToLowerInvariant()}";
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtext({lockKey}))", ct);

            await AsegurarContadorAsync(tipo, serieNormalizada, ct);

            var tipoTexto = tipo.ToString();
            var filas = await _context.SeriesComprobante
                .FromSqlInterpolated($"""
                    SELECT * FROM "SeriesComprobante"
                    WHERE "Activo" = true
                      AND "TipoComprobante" = {tipoTexto}
                      AND "Serie" = {serieNormalizada}
                    FOR UPDATE
                    """)
                .ToListAsync(ct);

            var contador = filas.First();
            await _context.Entry(contador).ReloadAsync(ct);
            return await IncrementarYGuardarAsync(contador, ct);
        }

        // Proveedor en memoria (pruebas): sin bloqueo real; lectura/creación e incremento directos.
        var contadorMem = await AsegurarContadorAsync(tipo, serieNormalizada, ct);
        return await IncrementarYGuardarAsync(contadorMem, ct);
    }

    /// <summary>
    /// Devuelve el contador de la serie, creándolo si no existe. Al crearlo por primera vez
    /// inicializa <see cref="SerieComprobante.UltimoNumero"/> con el máximo ya emitido para esa
    /// serie (respaldo único, no el mecanismo por emisión) para no colisionar con comprobantes
    /// heredados; a partir de allí gobierna el bloqueo de fila.
    /// </summary>
    private async Task<SerieComprobante> AsegurarContadorAsync(TipoComprobante tipo, string serieNormalizada, CancellationToken ct)
    {
        var tipoTexto = tipo.ToString();
        var contador = await _context.SeriesComprobante
            .FirstOrDefaultAsync(s => s.Activo && s.TipoComprobante == tipo && s.Serie == serieNormalizada, ct);

        if (contador is not null)
        {
            return contador;
        }

        var maxHeredado = await _context.Comprobantes
            .Where(c => c.Serie == serieNormalizada && c.Tipo == tipoTexto && c.Numero != null)
            .Select(c => c.Numero!)
            .ToListAsync(ct);

        var ultimoHeredado = 0;
        foreach (var numero in maxHeredado)
        {
            if (int.TryParse(numero, out var valor) && valor > ultimoHeredado)
            {
                ultimoHeredado = valor;
            }
        }

        contador = new SerieComprobante
        {
            TipoComprobante = tipo,
            Serie = serieNormalizada,
            NumeroInicial = 1,
            UltimoNumero = ultimoHeredado,
            Activo = true,
            FechaCreacion = DateTime.UtcNow
        };
        _context.SeriesComprobante.Add(contador);
        await _context.SaveChangesAsync(ct);
        return contador;
    }

    private async Task<int> IncrementarYGuardarAsync(SerieComprobante contador, CancellationToken ct)
    {
        var siguiente = Math.Max(contador.UltimoNumero + 1, contador.NumeroInicial);
        contador.UltimoNumero = siguiente;
        contador.FechaModificacion = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);
        return siguiente;
    }
}

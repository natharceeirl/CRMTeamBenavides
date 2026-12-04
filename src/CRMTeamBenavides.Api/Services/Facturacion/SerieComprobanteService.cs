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

    /// <summary>
    /// Registra un número escrito a mano (p. ej. de un talonario) para que la reserva
    /// automática no lo repita: si es mayor que <see cref="SerieComprobante.UltimoNumero"/>,
    /// el contador sube hasta él. Mismo bloqueo y misma transacción que la reserva. No hace
    /// nada si la serie no tiene 4 caracteres o el número no es numérico.
    /// </summary>
    Task RegistrarNumeroManualAsync(TipoComprobante tipo, string serie, string numero, CancellationToken ct = default);
}

public sealed class SerieComprobanteService : ISerieComprobanteService
{
    /// <summary>Largo de una serie SUNAT (F001, B001, FC01, BC01) y de la columna del contador.</summary>
    public const int LargoSerie = 4;

    public const string SerieNotaCreditoFactura = "FC03";
    public const string SerieNotaCreditoBoleta = "BC03";

    private readonly ApplicationDbContext _context;

    public SerieComprobanteService(ApplicationDbContext context)
    {
        _context = context;
    }

    public static string NormalizarSerie(string? serie) => (serie ?? string.Empty).Trim().ToUpperInvariant();

    public async Task<int> ReservarSiguienteNumeroAsync(TipoComprobante tipo, string serie, CancellationToken ct = default)
    {
        var serieNormalizada = NormalizarSerie(serie);
        if (serieNormalizada.Length != LargoSerie)
        {
            throw new ArgumentException(
                $"La serie del comprobante debe tener {LargoSerie} caracteres.", nameof(serie));
        }

        var contador = await ObtenerContadorBloqueadoAsync(tipo, serieNormalizada, ct);
        var siguiente = Math.Max(contador.UltimoNumero + 1, contador.NumeroInicial);
        contador.UltimoNumero = siguiente;
        contador.FechaModificacion = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);
        return siguiente;
    }

    public async Task RegistrarNumeroManualAsync(TipoComprobante tipo, string serie, string numero, CancellationToken ct = default)
    {
        var serieNormalizada = NormalizarSerie(serie);
        if (serieNormalizada.Length != LargoSerie ||
            !int.TryParse(numero?.Trim(), out var valor) || valor <= 0)
        {
            // Una serie de otro largo nunca la numera el sistema, así que no puede chocar.
            return;
        }

        var contador = await ObtenerContadorBloqueadoAsync(tipo, serieNormalizada, ct);
        if (valor <= contador.UltimoNumero)
        {
            return;
        }

        contador.UltimoNumero = valor;
        contador.FechaModificacion = DateTime.UtcNow;
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Máximo número numérico ya registrado en <c>Comprobantes</c> para la serie. Solo se usa
    /// al crear un contador o al alinear uno que nunca se usó (seeder), no en cada emisión.
    /// </summary>
    public static async Task<int> UltimoNumeroHeredadoAsync(
        ApplicationDbContext context, TipoComprobante tipo, string serieNormalizada, CancellationToken ct = default)
    {
        var tipoTexto = tipo.ToString();
        var numeros = await context.Comprobantes
            .Where(c => c.Serie == serieNormalizada && c.Tipo == tipoTexto && c.Numero != null)
            .Select(c => c.Numero!)
            .ToListAsync(ct);

        var ultimo = 0;
        foreach (var numero in numeros)
        {
            if (int.TryParse(numero, out var valor) && valor > ultimo)
            {
                ultimo = valor;
            }
        }

        return ultimo;
    }

    /// <summary>
    /// Devuelve el contador de la serie con su fila bloqueada hasta el fin de la transacción
    /// (en PostgreSQL), creándolo si no existe.
    /// </summary>
    private async Task<SerieComprobante> ObtenerContadorBloqueadoAsync(
        TipoComprobante tipo, string serieNormalizada, CancellationToken ct)
    {
        if (!_context.Database.IsNpgsql())
        {
            // Proveedor en memoria (pruebas): sin bloqueo real.
            return await AsegurarContadorAsync(tipo, serieNormalizada, ct);
        }

        if (_context.Database.CurrentTransaction is null)
        {
            // Fuera de una transacción el bloqueo se suelta al terminar cada sentencia y dos
            // emisiones simultáneas podrían recibir el mismo número.
            throw new InvalidOperationException(
                "El correlativo de la serie debe reservarse dentro de la transacción de emisión.");
        }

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
        return contador;
    }

    /// <summary>
    /// Devuelve el contador de la serie, creándolo si no existe. Al crearlo inicializa
    /// <see cref="SerieComprobante.UltimoNumero"/> con el máximo ya emitido para esa serie,
    /// para no colisionar con comprobantes heredados; a partir de allí gobierna el bloqueo.
    /// </summary>
    private async Task<SerieComprobante> AsegurarContadorAsync(TipoComprobante tipo, string serieNormalizada, CancellationToken ct)
    {
        var contador = await _context.SeriesComprobante
            .FirstOrDefaultAsync(s => s.Activo && s.TipoComprobante == tipo && s.Serie == serieNormalizada, ct);

        if (contador is not null)
        {
            return contador;
        }

        contador = new SerieComprobante
        {
            TipoComprobante = tipo,
            Serie = serieNormalizada,
            NumeroInicial = 1,
            UltimoNumero = await UltimoNumeroHeredadoAsync(_context, tipo, serieNormalizada, ct),
            Activo = true,
            FechaCreacion = DateTime.UtcNow
        };
        _context.SeriesComprobante.Add(contador);
        await _context.SaveChangesAsync(ct);
        return contador;
    }
}

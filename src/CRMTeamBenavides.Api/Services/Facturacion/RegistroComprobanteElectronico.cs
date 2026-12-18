using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Lo que <c>VentaService</c> le pide al facturador al registrar o anular un comprobante. Solo
/// genera envío a SUNAT un comprobante emitido explícitamente con serie electrónica: las OS y
/// las ventas sin comprobante no consumen correlativo ni se envían.
/// </summary>
public interface IRegistroComprobanteElectronico
{
    /// <summary><see cref="FacturacionSettings.EmisionAutomatica"/>.</summary>
    bool EmisionAutomatica { get; }

    /// <summary>Serie de 4 caracteres que empieza con F (factura) o B (boleta).</summary>
    bool EsSerieElectronica(TipoComprobante tipo, string serie);

    /// <summary>
    /// Antes de registrar: lo que impediría que SUNAT lo acepte (factura sin RUC, boleta de más
    /// de S/ 700 sin documento, total que no cuadra, emisor sin configurar). Null si pasa.
    /// </summary>
    Task<string?> ValidarAsync(Guid ventaId, TipoComprobante tipo, string serie, decimal total, CancellationToken ct = default);

    /// <summary>
    /// Firma el comprobante recién guardado y, si es factura, la encola para <c>sendBill</c>; una
    /// boleta queda firmada para el próximo Resumen Diario. Va dentro de la transacción del registro.
    /// </summary>
    Task<ServiceResult<ResultadoEmision>> FirmarYEncolarAsync(Guid comprobanteId, Guid? usuarioId, CancellationToken ct = default);

    /// <summary>
    /// Antes de anular: null si se puede (y saca de la cola lo que no se envió todavía), o el
    /// motivo si no se puede todavía (SUNAT está procesando su Resumen, o ya hay una baja). Un
    /// comprobante que SUNAT ya aceptó SÍ se puede anular: la anulación emite una nota de crédito
    /// con <see cref="EmitirNotaAnulacionAsync"/> (decisión del 25/09).
    /// </summary>
    Task<string?> PrepararAnulacionAsync(Comprobante comprobante, CancellationToken ct = default);

    /// <summary>
    /// Si el comprobante estaba aceptado por SUNAT, emite y encola una nota de crédito por
    /// anulación de la operación (catálogo 09, motivo 01). Devuelve el error si no se pudo emitir,
    /// o null si se emitió o si el comprobante nunca llegó a SUNAT (no hay nada que acreditar).
    /// Se llama después de marcar el comprobante como anulado en el sistema.
    /// </summary>
    Task<string?> EmitirNotaAnulacionAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default);
}

public sealed class RegistroComprobanteElectronico(
    ApplicationDbContext context,
    IEmisionElectronicaService emision,
    IColaComprobantesService cola,
    INotaElectronicaService notas,
    IOptions<FacturacionSettings> opciones) : IRegistroComprobanteElectronico
{
    public bool EmisionAutomatica => opciones.Value.EmisionAutomatica;

    public bool EsSerieElectronica(TipoComprobante tipo, string serie)
    {
        var normalizada = SerieComprobanteService.NormalizarSerie(serie);
        var inicial = tipo switch
        {
            TipoComprobante.Factura => 'F',
            TipoComprobante.Boleta => 'B',
            _ => '\0'
        };
        return inicial != '\0' && normalizada.Length == SerieComprobanteService.LargoSerie && normalizada[0] == inicial;
    }

    public async Task<string?> ValidarAsync(Guid ventaId, TipoComprobante tipo, string serie, decimal total, CancellationToken ct = default)
    {
        var emisor = await context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo, ct);
        if (emisor is null)
        {
            return "Falta configurar el emisor electrónico para emitir comprobantes.";
        }

        var venta = await context.Ventas.AsNoTracking()
            .Include(v => v.Cliente)
            .Include(v => v.Detalles).ThenInclude(d => d.Producto)
            .Include(v => v.Detalles).ThenInclude(d => d.Servicio)
            .FirstOrDefaultAsync(v => v.Id == ventaId, ct);
        if (venta is null)
        {
            return "No se encontró la venta.";
        }

        // Borrador con un número provisional: el real se reserva al guardar.
        var borrador = new Comprobante
        {
            Tipo = tipo.ToString(),
            Serie = SerieComprobanteService.NormalizarSerie(serie),
            Numero = "1",
            SubtotalGravado = venta.SubtotalGravado,
            SubtotalExonerado = venta.SubtotalExonerado,
            SubtotalInafecto = venta.SubtotalInafecto,
            SubtotalGratuito = venta.SubtotalGratuito,
            MontoIgv = venta.MontoIgv,
            Total = total,
            FechaCreacion = DateTime.UtcNow,
            Venta = venta
        };
        DescuentoGlobalCalculator.CopiarAComprobante(venta, borrador);

        var mapeo = MapeadorDocumentoElectronico.Mapear(borrador, emisor);
        return mapeo.EsValido ? null : string.Join(" ", mapeo.Errores);
    }

    public async Task<ServiceResult<ResultadoEmision>> FirmarYEncolarAsync(Guid comprobanteId, Guid? usuarioId, CancellationToken ct = default)
    {
        var firma = await emision.GenerarYFirmarAsync(comprobanteId, usuarioId, ct);
        if (!firma.IsSuccess)
        {
            return firma;
        }

        var comprobante = await context.Comprobantes.FirstAsync(c => c.Id == comprobanteId, ct);
        if (string.Equals(comprobante.Tipo, nameof(TipoComprobante.Factura), StringComparison.OrdinalIgnoreCase))
        {
            comprobante.EstadoSunat = EstadoSunat.EnColaEnvio;
            await cola.EncolarFacturaAsync(comprobanteId, ct);
            await context.SaveChangesAsync(ct);
        }

        return ServiceResult<ResultadoEmision>.Success(firma.Data! with { EstadoSunat = comprobante.EstadoSunat });
    }

    public async Task<string?> PrepararAnulacionAsync(Comprobante comprobante, CancellationToken ct = default)
    {
        switch (comprobante.EstadoSunat)
        {
            case EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones:
                // Se permite anular: la anulación emitirá una nota de crédito (EmitirNotaAnulacionAsync).
                return null;
            case EstadoSunat.BajaSolicitada or EstadoSunat.DadoDeBaja:
                return "Este comprobante ya tiene una baja en trámite o aceptada ante SUNAT.";
            case EstadoSunat.TicketPendiente:
                return "SUNAT todavía está procesando su Resumen Diario: espera la respuesta antes de anularlo.";
        }

        if (comprobante.EstadoSunat != EstadoSunat.EnColaEnvio)
        {
            return null;
        }

        if (string.Equals(comprobante.Tipo, nameof(TipoComprobante.Boleta), StringComparison.OrdinalIgnoreCase))
        {
            return "La boleta ya está en un Resumen Diario por enviar: espera la respuesta de SUNAT antes de anularla.";
        }

        var trabajos = await context.OutboxComprobantes
            .Where(o => o.ComprobanteId == comprobante.Id && o.Activo && o.Operacion == OperacionSunat.EnviarFactura)
            .ToListAsync(ct);
        if (trabajos.Any(o => o.Estado == EstadoOutboxComprobante.Procesando))
        {
            return "La factura se está enviando a SUNAT en este momento: intenta de nuevo en un minuto.";
        }

        foreach (var trabajo in trabajos.Where(o => o.Estado is EstadoOutboxComprobante.Pendiente or EstadoOutboxComprobante.Indeterminado))
        {
            trabajo.Estado = EstadoOutboxComprobante.Cancelado;
            trabajo.FechaProcesadoUtc = DateTime.UtcNow;
            trabajo.FechaModificacion = DateTime.UtcNow;
        }

        return null;
    }

    public async Task<string?> EmitirNotaAnulacionAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default)
    {
        var comprobante = await context.Comprobantes
            .Where(c => c.Id == comprobanteId)
            .Select(c => new { c.Tipo, c.EstadoSunat })
            .FirstOrDefaultAsync(ct);

        // Solo necesita nota de crédito lo que SUNAT llegó a aceptar; lo que nunca se envió no acredita nada.
        if (comprobante?.EstadoSunat is not (EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones))
        {
            return null;
        }

        // La anulación continúa el talonario 03 aunque el comprobante sea de una serie anterior.
        var serie = string.Equals(comprobante.Tipo, nameof(TipoComprobante.Boleta), StringComparison.OrdinalIgnoreCase)
            ? SerieComprobanteService.SerieNotaCreditoBoleta
            : SerieComprobanteService.SerieNotaCreditoFactura;
        var resultado = await notas.EmitirNotaAsync(
            comprobanteId,
            new EmitirNotaRequest(nameof(TipoComprobante.NotaCredito), CatalogosSunat.NcAnulacionOperacion, Serie: serie),
            usuarioId, ct);

        return resultado.IsSuccess ? null : resultado.Error;
    }
}

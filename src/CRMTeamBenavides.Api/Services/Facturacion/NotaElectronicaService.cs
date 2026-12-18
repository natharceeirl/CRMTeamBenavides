using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Un ítem a devolver en una nota de crédito por devolución parcial (motivo 07).</summary>
public sealed record ItemNotaCredito(Guid DetalleVentaId, decimal Cantidad);

/// <summary>Datos para emitir una nota de crédito o débito sobre un comprobante aceptado.</summary>
public sealed record EmitirNotaRequest(
    string TipoNota,
    string CodigoMotivo,
    string? Descripcion = null,
    string? Serie = null,
    /// <summary>Nota de crédito 07 (devolución por ítem): líneas y cantidades a devolver.</summary>
    IReadOnlyList<ItemNotaCredito>? Items = null,
    /// <summary>Nota de débito por monto: importe a añadir (con IGV si es gravado).</summary>
    decimal? MontoDebito = null,
    bool DebitoGravado = true);

public sealed record ResultadoNota(
    Guid NotaId,
    string Tipo,
    string Serie,
    string Numero,
    EstadoSunat EstadoSunat,
    decimal Total,
    string? Descripcion);

/// <summary>
/// Emite notas de crédito (catálogo 09: 01 anulación, 02 error en RUC, 06 devolución total,
/// 07 devolución por ítem) y de débito (catálogo 10: 01 intereses, 02 aumento, 03 penalidades)
/// sobre una factura o boleta que SUNAT ya aceptó. Congela las líneas de la nota, la firma y la
/// encola por <c>sendBill</c>. El comprobante afectado sigue válido (<c>Emitido</c>).
/// </summary>
public interface INotaElectronicaService
{
    Task<ServiceResult<ResultadoNota>> EmitirNotaAsync(
        Guid comprobanteAfectadoId, EmitirNotaRequest request, Guid? usuarioId = null, CancellationToken ct = default);
}

public sealed class NotaElectronicaService(
    ApplicationDbContext context,
    IEmisionElectronicaService emision,
    IColaComprobantesService cola,
    IAuditoriaService auditoria) : INotaElectronicaService
{
    public async Task<ServiceResult<ResultadoNota>> EmitirNotaAsync(
        Guid comprobanteAfectadoId, EmitirNotaRequest request, Guid? usuarioId = null, CancellationToken ct = default)
    {
        if (!Enum.TryParse<TipoComprobante>(request.TipoNota?.Trim(), ignoreCase: true, out var tipoNota) ||
            tipoNota is not (TipoComprobante.NotaCredito or TipoComprobante.NotaDebito))
        {
            return ServiceResult<ResultadoNota>.Invalid("El tipo de nota debe ser NotaCredito o NotaDebito.");
        }

        var codigoMotivo = (request.CodigoMotivo ?? string.Empty).Trim();
        var descripcionMotivo = CatalogosSunat.DescripcionMotivo(tipoNota, codigoMotivo);
        if (descripcionMotivo is null)
        {
            return ServiceResult<ResultadoNota>.Invalid(
                $"El motivo {codigoMotivo} no está soportado para una {(tipoNota == TipoComprobante.NotaCredito ? "nota de crédito" : "nota de débito")}.");
        }

        var afectado = await context.Comprobantes
            .Include(c => c.Venta).ThenInclude(v => v!.Detalles).ThenInclude(d => d.Producto)
            .Include(c => c.Venta).ThenInclude(v => v!.Detalles).ThenInclude(d => d.Servicio)
            .FirstOrDefaultAsync(c => c.Id == comprobanteAfectadoId && c.Activo, ct);

        if (afectado is null)
        {
            return ServiceResult<ResultadoNota>.NotFound();
        }

        if (!Enum.TryParse<TipoComprobante>(afectado.Tipo, ignoreCase: true, out var tipoAfectado) ||
            tipoAfectado is not (TipoComprobante.Factura or TipoComprobante.Boleta))
        {
            return ServiceResult<ResultadoNota>.Invalid("Una nota solo se emite sobre una factura o una boleta.");
        }

        if (afectado.EstadoSunat is not (EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones))
        {
            return ServiceResult<ResultadoNota>.Invalid(
                "Solo se emite una nota sobre un comprobante que SUNAT ya aceptó.");
        }

        if (afectado.Venta is null)
        {
            return ServiceResult<ResultadoNota>.Invalid("El comprobante afectado no tiene una venta asociada.");
        }

        var emisor = await context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo, ct);
        if (emisor is null)
        {
            return ServiceResult<ResultadoNota>.Invalid("Falta configurar el emisor electrónico para emitir notas.");
        }

        var serie = string.IsNullOrWhiteSpace(request.Serie)
            ? SerieNotaPorDefecto(tipoNota, tipoAfectado)
            : SerieComprobanteService.NormalizarSerie(request.Serie);

        var porcentajeIgv = (await context.ConfiguracionesEmpresa.AsNoTracking().FirstOrDefaultAsync(ct))?.PorcentajeIgv ?? 18.00m;

        var tieneDescuentoAfectado = afectado.MontoDescuentoGlobal > 0m;
        if (tieneDescuentoAfectado
            && tipoNota == TipoComprobante.NotaCredito
            && codigoMotivo == CatalogosSunat.NcDevolucionPorItem)
        {
            return ServiceResult<ResultadoNota>.Invalid(
                "No se puede emitir una nota de crédito por devolución parcial (motivo 07) sobre un comprobante con descuento global (SUNAT código 02). " +
                "Emite una nota de crédito total (motivo 01 o 06) y, si corresponde, registra un nuevo comprobante.");
        }

        var (lineas, error) = ConstruirLineas(tipoNota, codigoMotivo, afectado, request, porcentajeIgv);
        if (error is not null)
        {
            return ServiceResult<ResultadoNota>.Invalid(error);
        }

        var subtotalGravado = lineas.Where(l => l.TipoAfectacionIgv == TipoAfectacionIgv.Gravado).Sum(l => l.ValorVenta);
        var subtotalExonerado = lineas.Where(l => l.TipoAfectacionIgv == TipoAfectacionIgv.Exonerado).Sum(l => l.ValorVenta);
        var subtotalInafecto = lineas.Where(l => l.TipoAfectacionIgv == TipoAfectacionIgv.Inafecto).Sum(l => l.ValorVenta);
        var montoIgv = lineas.Where(l => !l.TipoAfectacionIgv.EsGratuita()).Sum(l => l.Igv);
        var total = subtotalGravado + subtotalExonerado + subtotalInafecto + montoIgv;
        if (subtotalGravado < 0m || montoIgv < 0m || total < 0m)
        {
            return ServiceResult<ResultadoNota>.Invalid("Los importes resultantes de la nota no son consistentes.");
        }

        await using var transaccion = await context.Database.BeginTransactionAsync(ct);
        try
        {
            var series = new SerieComprobanteService(context);
            var numero = await series.ReservarSiguienteNumeroAsync(tipoNota, serie, ct);

            var nota = new Comprobante
            {
                VentaId = null,
                Tipo = tipoNota.ToString(),
                Serie = serie,
                Numero = numero.ToString("D6"),
                Estado = "Emitido",
                Activo = true,
                FechaCreacion = DateTime.UtcNow,
                CreadoPorId = usuarioId,
                Moneda = string.IsNullOrWhiteSpace(afectado.Moneda) ? "PEN" : afectado.Moneda,
                ComprobanteAfectadoId = afectado.Id,
                CodigoMotivoNota = codigoMotivo,
                MotivoNota = string.IsNullOrWhiteSpace(request.Descripcion) ? descripcionMotivo : request.Descripcion.Trim(),
                SubtotalGravado = subtotalGravado,
                SubtotalExonerado = subtotalExonerado,
                SubtotalInafecto = subtotalInafecto,
                SubtotalGratuito = 0m,
                PorcentajeIgv = porcentajeIgv,
                MontoIgv = montoIgv,
                Total = total,
                OrdenServicioId = afectado.OrdenServicioId,
                // Receptor congelado: el mismo del comprobante afectado.
                ReceptorTipoDocumento = afectado.ReceptorTipoDocumento,
                ReceptorNumeroDocumento = afectado.ReceptorNumeroDocumento,
                ReceptorRazonSocial = afectado.ReceptorRazonSocial,
                ReceptorDireccion = afectado.ReceptorDireccion
            };

            var orden = 1;
            foreach (var linea in lineas)
            {
                linea.Orden = orden++;
                linea.Activo = true;
                linea.FechaCreacion = DateTime.UtcNow;
                nota.DetallesNota.Add(linea);
            }

            context.Comprobantes.Add(nota);

            try
            {
                await context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                await transaccion.RollbackAsync(ct);
                return ServiceResult<ResultadoNota>.Invalid($"Ya existe una nota {serie}-{numero:D6}.");
            }

            // Firma y encola en la misma transacción: si no se puede firmar, no queda registrada.
            var firma = await emision.GenerarYFirmarAsync(nota.Id, usuarioId, ct);
            if (!firma.IsSuccess)
            {
                await transaccion.RollbackAsync(ct);
                return ServiceResult<ResultadoNota>.Invalid(firma.Error ?? "No se pudo firmar la nota.");
            }

            nota.EstadoSunat = EstadoSunat.EnColaEnvio;
            await cola.EncolarFacturaAsync(nota.Id, ct);
            await context.SaveChangesAsync(ct);

            await transaccion.CommitAsync(ct);

            await auditoria.RegistrarEventoAsync(usuarioId, "Crear", "Comprobante", nota.Id.ToString(), new
            {
                Tipo = nota.Tipo,
                Serie = nota.Serie,
                Numero = nota.Numero,
                Afecta = $"{afectado.Serie}-{afectado.Numero}",
                ComprobanteAfectadoId = afectado.Id,
                Motivo = codigoMotivo,
                Total = nota.Total,
                DescuentoGlobalAfectado = tieneDescuentoAfectado && CatalogosSunat.EsNotaCreditoTotal(codigoMotivo)
                    ? afectado.MontoDescuentoGlobal
                    : 0m
            }, ct);

            return ServiceResult<ResultadoNota>.Success(new ResultadoNota(
                nota.Id, nota.Tipo, serie, nota.Numero!, nota.EstadoSunat, nota.Total, nota.MotivoNota));
        }
        catch
        {
            await transaccion.RollbackAsync(ct);
            throw;
        }
    }

    /// <summary>Serie por defecto: F para notas de facturas, B para notas de boletas (catálogo de series del cliente).</summary>
    private static string SerieNotaPorDefecto(TipoComprobante tipoNota, TipoComprobante tipoAfectado)
    {
        var inicial = tipoAfectado == TipoComprobante.Factura ? 'F' : 'B';
        var segunda = tipoNota == TipoComprobante.NotaCredito ? 'C' : 'D';
        return $"{inicial}{segunda}01";
    }

    private static (List<DetalleNota> Lineas, string? Error) ConstruirLineas(
        TipoComprobante tipoNota, string codigoMotivo, Comprobante afectado, EmitirNotaRequest request, decimal porcentajeIgv)
    {
        if (tipoNota == TipoComprobante.NotaDebito)
        {
            return LineaDebito(request, porcentajeIgv);
        }

        return CatalogosSunat.EsNotaCreditoTotal(codigoMotivo)
            ? LineasDevolucionTotal(afectado)
            : LineasDevolucionPorItem(afectado, request);
    }

    /// <summary>Nota de débito por monto: una sola línea con el importe adicional.</summary>
    private static (List<DetalleNota>, string?) LineaDebito(EmitirNotaRequest request, decimal porcentajeIgv)
    {
        if (request.MontoDebito is not { } monto || monto <= 0m)
        {
            return ([], "La nota de débito necesita un monto mayor a 0.");
        }

        decimal valorVenta, igv;
        var afectacion = request.DebitoGravado ? TipoAfectacionIgv.Gravado : TipoAfectacionIgv.Inafecto;
        if (request.DebitoGravado)
        {
            valorVenta = decimal.Round(monto / (1 + porcentajeIgv / 100m), 2, MidpointRounding.AwayFromZero);
            igv = decimal.Round(monto - valorVenta, 2, MidpointRounding.AwayFromZero);
        }
        else
        {
            valorVenta = decimal.Round(monto, 2, MidpointRounding.AwayFromZero);
            igv = 0m;
        }

        var linea = new DetalleNota
        {
            Descripcion = "CARGO ADICIONAL",
            CodigoUnidad = CatalogosSunat.UnidadServicio,
            Cantidad = 1m,
            TipoAfectacionIgv = afectacion,
            ValorVenta = valorVenta,
            Igv = igv,
            PorcentajeIgv = request.DebitoGravado ? porcentajeIgv : 0m
        };
        return ([linea], null);
    }

    /// <summary>
    /// Nota de crédito total (01/02/06): reproduce todas las líneas del comprobante afectado.
    /// Si el comprobante tiene descuento global (SUNAT código 02), prorratea la rebaja sobre las
    /// líneas gravadas porque SUNAT (regla 3277 en CreditNote UBL 2.1) exige que la suma de las
    /// líneas gravadas coincida directamente con TaxSubtotal[1000]/TaxableAmount.
    /// </summary>
    private static (List<DetalleNota>, string?) LineasDevolucionTotal(Comprobante afectado)
    {
        var detalles = afectado.Venta!.Detalles.Where(d => d.Activo && d.Cantidad > 0)
            .OrderBy(d => d.FechaCreacion).ThenBy(d => d.Id).ToList();
        if (detalles.Count == 0)
        {
            return ([], "El comprobante afectado no tiene líneas.");
        }

        var pares = detalles.Select(d => (Detalle: d, Linea: LineaDesdeDetalle(d, d.Cantidad))).ToList();
        if (afectado.MontoDescuentoGlobal <= 0m)
        {
            return (pares.Select(p => p.Linea).ToList(), null);
        }

        if (afectado.MontoDescuentoBase <= 0m || afectado.MontoDescuentoIgv < 0m)
        {
            return ([], "Los importes congelados del descuento global en el comprobante afectado no son consistentes.");
        }

        var gravadas = pares.Where(p => p.Linea.TipoAfectacionIgv == TipoAfectacionIgv.Gravado && p.Linea.ValorVenta > 0m).ToList();
        var baseBruta = gravadas.Sum(p => p.Linea.ValorVenta);
        var igvBruto = gravadas.Sum(p => p.Linea.Igv);
        if (gravadas.Count == 0 || afectado.MontoDescuentoBase >= baseBruta || afectado.MontoDescuentoIgv > igvBruto)
        {
            return ([], "Los importes congelados del descuento global superan las operaciones gravadas del comprobante afectado.");
        }

        var prorrateoBase = DescuentoGlobalCalculator.ProrratearDescuentoBasePorLinea(detalles, afectado.MontoDescuentoBase);
        foreach (var (detalle, linea) in gravadas)
        {
            if (prorrateoBase.TryGetValue(detalle.Id, out var parteBase))
            {
                linea.ValorVenta = decimal.Round(linea.ValorVenta - parteBase, 2, MidpointRounding.AwayFromZero);
            }
        }

        // Evita líneas gravadas en 0.00 tras el prorrateo tomando el céntimo de la mayor con holgura.
        foreach (var (_, linea) in gravadas.Where(p => p.Linea.ValorVenta < 0.01m))
        {
            var faltante = decimal.Round(0.01m - linea.ValorVenta, 2, MidpointRounding.AwayFromZero);
            var donante = gravadas.OrderByDescending(p => p.Linea.ValorVenta).FirstOrDefault(p => p.Linea.ValorVenta - faltante >= 0.01m).Linea;
            if (donante is null)
            {
                return ([], "No se pudo prorratear el descuento global entre las líneas de la nota de crédito sin dejar una línea en cero.");
            }
            donante.ValorVenta = decimal.Round(donante.ValorVenta - faltante, 2, MidpointRounding.AwayFromZero);
            linea.ValorVenta = 0.01m;
        }

        var igvNetoObjetivo = decimal.Round(igvBruto - afectado.MontoDescuentoIgv, 2, MidpointRounding.AwayFromZero);
        decimal sumaIgv = 0m;
        foreach (var (_, linea) in gravadas)
        {
            linea.Igv = decimal.Round(linea.ValorVenta * (linea.PorcentajeIgv / 100m), 2, MidpointRounding.AwayFromZero);
            sumaIgv = decimal.Round(sumaIgv + linea.Igv, 2, MidpointRounding.AwayFromZero);
        }

        var residuoIgv = decimal.Round(igvNetoObjetivo - sumaIgv, 2, MidpointRounding.AwayFromZero);
        if (residuoIgv != 0m)
        {
            var mayor = gravadas.OrderByDescending(p => p.Linea.ValorVenta).First().Linea;
            mayor.Igv = decimal.Round(mayor.Igv + residuoIgv, 2, MidpointRounding.AwayFromZero);
        }

        var lineas = pares.Select(p => p.Linea).ToList();
        var totalNota = lineas.Where(l => !l.TipoAfectacionIgv.EsGratuita()).Sum(l => l.ValorVenta + l.Igv);
        if (Math.Abs(totalNota - afectado.Total) > 0.01m)
        {
            return ([], $"El total de la nota de crédito ({totalNota:0.00}) no coincide con el comprobante afectado ({afectado.Total:0.00}).");
        }

        return (lineas, null);
    }

    /// <summary>Nota de crédito por ítem (07): solo las líneas y cantidades devueltas.</summary>
    private static (List<DetalleNota>, string?) LineasDevolucionPorItem(Comprobante afectado, EmitirNotaRequest request)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            return ([], "La devolución por ítem (motivo 07) necesita al menos una línea con su cantidad.");
        }

        var porId = afectado.Venta!.Detalles.Where(d => d.Activo).ToDictionary(d => d.Id);
        var lineas = new List<DetalleNota>();
        foreach (var item in request.Items)
        {
            if (!porId.TryGetValue(item.DetalleVentaId, out var detalle))
            {
                return ([], "Una de las líneas a devolver no pertenece al comprobante afectado.");
            }
            if (item.Cantidad <= 0m || item.Cantidad > detalle.Cantidad)
            {
                return ([], $"La cantidad a devolver de una línea debe estar entre 1 y {detalle.Cantidad}.");
            }

            lineas.Add(LineaDesdeDetalle(detalle, item.Cantidad));
        }

        return (lineas, null);
    }

    /// <summary>
    /// Construye una línea de nota a partir de una línea de la venta, escalada a la cantidad
    /// devuelta y con la misma aritmética de IGV que usó la factura.
    /// </summary>
    private static DetalleNota LineaDesdeDetalle(DetalleVenta detalle, decimal cantidad)
    {
        var (valorVentaTotal, igvTotal, porcentaje) = MapeadorDocumentoElectronico.Montos(detalle);

        decimal valorVenta, igv;
        if (cantidad == detalle.Cantidad)
        {
            valorVenta = valorVentaTotal;
            igv = igvTotal;
        }
        else
        {
            valorVenta = decimal.Round(valorVentaTotal / detalle.Cantidad * cantidad, 2, MidpointRounding.AwayFromZero);
            igv = decimal.Round(igvTotal / detalle.Cantidad * cantidad, 2, MidpointRounding.AwayFromZero);
        }

        var esBien = MapeadorDocumentoElectronico.EsBien(detalle);
        return new DetalleNota
        {
            Descripcion = DescripcionLinea(detalle),
            CodigoInterno = detalle.Producto?.Codigo,
            CodigoProductoSunat = detalle.Producto?.CodigoProductoSunat,
            CodigoUnidad = esBien
                ? (string.IsNullOrWhiteSpace(detalle.Producto!.CodigoUnidadSunat) ? CatalogosSunat.UnidadBien : detalle.Producto.CodigoUnidadSunat.Trim())
                : CatalogosSunat.UnidadServicio,
            Cantidad = cantidad,
            TipoAfectacionIgv = detalle.TipoAfectacionIgv,
            ValorVenta = valorVenta,
            Igv = igv,
            PorcentajeIgv = porcentaje
        };
    }

    private static string DescripcionLinea(DetalleVenta detalle)
    {
        var texto = detalle.Producto?.Nombre
            ?? detalle.Servicio?.Nombre
            ?? detalle.TipoItem switch
            {
                TipoItemServicio.ManoDeObra => "MANO DE OBRA",
                TipoItemServicio.Terceros => "SERVICIO DE TERCEROS",
                TipoItemServicio.Servicio => "SERVICIO",
                _ => "REPUESTO"
            };
        texto = texto.Trim();
        return texto.Length <= 500 ? texto : texto[..500];
    }
}

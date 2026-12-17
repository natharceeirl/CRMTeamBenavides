using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services;

/// <summary>
/// Configuración extensible de límites de descuento global por rol.
/// Inicialmente sin topes para Gerencia/Admin (valores nulos = sin límite adicional).
/// </summary>
public sealed class PoliticaDescuentosOptions
{
    public const string Seccion = "Descuentos";

    public decimal? PorcentajeMaximoGlobal { get; set; }
    public decimal? MontoMaximoGlobal { get; set; }
    public Dictionary<string, LimiteDescuentoRol> LimitesPorRol { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class LimiteDescuentoRol
{
    public decimal? PorcentajeMaximo { get; set; }
    public decimal? MontoMaximo { get; set; }
}

/// <summary>
/// Evalúa topes configurables de descuento global sin acoplar el cálculo a una pantalla o rol fijo.
/// </summary>
public interface IPoliticaDescuentos
{
    /// <summary>Devuelve un mensaje de error si el descuento excede un tope configurado, o null si está permitido.</summary>
    string? ValidarLimite(TipoDescuento tipo, decimal valorIngresado, decimal montoConIgv, IReadOnlyCollection<string>? roles = null);
}

public sealed class PoliticaDescuentosPorDefecto : IPoliticaDescuentos
{
    public static readonly PoliticaDescuentosPorDefecto Instancia = new(new PoliticaDescuentosOptions());

    private readonly PoliticaDescuentosOptions _opciones;

    public PoliticaDescuentosPorDefecto(PoliticaDescuentosOptions opciones)
    {
        _opciones = opciones;
    }

    public string? ValidarLimite(TipoDescuento tipo, decimal valorIngresado, decimal montoConIgv, IReadOnlyCollection<string>? roles = null)
    {
        decimal? maxPorcentaje = _opciones.PorcentajeMaximoGlobal;
        decimal? maxMonto = _opciones.MontoMaximoGlobal;

        if (roles is { Count: > 0 } && _opciones.LimitesPorRol.Count > 0)
        {
            foreach (var rol in roles)
            {
                if (_opciones.LimitesPorRol.TryGetValue(rol, out var limite))
                {
                    if (limite.PorcentajeMaximo.HasValue && (!maxPorcentaje.HasValue || limite.PorcentajeMaximo.Value > maxPorcentaje.Value))
                    {
                        maxPorcentaje = limite.PorcentajeMaximo.Value;
                    }
                    if (limite.MontoMaximo.HasValue && (!maxMonto.HasValue || limite.MontoMaximo.Value > maxMonto.Value))
                    {
                        maxMonto = limite.MontoMaximo.Value;
                    }
                }
            }
        }

        if (tipo == TipoDescuento.Porcentaje && maxPorcentaje.HasValue && valorIngresado > maxPorcentaje.Value)
        {
            return $"El descuento porcentual ({valorIngresado:0.##} %) supera el máximo permitido ({maxPorcentaje.Value:0.##} %).";
        }

        if (maxMonto.HasValue && montoConIgv > maxMonto.Value)
        {
            return $"El monto del descuento (S/ {montoConIgv:0.00}) supera el máximo permitido (S/ {maxMonto.Value:0.00}).";
        }

        return null;
    }
}

/// <summary>Totales brutos de una venta sumados directamente desde sus detalles activos (antes de descuento global).</summary>
public readonly record struct TotalesBrutosVenta(
    decimal SubtotalGravadoBruto,
    decimal SubtotalExonerado,
    decimal SubtotalInafecto,
    decimal SubtotalGratuito,
    decimal IgvBruto,
    decimal PorcentajeIgv)
{
    public decimal TotalGravadoBruto => Redondear(SubtotalGravadoBruto + IgvBruto);
    public decimal TotalBruto => Redondear(TotalGravadoBruto + SubtotalExonerado + SubtotalInafecto);

    public static TotalesBrutosVenta DesdeDetalles(IEnumerable<DetalleVenta> detalles, decimal porcentajeIgvDefecto)
    {
        decimal gravado = 0m;
        decimal exonerado = 0m;
        decimal inafecto = 0m;
        decimal gratuito = 0m;
        decimal igv = 0m;
        decimal? tasaGravada = null;

        foreach (var det in detalles)
        {
            if (!det.Activo) continue;

            if (det.TipoAfectacionIgv.EsGratuita())
            {
                gratuito += det.ValorReferencial;
                continue;
            }

            switch (det.TipoAfectacionIgv)
            {
                case TipoAfectacionIgv.Gravado:
                    gravado += det.SubtotalGravado;
                    igv += det.MontoIgv;
                    tasaGravada ??= det.PorcentajeIgvAplicado;
                    break;
                case TipoAfectacionIgv.Exonerado:
                    exonerado += det.Total;
                    break;
                case TipoAfectacionIgv.Inafecto:
                    inafecto += det.Total;
                    break;
            }
        }

        return new TotalesBrutosVenta(
            Redondear(gravado),
            Redondear(exonerado),
            Redondear(inafecto),
            Redondear(gratuito),
            Redondear(igv),
            tasaGravada ?? porcentajeIgvDefecto);
    }

    internal static decimal Redondear(decimal valor) => decimal.Round(valor, 2, MidpointRounding.AwayFromZero);
}

public readonly record struct SolicitudDescuentoGlobal(
    TipoDescuento Tipo,
    decimal? Valor,
    string? Motivo)
{
    public static readonly SolicitudDescuentoGlobal Ninguno = new(TipoDescuento.Ninguno, null, null);
}

public sealed record ResultadoCalculoDescuento(
    decimal SubtotalGravadoBruto,
    decimal SubtotalGravadoNeto,
    decimal SubtotalExonerado,
    decimal SubtotalInafecto,
    decimal SubtotalGratuito,
    decimal IgvBruto,
    decimal MontoIgvNeto,
    decimal TotalBruto,
    decimal TotalNeto,
    TipoDescuento TipoDescuento,
    decimal? ValorDescuento,
    decimal MontoDescuento,
    decimal MontoDescuentoBase,
    decimal MontoDescuentoIgv,
    decimal? FactorDescuentoSunat,
    decimal? PorcentajeIgvAplicado,
    string? CodigoDescuentoSunat,
    string? MotivoNormalizado)
{
    public bool TieneDescuento => TipoDescuento != TipoDescuento.Ninguno && MontoDescuento > 0m;
}

/// <summary>
/// Fuente única de verdad para el cálculo del descuento global en cotizaciones y ventas.
/// Implementa SUNAT Catálogo 53 código 02: el descuento afecta únicamente la base imponible gravada y su IGV.
/// Las operaciones exoneradas, inafectas y gratuitas permanecen intactas.
/// El monto fijo se ingresa con IGV incluido; el porcentaje se aplica sobre el total gravado con IGV.
/// Siempre calcula a partir de los importes brutos de las líneas para impedir la doble aplicación.
/// </summary>
public static class DescuentoGlobalCalculator
{
    /// <summary>SUNAT Catálogo 53: descuento global que afecta la base imponible del IGV.</summary>
    public const string CodigoSunatAfectaBase = "02";

    public const int LongitudMaximaMotivo = 500;

    public static ServiceResult<ResultadoCalculoDescuento> Calcular(
        TotalesBrutosVenta brutos,
        SolicitudDescuentoGlobal solicitud,
        IPoliticaDescuentos? politica = null,
        IReadOnlyCollection<string>? roles = null)
    {
        var baseBruta = TotalesBrutosVenta.Redondear(brutos.SubtotalGravadoBruto);
        var exonerado = TotalesBrutosVenta.Redondear(brutos.SubtotalExonerado);
        var inafecto = TotalesBrutosVenta.Redondear(brutos.SubtotalInafecto);
        var gratuito = TotalesBrutosVenta.Redondear(brutos.SubtotalGratuito);
        var igvBruto = TotalesBrutosVenta.Redondear(brutos.IgvBruto);
        var totalGravadoBruto = TotalesBrutosVenta.Redondear(baseBruta + igvBruto);
        var totalBruto = TotalesBrutosVenta.Redondear(totalGravadoBruto + exonerado + inafecto);

        if (!Enum.IsDefined(solicitud.Tipo))
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid("El tipo de descuento indicado no es válido.");
        }

        if (solicitud.Tipo == TipoDescuento.Ninguno)
        {
            if (solicitud.Valor.HasValue && solicitud.Valor.Value != 0m)
            {
                return ServiceResult<ResultadoCalculoDescuento>.Invalid(
                    "Selecciona el tipo de descuento (monto fijo o porcentaje) para aplicar un valor.");
            }

            return ServiceResult<ResultadoCalculoDescuento>.Success(new ResultadoCalculoDescuento(
                SubtotalGravadoBruto: baseBruta,
                SubtotalGravadoNeto: baseBruta,
                SubtotalExonerado: exonerado,
                SubtotalInafecto: inafecto,
                SubtotalGratuito: gratuito,
                IgvBruto: igvBruto,
                MontoIgvNeto: igvBruto,
                TotalBruto: totalBruto,
                TotalNeto: totalBruto,
                TipoDescuento: TipoDescuento.Ninguno,
                ValorDescuento: null,
                MontoDescuento: 0m,
                MontoDescuentoBase: 0m,
                MontoDescuentoIgv: 0m,
                FactorDescuentoSunat: null,
                PorcentajeIgvAplicado: null,
                CodigoDescuentoSunat: null,
                MotivoNormalizado: null));
        }

        if (!solicitud.Valor.HasValue || solicitud.Valor.Value <= 0m)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid("El valor del descuento debe ser mayor a 0.");
        }

        var motivo = solicitud.Motivo?.Trim();
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid("Debes registrar el motivo del descuento.");
        }

        if (motivo.Length > LongitudMaximaMotivo)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid(
                $"El motivo del descuento no puede superar los {LongitudMaximaMotivo} caracteres.");
        }

        if (totalGravadoBruto <= 0m || baseBruta <= 0m)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid(
                "El descuento global (SUNAT código 02) solo puede aplicarse cuando la venta tiene ítems gravados.");
        }

        var valorNormalizado = TotalesBrutosVenta.Redondear(solicitud.Valor.Value);
        if (valorNormalizado <= 0m)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid("El valor del descuento debe ser mayor a 0.");
        }

        decimal montoDescuento;
        if (solicitud.Tipo == TipoDescuento.Porcentaje)
        {
            if (valorNormalizado >= 100m)
            {
                return ServiceResult<ResultadoCalculoDescuento>.Invalid(
                    "El descuento porcentual debe ser menor al 100 %. Para no cobrar un ítem, regístralo como operación gratuita.");
            }

            // En ventas mixtas, el porcentaje se aplica únicamente sobre la parte gravada (estándar SUNAT código 02).
            montoDescuento = TotalesBrutosVenta.Redondear(totalGravadoBruto * valorNormalizado / 100m);
        }
        else
        {
            // Monto fijo ingresado con IGV incluido: reduce exactamente ese monto del total gravado.
            montoDescuento = valorNormalizado;
        }

        if (montoDescuento <= 0m)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid(
                "El descuento calculado resulta en S/ 0.00; ingresa un valor mayor.");
        }

        if (montoDescuento >= totalGravadoBruto)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid(
                $"El descuento global (S/ {montoDescuento:0.00}) debe ser menor al total gravado (S/ {totalGravadoBruto:0.00}). " +
                "Para no cobrar un ítem, regístralo como operación gratuita.");
        }

        var errorPolitica = (politica ?? PoliticaDescuentosPorDefecto.Instancia)
            .ValidarLimite(solicitud.Tipo, valorNormalizado, montoDescuento, roles);
        if (errorPolitica is not null)
        {
            return ServiceResult<ResultadoCalculoDescuento>.Invalid(errorPolitica);
        }

        var tasaIgv = brutos.PorcentajeIgv < 0m ? 0m : TotalesBrutosVenta.Redondear(brutos.PorcentajeIgv);
        var totalGravadoNeto = TotalesBrutosVenta.Redondear(totalGravadoBruto - montoDescuento);

        // Se descompone desde el total gravado neto (igual que PrecioLista.QuitarIgv) para que
        // BaseNeta + IgvNeto == TotalGravadoNeto y BaseNeta * tasaIgv coincida con IgvNeto al céntimo.
        decimal baseNeta;
        decimal igvNeto;
        if (igvBruto <= 0m || tasaIgv <= 0m)
        {
            baseNeta = totalGravadoNeto;
            igvNeto = 0m;
        }
        else
        {
            baseNeta = PrecioLista.QuitarIgv(totalGravadoNeto, tasaIgv);
            if (baseNeta > baseBruta) baseNeta = baseBruta;
            if (baseNeta < 0.01m) baseNeta = Math.Min(0.01m, totalGravadoNeto);

            igvNeto = TotalesBrutosVenta.Redondear(totalGravadoNeto - baseNeta);
            if (igvNeto > igvBruto)
            {
                igvNeto = igvBruto;
                baseNeta = TotalesBrutosVenta.Redondear(totalGravadoNeto - igvNeto);
            }
            else if (igvNeto < 0m)
            {
                igvNeto = 0m;
                baseNeta = totalGravadoNeto;
            }
        }

        var descuentoBase = TotalesBrutosVenta.Redondear(baseBruta - baseNeta);
        var descuentoIgv = TotalesBrutosVenta.Redondear(igvBruto - igvNeto);
        var factorSunat = decimal.Round(descuentoBase / baseBruta, 5, MidpointRounding.AwayFromZero);
        var totalNeto = TotalesBrutosVenta.Redondear(totalGravadoNeto + exonerado + inafecto);

        return ServiceResult<ResultadoCalculoDescuento>.Success(new ResultadoCalculoDescuento(
            SubtotalGravadoBruto: baseBruta,
            SubtotalGravadoNeto: baseNeta,
            SubtotalExonerado: exonerado,
            SubtotalInafecto: inafecto,
            SubtotalGratuito: gratuito,
            IgvBruto: igvBruto,
            MontoIgvNeto: igvNeto,
            TotalBruto: totalBruto,
            TotalNeto: totalNeto,
            TipoDescuento: solicitud.Tipo,
            ValorDescuento: valorNormalizado,
            MontoDescuento: montoDescuento,
            MontoDescuentoBase: descuentoBase,
            MontoDescuentoIgv: descuentoIgv,
            FactorDescuentoSunat: factorSunat,
            PorcentajeIgvAplicado: tasaIgv,
            CodigoDescuentoSunat: CodigoSunatAfectaBase,
            MotivoNormalizado: motivo));
    }

    public static void AplicarAVenta(
        Venta venta,
        ResultadoCalculoDescuento resultado,
        Guid? usuarioId,
        DateTime ahoraUtc,
        bool actualizarAuditoria)
    {
        venta.SubtotalGravado = resultado.SubtotalGravadoNeto;
        venta.SubtotalExonerado = resultado.SubtotalExonerado;
        venta.SubtotalInafecto = resultado.SubtotalInafecto;
        venta.SubtotalGratuito = resultado.SubtotalGratuito;
        venta.MontoIgv = resultado.MontoIgvNeto;
        venta.Total = resultado.TotalNeto;

        venta.TipoDescuento = resultado.TipoDescuento;
        venta.ValorDescuento = resultado.ValorDescuento;
        venta.SubtotalGravadoBruto = resultado.TieneDescuento ? resultado.SubtotalGravadoBruto : null;
        venta.MontoDescuento = resultado.MontoDescuento;
        venta.MontoDescuentoBase = resultado.MontoDescuentoBase;
        venta.MontoDescuentoIgv = resultado.MontoDescuentoIgv;
        venta.FactorDescuentoSunat = resultado.FactorDescuentoSunat;
        venta.PorcentajeIgvDescuento = resultado.PorcentajeIgvAplicado;
        venta.CodigoDescuentoSunat = resultado.CodigoDescuentoSunat;
        venta.MotivoDescuento = resultado.MotivoNormalizado;

        if (!resultado.TieneDescuento)
        {
            venta.DescuentoAplicadoPorId = null;
            venta.DescuentoAplicadoPor = null;
            venta.FechaDescuento = null;
        }
        else if (actualizarAuditoria)
        {
            if (venta.DescuentoAplicadoPorId != usuarioId)
            {
                venta.DescuentoAplicadoPor = null;
            }
            venta.DescuentoAplicadoPorId = usuarioId;
            venta.FechaDescuento = ahoraUtc;
        }
    }

    /// <summary>Congela el descuento global de la venta en el comprobante para futura emisión/refirma UBL 2.1.</summary>
    public static void CopiarAComprobante(Venta venta, Comprobante comprobante)
    {
        if (venta.MontoDescuento <= 0m)
        {
            comprobante.SubtotalGravadoBruto = null;
            comprobante.MontoDescuentoGlobal = 0m;
            comprobante.MontoDescuentoBase = 0m;
            comprobante.MontoDescuentoIgv = 0m;
            comprobante.FactorDescuentoSunat = null;
            comprobante.CodigoDescuentoSunat = null;
            comprobante.MotivoDescuento = null;
            return;
        }

        comprobante.SubtotalGravadoBruto = venta.SubtotalGravadoBruto ?? TotalesBrutosVenta.Redondear(venta.SubtotalGravado + venta.MontoDescuentoBase);
        comprobante.MontoDescuentoGlobal = venta.MontoDescuento;
        comprobante.MontoDescuentoBase = venta.MontoDescuentoBase;
        comprobante.MontoDescuentoIgv = venta.MontoDescuentoIgv;
        comprobante.FactorDescuentoSunat = venta.FactorDescuentoSunat;
        comprobante.CodigoDescuentoSunat = venta.CodigoDescuentoSunat ?? CodigoSunatAfectaBase;
        comprobante.MotivoDescuento = venta.MotivoDescuento;
    }

    /// <summary>
    /// Prorratea el descuento base (sin IGV) proporcionalmente entre las líneas gravadas activas
    /// para reportes de rentabilidad y desgloses por tipo/repuesto sin alterar las entidades persistidas.
    /// El ajuste de redondeo de céntimos se asigna a la línea gravada de mayor base.
    /// </summary>
    public static IReadOnlyDictionary<Guid, decimal> ProrratearDescuentoBasePorLinea(
        IEnumerable<DetalleVenta> detalles,
        decimal montoDescuentoBase)
    {
        var resultado = new Dictionary<Guid, decimal>();
        var descuento = TotalesBrutosVenta.Redondear(montoDescuentoBase);
        if (descuento <= 0m) return resultado;

        var gravadas = detalles
            .Where(d => d.Activo && d.TipoAfectacionIgv == TipoAfectacionIgv.Gravado && d.SubtotalGravado > 0m)
            .OrderByDescending(d => d.SubtotalGravado)
            .ThenBy(d => d.Id)
            .ToList();

        var totalBase = gravadas.Sum(d => d.SubtotalGravado);
        if (gravadas.Count == 0 || totalBase <= 0m) return resultado;

        decimal asignado = 0m;
        for (var i = 0; i < gravadas.Count; i++)
        {
            var linea = gravadas[i];
            decimal parte;
            if (i == gravadas.Count - 1)
            {
                parte = TotalesBrutosVenta.Redondear(descuento - asignado);
            }
            else
            {
                parte = TotalesBrutosVenta.Redondear(descuento * (linea.SubtotalGravado / totalBase));
            }

            if (parte < 0m) parte = 0m;
            if (parte > linea.SubtotalGravado) parte = linea.SubtotalGravado;

            resultado[linea.Id] = parte;
            asignado = TotalesBrutosVenta.Redondear(asignado + parte);
        }

        // Si el redondeo en la última línea dejó un residuo (por tope de SubtotalGravado), ajustarlo en la mayor con holgura.
        var residuo = TotalesBrutosVenta.Redondear(descuento - asignado);
        if (residuo != 0m)
        {
            foreach (var linea in gravadas)
            {
                var actual = resultado[linea.Id];
                var ajustado = TotalesBrutosVenta.Redondear(actual + residuo);
                if (ajustado >= 0m && ajustado <= linea.SubtotalGravado)
                {
                    resultado[linea.Id] = ajustado;
                    break;
                }
            }
        }

        return resultado;
    }
}

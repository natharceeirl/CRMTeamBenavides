using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Datos del emisor tal como van en el XML.</summary>
public sealed record EmisorDocumento(
    string Ruc,
    string RazonSocial,
    string? NombreComercial,
    string DireccionFiscal,
    string Ubigeo,
    string CodigoEstablecimiento);

/// <summary>Adquiriente: tipo de documento del catálogo 06, número y nombre.</summary>
public sealed record ReceptorDocumento(
    string TipoDocumento,
    string NumeroDocumento,
    string RazonSocial,
    string? Direccion);

/// <summary>
/// Línea del comprobante. En una línea gratuita, <see cref="ValorVenta"/> e <see cref="Igv"/>
/// son los referenciales: lo que se habría cobrado, que no entra al total.
/// </summary>
public sealed record LineaDocumento
{
    public required int Orden { get; init; }
    public required string Descripcion { get; init; }
    public string? CodigoInterno { get; init; }
    public string? CodigoProductoSunat { get; init; }
    public string? PlacaVehiculo { get; init; }
    public required string CodigoUnidad { get; init; }
    public required decimal Cantidad { get; init; }
    public required TipoAfectacionIgv Afectacion { get; init; }

    /// <summary>Valor de venta de la línea, sin IGV.</summary>
    public required decimal ValorVenta { get; init; }

    public required decimal Igv { get; init; }
    public required decimal PorcentajeIgv { get; init; }

    public bool EsGratuita => Afectacion.EsGratuita();

    /// <summary>Valor unitario sin IGV (hasta 10 decimales).</summary>
    public decimal ValorUnitario => decimal.Round(ValorVenta / Cantidad, 10, MidpointRounding.AwayFromZero);

    /// <summary>Precio unitario con IGV (hasta 10 decimales).</summary>
    public decimal PrecioUnitario => decimal.Round((ValorVenta + Igv) / Cantidad, 10, MidpointRounding.AwayFromZero);
}

/// <summary>Descuento global SUNAT (catálogo 53) congelado al emitir el comprobante.</summary>
public sealed record DescuentoGlobalDocumento(
    string Codigo,
    decimal BaseBruta,
    decimal Factor,
    decimal MontoBase,
    decimal MontoIgv,
    decimal MontoConIgv,
    string? Motivo = null);

/// <summary>Totales del comprobante, sumados de sus líneas (netos si hay descuento global código 02).</summary>
public sealed record TotalesDocumento(
    decimal Gravadas,
    decimal Exoneradas,
    decimal Inafectas,
    decimal Gratuitas,
    decimal IgvGratuitas,
    decimal Igv)
{
    /// <summary>Valor de venta: lo cobrado sin IGV (sin las gratuitas).</summary>
    public decimal ValorVenta => Gravadas + Exoneradas + Inafectas;

    /// <summary>Importe total a pagar.</summary>
    public decimal ImporteTotal => ValorVenta + Igv;

    public static TotalesDocumento Calcular(IEnumerable<LineaDocumento> lineas, DescuentoGlobalDocumento? descuentoGlobal = null)
    {
        decimal gravadas = 0, exoneradas = 0, inafectas = 0, gratuitas = 0, igvGratuitas = 0, igv = 0;
        foreach (var linea in lineas)
        {
            if (linea.EsGratuita)
            {
                gratuitas += linea.ValorVenta;
                igvGratuitas += linea.Igv;
                continue;
            }

            switch (linea.Afectacion)
            {
                case TipoAfectacionIgv.Gravado:
                    gravadas += linea.ValorVenta;
                    igv += linea.Igv;
                    break;
                case TipoAfectacionIgv.Exonerado:
                    exoneradas += linea.ValorVenta;
                    break;
                case TipoAfectacionIgv.Inafecto:
                    inafectas += linea.ValorVenta;
                    break;
            }
        }

        if (descuentoGlobal is not null && (descuentoGlobal.MontoBase != 0m || descuentoGlobal.MontoIgv != 0m))
        {
            gravadas = decimal.Round(gravadas - descuentoGlobal.MontoBase, 2, MidpointRounding.AwayFromZero);
            igv = decimal.Round(igv - descuentoGlobal.MontoIgv, 2, MidpointRounding.AwayFromZero);
        }

        return new TotalesDocumento(gravadas, exoneradas, inafectas, gratuitas, igvGratuitas, igv);
    }
}

/// <summary>Datos de la detracción congelados al emitir el comprobante.</summary>
public sealed record DetraccionDocumento(
    string CodigoBienServicio, decimal Porcentaje, decimal Monto, string CuentaBanco, string MedioPagoCodigo);

/// <summary>Cuota del comprobante al crédito, con su monto y vencimiento originales.</summary>
public sealed record CuotaDocumento(int Numero, decimal Monto, DateOnly FechaVencimiento);

/// <summary>Comprobante listo para pasar a XML UBL 2.1, sin dependencias de EF.</summary>
public sealed record DocumentoElectronico
{
    public required TipoComprobante Tipo { get; init; }
    public required string Serie { get; init; }
    public required int Correlativo { get; init; }

    /// <summary>Fecha y hora de emisión en hora de Perú.</summary>
    public required DateTime FechaEmision { get; init; }

    public required string Moneda { get; init; }
    public required EmisorDocumento Emisor { get; init; }
    public required ReceptorDocumento Receptor { get; init; }
    public required IReadOnlyList<LineaDocumento> Lineas { get; init; }
    public string? NumeroOrdenServicio { get; init; }

    public string CodigoTipoOperacion { get; init; } = CatalogosSunat.OperacionVentaInterna;
    public DescuentoGlobalDocumento? DescuentoGlobal { get; init; }
    public DetraccionDocumento? Detraccion { get; init; }
    public CondicionPagoComprobante CondicionPago { get; init; } = CondicionPagoComprobante.Contado;
    public decimal? MontoNetoPendiente { get; init; }
    public IReadOnlyList<CuotaDocumento> Cuotas { get; init; } = [];

    public string CodigoTipoDocumento => CatalogosSunat.CodigoTipoDocumento(Tipo);

    /// <summary>Serie y correlativo sin ceros a la izquierda: «F001-1».</summary>
    public string Numeracion => $"{Serie}-{Correlativo}";

    public TotalesDocumento Totales => TotalesDocumento.Calcular(Lineas, DescuentoGlobal);
}

using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Nota de crédito o débito lista para pasar a XML UBL 2.1 (CreditNote / DebitNote), sin
/// dependencias de EF. Reutiliza <see cref="LineaDocumento"/> y <see cref="TotalesDocumento"/>
/// de la factura; agrega el motivo (catálogo 09 / 10) y el comprobante afectado.
/// </summary>
public sealed record DocumentoNota
{
    /// <summary><see cref="TipoComprobante.NotaCredito"/> o <see cref="TipoComprobante.NotaDebito"/>.</summary>
    public required TipoComprobante Tipo { get; init; }
    public required string Serie { get; init; }
    public required int Correlativo { get; init; }

    /// <summary>Fecha y hora de emisión en hora de Perú.</summary>
    public required DateTime FechaEmision { get; init; }

    public required string Moneda { get; init; }
    public required EmisorDocumento Emisor { get; init; }
    public required ReceptorDocumento Receptor { get; init; }
    public required IReadOnlyList<LineaDocumento> Lineas { get; init; }

    /// <summary>Código del motivo: catálogo 09 (nota de crédito) o 10 (nota de débito).</summary>
    public required string CodigoMotivo { get; init; }
    public required string DescripcionMotivo { get; init; }

    /// <summary>Tipo del documento afectado (catálogo 01): 01 factura, 03 boleta.</summary>
    public required string TipoDocumentoAfectado { get; init; }

    /// <summary>Serie-número del documento afectado: «F001-123».</summary>
    public required string NumeracionAfectada { get; init; }

    public string CodigoTipoDocumento => CatalogosSunat.CodigoTipoDocumento(Tipo);

    /// <summary>Serie y correlativo de la nota, sin ceros a la izquierda: «FC01-1».</summary>
    public string Numeracion => $"{Serie}-{Correlativo}";

    public TotalesDocumento Totales => TotalesDocumento.Calcular(Lineas);
}

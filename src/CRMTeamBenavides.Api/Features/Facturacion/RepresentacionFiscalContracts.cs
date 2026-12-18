namespace CRMTeamBenavides.Api.Features.Facturacion;

public sealed record ParteRepresentacionFiscal(
    string TipoDocumento, string NumeroDocumento, string RazonSocial, string? Direccion);

public sealed record LineaRepresentacionFiscal(
    string Descripcion, string Cantidad, string? Unidad, string? Placa,
    decimal PrecioUnitario, decimal Igv, decimal Importe, bool EsGratuita);

public sealed record CuotaRepresentacionFiscal(string Numero, string Vencimiento, decimal Importe);

public sealed record DetraccionRepresentacionFiscal(string Codigo, decimal Tasa, decimal Importe, string Cuenta);

public sealed record DescuentoRepresentacionFiscal(
    string Codigo, decimal BaseBruta, decimal Factor, decimal MontoBase, decimal MontoIgv, decimal MontoConIgv);

public sealed record RepresentacionFiscalResponse(
    string TipoDocumento, string Serie, string Numero, string FechaEmision, string Moneda,
    ParteRepresentacionFiscal Emisor, ParteRepresentacionFiscal Receptor, string? NumeroOrdenServicio,
    IReadOnlyList<LineaRepresentacionFiscal> Lineas, decimal Gravadas, decimal Exoneradas, decimal Inafectas,
    decimal Gratuitas, string Igv, string Total, string ImporteEnLetras, string FormaPago,
    decimal? NetoPendiente, IReadOnlyList<CuotaRepresentacionFiscal> Cuotas,
    DetraccionRepresentacionFiscal? Detraccion, string DigestValue, string? EstadoDocumento,
    DescuentoRepresentacionFiscal? DescuentoGlobal = null);

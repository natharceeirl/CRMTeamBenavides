using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Features.Ventas;

public record CreateVentaRequest(
    Guid ClienteId,
    Guid? OrdenServicioId = null,
    List<CreateDetalleVentaRequest>? Detalles = null,
    bool EsCotizacion = false,
    bool ReportarAYamaha = false,
    TipoDescuento? TipoDescuento = null,
    decimal? ValorDescuento = null,
    string? MotivoDescuento = null);

public record CreateDetalleVentaRequest(
    Guid ProductoId,
    int Cantidad,
    decimal? PrecioUnitario = null,
    decimal? Descuento = null,
    TipoAfectacionIgv? TipoAfectacionIgv = null,
    // Si el producto es un vehículo: la moto exacta de cada unidad, por su serie.
    List<Guid>? UnidadesInventarioIds = null);

public record ActualizarVentaRequest(
    List<CreateDetalleVentaRequest> Detalles,
    string? Observaciones = null,
    bool? ReportarAYamaha = null,
    // Nulo = conservar el descuento global actual de la venta/cotización; Ninguno = quitarlo.
    TipoDescuento? TipoDescuento = null,
    decimal? ValorDescuento = null,
    string? MotivoDescuento = null);

public record AplicarDescuentoVentaRequest(
    TipoDescuento TipoDescuento,
    decimal? ValorDescuento = null,
    string? MotivoDescuento = null);

public record ActualizarReportarYamahaRequest(
    bool ReportarAYamaha);

public record ActualizarDeclaracionRequest(
    bool Declarada);

public record VentaResponse(
    Guid Id,
    Guid ClienteId,
    string ClienteNombre,
    Guid? OrdenServicioId,
    string Estado,
    int EstadoId,
    DateTime Fecha,
    decimal Total,
    int CantidadItems,
    bool Activo,
    decimal SubtotalGravado = 0m,
    decimal SubtotalExonerado = 0m,
    decimal SubtotalInafecto = 0m,
    decimal MontoIgv = 0m,
    decimal TotalPagado = 0m,
    decimal Saldo = 0m,
    string EstadoPago = "Pendiente",
    string EstadoComprobante = "Pendiente",
    int EstadoAprobacionGerenciaId = 0,
    string EstadoAprobacionGerencia = "NoAplica",
    string? NumeroOrdenServicio = null,
    // Op. gratuitas: lo que valen las líneas gratuitas, con IGV. No se suma al total.
    decimal SubtotalGratuito = 0m,
    bool ReportarAYamaha = false,
    bool Declarada = false,
    // Ajuste de cuentas por cobrar por notas (+ND / −NC); no altera el Total ni las cuotas.
    decimal AjusteNotas = 0m,
    // Descuento global persistido (SUNAT Catálogo 53 código 02: afecta solo base gravada e IGV).
    decimal SubtotalBruto = 0m,
    decimal? SubtotalGravadoBruto = null,
    string TipoDescuento = "Ninguno",
    int TipoDescuentoId = 0,
    decimal? ValorDescuento = null,
    decimal MontoDescuento = 0m,
    decimal MontoDescuentoBase = 0m,
    decimal MontoDescuentoIgv = 0m,
    string? CodigoDescuentoSunat = null,
    string? MotivoDescuento = null,
    Guid? DescuentoAplicadoPorId = null,
    string? DescuentoAplicadoPorNombre = null,
    DateTime? FechaDescuento = null);

public record VentaDetalleResponse(
    Guid Id,
    Guid ClienteId,
    string ClienteNombre,
    string? ClienteDocumento,
    string? ClienteTelefono,
    Guid? OrdenServicioId,
    string Estado,
    int EstadoId,
    DateTime Fecha,
    decimal Total,
    List<DetalleVentaResponse> Detalles,
    bool Activo,
    ComprobanteResponse? Comprobante = null,
    decimal SubtotalGravado = 0m,
    decimal SubtotalExonerado = 0m,
    decimal SubtotalInafecto = 0m,
    decimal MontoIgv = 0m,
    decimal TotalPagado = 0m,
    decimal Saldo = 0m,
    string EstadoPago = "Pendiente",
    List<PagoResponse>? Pagos = null,
    string EstadoComprobante = "Pendiente",
    int EstadoAprobacionGerenciaId = 0,
    string EstadoAprobacionGerencia = "NoAplica",
    string? NumeroOrdenServicio = null,
    // Op. gratuitas: lo que valen las líneas gratuitas, con IGV. No se suma al total.
    decimal SubtotalGratuito = 0m,
    bool ReportarAYamaha = false,
    bool Declarada = false,
    // Ajuste de cuentas por cobrar por notas (+ND / −NC); no altera el Total ni las cuotas.
    decimal AjusteNotas = 0m,
    // Descuento global persistido (SUNAT Catálogo 53 código 02: afecta solo base gravada e IGV).
    decimal SubtotalBruto = 0m,
    decimal? SubtotalGravadoBruto = null,
    string TipoDescuento = "Ninguno",
    int TipoDescuentoId = 0,
    decimal? ValorDescuento = null,
    decimal MontoDescuento = 0m,
    decimal MontoDescuentoBase = 0m,
    decimal MontoDescuentoIgv = 0m,
    decimal? FactorDescuentoSunat = null,
    decimal? PorcentajeIgvDescuento = null,
    string? CodigoDescuentoSunat = null,
    string? MotivoDescuento = null,
    Guid? DescuentoAplicadoPorId = null,
    string? DescuentoAplicadoPorNombre = null,
    DateTime? FechaDescuento = null);

public record DetalleVentaResponse(
    Guid Id,
    Guid? ProductoId,
    string? ProductoCodigo,
    string ProductoNombre,
    int Cantidad,
    decimal PrecioUnitario,
    decimal Subtotal,
    int TipoItem = 0,
    string? TipoItemNombre = "Repuesto",
    Guid? ServicioId = null,
    decimal CostoUnitarioHistorico = 0m,
    int TipoAfectacionIgv = 0,
    string? TipoAfectacionIgvNombre = "Gravado",
    decimal SubtotalGravado = 0m,
    decimal PorcentajeIgvAplicado = 18m,
    decimal MontoIgv = 0m,
    decimal Total = 0m,
    decimal? PrecioUnitarioConIgv = null,
    List<Guid>? UnidadesInventarioIds = null,
    List<string>? Series = null,
    // Lo que se habría cobrado si la línea es gratuita; 0 si se cobra.
    decimal ValorReferencial = 0m);

public record ComprobanteResponse(
    Guid Id,
    Guid VentaId,
    string Tipo,
    string? Serie,
    string? Numero,
    string Estado,
    DateTime FechaCreacion,
    bool Activo,
    decimal SubtotalGravado = 0m,
    decimal SubtotalExonerado = 0m,
    decimal SubtotalInafecto = 0m,
    decimal PorcentajeIgv = 18m,
    decimal MontoIgv = 0m,
    decimal Total = 0m,
    string? MetodoPagoPrincipal = null,
    string? Observaciones = null,
    Guid? OrdenServicioId = null,
    // Op. gratuitas: lo que valen las líneas gratuitas, con IGV. No se suma al total.
    decimal SubtotalGratuito = 0m,
    // Facturación electrónica: NoEnviado, Firmado, EnColaEnvio, TicketPendiente, Aceptado…
    string? EstadoSunat = null,
    string? SunatDescripcion = null,
    string? CondicionPago = null,
    bool TieneDetraccion = false,
    decimal? DetraccionMonto = null,
    decimal? DetraccionPorcentaje = null,
    string? DetraccionCuentaBanco = null,
    string? DetraccionMedioPagoCodigo = null,
    string? CodigoTipoOperacion = null,
    decimal? MontoNetoPendiente = null,
    IReadOnlyList<CuotaComprobanteResponse>? Cuotas = null,
    decimal? SubtotalGravadoBruto = null,
    decimal MontoDescuentoGlobal = 0m,
    decimal MontoDescuentoBase = 0m,
    decimal MontoDescuentoIgv = 0m,
    decimal? FactorDescuentoSunat = null,
    string? CodigoDescuentoSunat = null,
    string? MotivoDescuento = null);

public record CuotaComprobanteResponse(int Numero, decimal Monto, DateOnly FechaVencimiento);

public record RegistrarComprobanteRequest(
    string Tipo,
    string? Serie = null,
    string? Numero = null,
    string? MetodoPagoPrincipal = null,
    string? Observaciones = null,
    bool TieneDetraccion = false,
    CondicionPagoComprobante CondicionPago = CondicionPagoComprobante.Contado,
    IReadOnlyList<CuotaComprobanteRequest>? Cuotas = null,
    // Código del Catálogo 54 elegido; si viene vacío se usa "020" por defecto.
    string? DetraccionCodigoBienServicio = null);

public record CuotaComprobanteRequest(int Numero, decimal Monto, DateOnly FechaVencimiento);

public record MetodoPagoResponse(
    Guid Id,
    string Codigo,
    string Nombre,
    bool Activo);

public record RegistrarPagoRequest(
    decimal Monto,
    Guid MetodoPagoId,
    string? Referencia = null,
    bool EsAnticipo = false,
    string? Observaciones = null);

public record PagoResponse(
    Guid Id,
    decimal Monto,
    Guid MetodoPagoId,
    string MetodoPagoNombre,
    string MetodoPagoCodigo,
    DateTime Fecha,
    string? Referencia,
    bool EsAnticipo,
    Guid? VentaId,
    Guid? OrdenServicioId,
    Guid? UsuarioId,
    string? UsuarioNombre,
    string? Observaciones,
    bool Activo);

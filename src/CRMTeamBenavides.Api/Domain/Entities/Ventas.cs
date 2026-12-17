using System.Text.Json.Serialization;

namespace CRMTeamBenavides.Domain.Entities;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TipoComprobante
{
    Boleta,
    Factura,
    NotaCredito,
    NotaDebito
}

public enum EstadoVenta
{
    Cotizacion,
    Confirmada,
    Anulada
}

/// <summary>
/// Modalidad del descuento global aplicado sobre el total gravado de una venta o cotización
/// (SUNAT Catálogo 53, código 02: afecta base imponible e IGV).
/// </summary>
public enum TipoDescuento
{
    Ninguno = 0,
    MontoFijo = 1,
    Porcentaje = 2
}

/// <summary>
/// Catálogo tipado de métodos de pago aceptados en mostrador y taller.
/// </summary>
public class MetodoPago : BaseEntity
{
    public string Codigo { get; set; } = null!; // EFECTIVO, TARJETA, TRANSFERENCIA, YAPE_PLIN
    public string Nombre { get; set; } = null!; // Efectivo, Tarjeta, etc.
}

/// <summary>
/// Registro individual de pago o anticipo asociado a una Venta o a una Orden de Servicio.
/// </summary>
public class Pago : BaseEntity
{
    public decimal Monto { get; set; }

    public Guid MetodoPagoId { get; set; }
    public MetodoPago MetodoPago { get; set; } = null!;

    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public string? Referencia { get; set; }

    public Guid? VentaId { get; set; }
    public Venta? Venta { get; set; }

    public Guid? OrdenServicioId { get; set; }
    public OrdenServicio? OrdenServicio { get; set; }

    public Guid? PedidoLimaId { get; set; }
    public PedidoLima? PedidoLima { get; set; }

    /// <summary>Indica si el pago fue registrado como anticipo/adelanto.</summary>
    public bool EsAnticipo { get; set; }

    public Guid? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }

    public string? Observaciones { get; set; }
}

public class Venta : BaseEntity
{
    public Guid ClienteId { get; set; }
    public Cliente Cliente { get; set; } = null!;

    /// <summary>Nulo si la venta es de mostrador, sin orden de servicio asociada.</summary>
    public Guid? OrdenServicioId { get; set; }
    public OrdenServicio? OrdenServicio { get; set; }

    public EstadoVenta Estado { get; set; } = EstadoVenta.Cotizacion;
    public DateTime Fecha { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Marca comercial interna que indica si la venta ha sido declarada contable/fiscalmente.
    /// Funcionalidad estrictamente interna del CRM: independiente de Yamaha, de comprobantes,
    /// pagos, caja e inventario.
    /// Default: false (toda venta nueva o histórica inicia como no declarada).
    /// </summary>
    public bool Declarada { get; set; }

    /// <summary>
    /// Metadato de integración con Yamaha Motor del Perú v3.
    /// Exclusivamente true si el usuario marcó expresamente la venta para reportar a Yamaha.
    /// Default false para todas las ventas, incluyendo históricas.
    /// No afecta facturación electrónica SUNAT, cobranzas ni movimientos de inventario.
    /// </summary>
    public bool ReportarAYamaha { get; set; }

    // Desglose financiero tributario (valores netos tras aplicar descuento global cuando existe)
    public decimal SubtotalGravado { get; set; }
    public decimal SubtotalExonerado { get; set; }
    public decimal SubtotalInafecto { get; set; }
    /// <summary>Lo que valen las líneas gratuitas, con IGV. No se suma al total.</summary>
    public decimal SubtotalGratuito { get; set; }
    public decimal MontoIgv { get; set; }
    public decimal Total { get; set; }

    // --- Descuento global persistido (SUNAT Catálogo 53 código 02: afecta solo base gravada e IGV) ---
    public TipoDescuento TipoDescuento { get; set; } = TipoDescuento.Ninguno;
    /// <summary>Valor ingresado por Gerencia: soles (con IGV incluido) en MontoFijo, o porcentaje (0-100) en Porcentaje.</summary>
    public decimal? ValorDescuento { get; set; }
    /// <summary>Base gravada antes del descuento (BaseAmount en UBL 2.1). Nulo cuando no hay descuento.</summary>
    public decimal? SubtotalGravadoBruto { get; set; }
    /// <summary>Importe efectivo descontado del total (con IGV incluido).</summary>
    public decimal MontoDescuento { get; set; }
    /// <summary>Porción del descuento que reduce la base imponible gravada (sin IGV; Amount en UBL 2.1).</summary>
    public decimal MontoDescuentoBase { get; set; }
    /// <summary>Porción del descuento correspondiente al IGV.</summary>
    public decimal MontoDescuentoIgv { get; set; }
    /// <summary>Factor proporcional sin IGV (MultiplierFactorNumeric en UBL 2.1, 5 decimales).</summary>
    public decimal? FactorDescuentoSunat { get; set; }
    /// <summary>Tasa de IGV vigente al calcular el descuento, congelada para proteger registros históricos.</summary>
    public decimal? PorcentajeIgvDescuento { get; set; }
    /// <summary>Código del Catálogo 53 de SUNAT ("02") cuando hay descuento activo.</summary>
    public string? CodigoDescuentoSunat { get; set; }
    public string? MotivoDescuento { get; set; }
    public Guid? DescuentoAplicadoPorId { get; set; }
    public Usuario? DescuentoAplicadoPor { get; set; }
    public DateTime? FechaDescuento { get; set; }

    // Aprobación de Gerencia para modificación de precios
    public EstadoAprobacionGerencia EstadoAprobacionGerencia { get; set; } = EstadoAprobacionGerencia.NoAplica;
    public DateTime? FechaAprobacionGerencia { get; set; }
    public Guid? UsuarioAprobacionGerenciaId { get; set; }
    public Usuario? UsuarioAprobacionGerencia { get; set; }
    public string? ObservacionesAprobacionGerencia { get; set; }

    public ICollection<DetalleVenta> Detalles { get; set; } = new List<DetalleVenta>();
    public ICollection<Pago> Pagos { get; set; } = new List<Pago>();
    public Comprobante? Comprobante { get; set; }
}

public class DetalleVenta : BaseEntity
{
    public Guid VentaId { get; set; }
    public Venta Venta { get; set; } = null!;

    public Guid? ProductoId { get; set; }
    public Producto? Producto { get; set; }

    public TipoItemServicio TipoItem { get; set; } = TipoItemServicio.Repuesto;
    public Guid? ServicioId { get; set; }
    public Servicio? Servicio { get; set; }

    /// <summary>Referencia al DetalleServicio si proviene de una liquidación de Orden de Servicio.</summary>
    public Guid? DetalleServicioOrigenId { get; set; }

    public int Cantidad { get; set; }
    public decimal PrecioUnitario { get; set; }
    /// <summary>
    /// El precio unitario con IGV cuando se cobró así: el total sale de él y la base
    /// se separa. Nulo si el precio de la línea era sin IGV.
    /// </summary>
    public decimal? PrecioUnitarioConIgv { get; set; }

    /// <summary>
    /// Las motos elegidas por su serie, si el producto es un vehículo. En una cotización
    /// no las aparta: al confirmar la venta se comprueba que sigan en stock.
    /// </summary>
    public List<Guid> UnidadesInventarioIds { get; set; } = [];
    public decimal CostoUnitarioHistorico { get; set; }
    public TipoAfectacionIgv TipoAfectacionIgv { get; set; } = TipoAfectacionIgv.Gravado;
    public decimal SubtotalGravado { get; set; }
    public decimal PorcentajeIgvAplicado { get; set; }
    public decimal MontoIgv { get; set; }
    public decimal Total { get; set; }

    public decimal Subtotal => Cantidad * PrecioUnitario;

    /// <summary>Lo que se habría cobrado si la línea es gratuita; 0 si se cobra.</summary>
    public decimal ValorReferencial =>
        AfectacionIgv.ValorReferencial(TipoAfectacionIgv, Cantidad, PrecioUnitario, PrecioUnitarioConIgv, PorcentajeIgvAplicado);
}

public class Comprobante : BaseEntity
{
    /// <summary>
    /// Venta de la que sale el comprobante. Nulo en una nota de crédito o débito: la nota no
    /// nace de una venta, sino que afecta a otro comprobante (<see cref="ComprobanteAfectadoId"/>).
    /// </summary>
    public Guid? VentaId { get; set; }
    public Venta? Venta { get; set; }

    public string Tipo { get; set; } = "Boleta"; // Boleta, Factura, NotaCredito, NotaDebito
    public string? Serie { get; set; }
    public string? Numero { get; set; }
    public string Estado { get; set; } = "Emitido";

    public decimal SubtotalGravado { get; set; }
    public decimal SubtotalExonerado { get; set; }
    public decimal SubtotalInafecto { get; set; }
    /// <summary>Lo que valen las líneas gratuitas, con IGV. No se suma al total.</summary>
    public decimal SubtotalGratuito { get; set; }
    public decimal PorcentajeIgv { get; set; }
    public decimal MontoIgv { get; set; }
    public decimal Total { get; set; }

    // --- Descuento global congelado al emitir el comprobante (para refirmar UBL 2.1 de forma determinista) ---
    public decimal? SubtotalGravadoBruto { get; set; }
    public decimal MontoDescuentoGlobal { get; set; }
    public decimal MontoDescuentoBase { get; set; }
    public decimal MontoDescuentoIgv { get; set; }
    public decimal? FactorDescuentoSunat { get; set; }
    public string? CodigoDescuentoSunat { get; set; }
    public string? MotivoDescuento { get; set; }

    public string? MetodoPagoPrincipal { get; set; }
    public string? Observaciones { get; set; }

    public Guid? OrdenServicioId { get; set; }
    public OrdenServicio? OrdenServicio { get; set; }

    // --- Emisión electrónica SUNAT (todo nullable: no altera el comportamiento previo) ---

    /// <summary>Estado frente a SUNAT, aparte del <see cref="Estado"/> interno/comercial.</summary>
    public EstadoSunat EstadoSunat { get; set; } = EstadoSunat.NoEnviado;

    /// <summary>Moneda del comprobante (catálogo 02). PEN por defecto.</summary>
    public string Moneda { get; set; } = "PEN";
    /// <summary>Tipo de cambio aplicado si la moneda no es PEN.</summary>
    public decimal? TipoCambio { get; set; }

    public CondicionPagoComprobante CondicionPago { get; set; } = CondicionPagoComprobante.Contado;

    // Datos del receptor congelados al momento de emitir.
    public string? ReceptorTipoDocumento { get; set; } // catálogo 06 (1=DNI, 6=RUC, 4=CE, 7=Pasaporte)
    public string? ReceptorNumeroDocumento { get; set; }
    public string? ReceptorRazonSocial { get; set; }
    public string? ReceptorDireccion { get; set; }

    // Ticket y respuesta de SUNAT.
    public string? SunatTicket { get; set; }
    public string? SunatCodigoRespuesta { get; set; }
    public string? SunatDescripcionRespuesta { get; set; }

    // Archivos firmado y CDR en disco: ruta + hash SHA-256 (consistente con las fotos).
    public string? XmlRutaRelativa { get; set; }
    public string? XmlHashSha256 { get; set; }
    public string? CdrRutaRelativa { get; set; }
    public string? CdrHashSha256 { get; set; }
    /// <summary>DigestValue de la firma, para el QR y la representación impresa.</summary>
    public string? HashFirma { get; set; }

    // --- Notas de crédito / débito ---
    /// <summary>Comprobante afectado por esta nota (factura/boleta original).</summary>
    public Guid? ComprobanteAfectadoId { get; set; }
    public Comprobante? ComprobanteAfectado { get; set; }
    /// <summary>Código de motivo: catálogo 09 (nota de crédito) o 10 (nota de débito).</summary>
    public string? CodigoMotivoNota { get; set; }
    public string? MotivoNota { get; set; }

    // --- Detracción (SPOT): se congela al emitir para re-firmar idéntico tras un rechazo ---
    public bool TieneDetraccion { get; set; }
    public string? CodigoTipoOperacion { get; set; }          // catálogo 51: "0101" venta interna, "1001" operación sujeta a detracción
    public string? DetraccionCodigoBienServicio { get; set; } // catálogo 54: "020" (mantenimiento y reparación de bienes muebles)
    public decimal? DetraccionPorcentaje { get; set; }        // p. ej. 12.00
    public decimal? DetraccionMonto { get; set; }
    public string? DetraccionCuentaBanco { get; set; }        // cuenta del Banco de la Nación, p. ej. "00101221911"
    public string? DetraccionMedioPagoCodigo { get; set; }    // catálogo 59: "001" depósito en cuenta
    // --- Crédito con cuotas ---
    public decimal? MontoNetoPendiente { get; set; }          // total menos detracción, cuando CondicionPago = Credito
    public ICollection<CuotaComprobante> Cuotas { get; set; } = new List<CuotaComprobante>();

    /// <summary>
    /// Líneas congeladas de la nota (solo en notas de crédito/débito). Guardan lo que fue al XML
    /// para poder refirmar la nota sin recomputar; vacío en facturas y boletas.
    /// </summary>
    public ICollection<DetalleNota> DetallesNota { get; set; } = new List<DetalleNota>();
}

/// <summary>Cuota de una factura al crédito (UBL PaymentTerms Cuota001, Cuota002…). Congelada con el comprobante.</summary>
public class CuotaComprobante : BaseEntity
{
    public Guid ComprobanteId { get; set; }
    public Comprobante Comprobante { get; set; } = null!;
    public int Numero { get; set; }        // Numeración desde 1.
    public decimal Monto { get; set; }
    public DateOnly FechaVencimiento { get; set; }
}

/// <summary>
/// Línea congelada de una nota de crédito o débito. A diferencia de <see cref="DetalleVenta"/>
/// no recalcula nada: guarda exactamente los montos que fueron al XML UBL, para poder volver a
/// firmar la nota (tras un rechazo de SUNAT) con el mismo contenido.
/// </summary>
public class DetalleNota : BaseEntity
{
    /// <summary>La nota a la que pertenece la línea.</summary>
    public Guid ComprobanteId { get; set; }
    public Comprobante Comprobante { get; set; } = null!;

    public int Orden { get; set; }
    public string Descripcion { get; set; } = string.Empty;
    public string? CodigoInterno { get; set; }
    public string? CodigoProductoSunat { get; set; }

    /// <summary>Unidad de medida SUNAT (catálogo 03): NIU para bienes, ZZ para servicios.</summary>
    public string CodigoUnidad { get; set; } = "NIU";

    public decimal Cantidad { get; set; }
    public TipoAfectacionIgv TipoAfectacionIgv { get; set; } = TipoAfectacionIgv.Gravado;

    /// <summary>Valor de venta de la línea, sin IGV.</summary>
    public decimal ValorVenta { get; set; }
    public decimal Igv { get; set; }
    public decimal PorcentajeIgv { get; set; }
}

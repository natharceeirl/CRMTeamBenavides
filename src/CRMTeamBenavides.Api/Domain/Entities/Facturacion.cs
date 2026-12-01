namespace CRMTeamBenavides.Domain.Entities;

/// <summary>Ambiente del SEE-SUNAT contra el que emite el facturador.</summary>
public enum AmbienteSunat
{
    /// <summary>Homologación / pruebas (e-beta.sunat.gob.pe), certificado de prueba.</summary>
    Beta,
    Produccion
}

/// <summary>
/// Estado del comprobante frente a SUNAT (independiente del estado interno/comercial
/// <c>Comprobante.Estado</c>, que no se toca). Un <see cref="Rechazado"/> se corrige y
/// se reenvía con el MISMO serie-número; solo <see cref="Aceptado"/> quema el correlativo.
/// </summary>
[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter))]
public enum EstadoSunat
{
    /// <summary>Aún no se genera ni firma el XML (registro meramente interno).</summary>
    NoEnviado,
    /// <summary>XML UBL generado y firmado; pendiente de encolar/enviar.</summary>
    Firmado,
    /// <summary>En la cola de envío (OutboxComprobante).</summary>
    EnColaEnvio,
    /// <summary>Boletas (Resumen Diario) o baja: enviado, con ticket pendiente de consulta.</summary>
    TicketPendiente,
    Aceptado,
    AceptadoConObservaciones,
    Rechazado,
    /// <summary>Comunicación de baja solicitada; pendiente de CDR.</summary>
    BajaSolicitada,
    DadoDeBaja
}

/// <summary>Condición de pago del comprobante (catálogo 'FormaPago' UBL).</summary>
public enum CondicionPagoComprobante
{
    Contado,
    Credito
}

/// <summary>
/// Datos del emisor electrónico (uno por empresa). Separado de <see cref="ConfiguracionEmpresa"/>
/// porque tiene ciclo propio (rotación de certificado, cambio de ambiente) y datos sensibles.
/// La clave del usuario SOL y la contraseña del .pfx NUNCA van aquí: viven en user-secrets /
/// variables de entorno.
/// </summary>
public class EmisorElectronico : BaseEntity
{
    public string Ruc { get; set; } = string.Empty;
    public string RazonSocial { get; set; } = string.Empty;
    public string? NombreComercial { get; set; }

    public string DireccionFiscal { get; set; } = string.Empty;
    /// <summary>Ubigeo INEI de 6 dígitos del domicilio fiscal.</summary>
    public string Ubigeo { get; set; } = string.Empty;
    /// <summary>Código de establecimiento anexo; 0000 = domicilio fiscal.</summary>
    public string CodigoEstablecimiento { get; set; } = "0000";

    /// <summary>Si los precios de catálogo ya incluyen IGV.</summary>
    public bool PreciosIncluyenIgv { get; set; }

    /// <summary>Cuenta de detracciones (Banco de la Nación), si aplica.</summary>
    public string? CuentaDetracciones { get; set; }

    /// <summary>Usuario SOL secundario (sin la clave; la clave va en user-secrets).</summary>
    public string? UsuarioSolPrincipal { get; set; }

    public AmbienteSunat Ambiente { get; set; } = AmbienteSunat.Beta;

    // --- Metadatos del certificado digital (.pfx/.p12). La contraseña va en user-secrets. ---
    /// <summary>Ruta relativa al archivo .pfx en el almacenamiento del servidor.</summary>
    public string? CertificadoRutaRelativa { get; set; }
    public string? CertificadoTitular { get; set; }
    public DateTime? CertificadoVigenciaDesde { get; set; }
    public DateTime? CertificadoVigenciaHasta { get; set; }
    public string? CertificadoThumbprint { get; set; }
}

/// <summary>
/// Serie y correlativo de un tipo de comprobante. El siguiente número se reserva con
/// bloqueo de fila (SELECT ... FOR UPDATE) sobre este registro, nunca con MAX()+1.
/// </summary>
public class SerieComprobante : BaseEntity
{
    public TipoComprobante TipoComprobante { get; set; }

    /// <summary>Serie de 4 caracteres (F001, B001, FC01, BC01).</summary>
    public string Serie { get; set; } = string.Empty;

    /// <summary>
    /// Piso del correlativo: el primer número a emitir. Configurable para continuar el
    /// talonario actual del cliente. El siguiente número = max(UltimoNumero + 1, NumeroInicial).
    /// </summary>
    public int NumeroInicial { get; set; } = 1;

    /// <summary>Último número ya asignado en esta serie. 0 = ninguno aún.</summary>
    public int UltimoNumero { get; set; }

    public string? Descripcion { get; set; }
}

/// <summary>Operación de envío a SUNAT que representa un registro de la cola.</summary>
public enum OperacionSunat
{
    /// <summary>Factura / Nota de crédito / Nota de débito vía <c>sendBill</c> (CDR síncrono).</summary>
    EnviarFactura = 0,
    /// <summary>Resumen Diario de boletas vía <c>sendSummary</c> (devuelve ticket).</summary>
    EnviarResumenBoletas = 1,
    /// <summary>Consulta de ticket vía <c>getStatus</c> (boletas o baja).</summary>
    ConsultarTicket = 2,
    /// <summary>Comunicación de baja vía <c>sendSummary</c> (devuelve ticket).</summary>
    ComunicacionBaja = 3
}

/// <summary>Estado de un registro de la cola de envío a SUNAT.</summary>
public enum EstadoOutboxComprobante
{
    Pendiente = 0,
    Procesando = 1,
    Enviado = 2,
    Fallido = 3,
    /// <summary>Resultado incierto tras contactar a SUNAT; se consulta antes de reintentar.</summary>
    Indeterminado = 4
}

/// <summary>
/// Cola transaccional Outbox para el envío resiliente de comprobantes a SUNAT, por el
/// volumen alto (mismo patrón que <see cref="OutboxMensajeWhatsApp"/>). A diferencia de
/// WhatsApp, SUNAT es idempotente por (RUC, Tipo, Serie, Número), así que el reintento es
/// seguro y el código de respuesta 1033 ("ya registrado") se trata como aceptado.
/// </summary>
public class OutboxComprobante : BaseEntity
{
    /// <summary>Comprobante asociado. Nulo en operaciones de lote (Resumen Diario, baja).</summary>
    public Guid? ComprobanteId { get; set; }
    public Comprobante? Comprobante { get; set; }

    public OperacionSunat Operacion { get; set; }

    /// <summary>Clave idempotente del envío (por comprobante o por lote diario).</summary>
    public string IdempotencyKey { get; set; } = string.Empty;

    /// <summary>
    /// Referencia del lote para operaciones agrupadas (p. ej. "RC-20261130-1" cuando el
    /// Resumen Diario se parte en lotes de máx. 500 ítems).
    /// </summary>
    public string? ReferenciaLote { get; set; }

    public EstadoOutboxComprobante Estado { get; set; } = EstadoOutboxComprobante.Pendiente;
    public int Intentos { get; set; }
    public int MaxIntentos { get; set; } = 5;

    public DateTime? ProximoIntentoUtc { get; set; }
    public DateTime? ReservadoHastaUtc { get; set; }
    public DateTime? FechaProcesadoUtc { get; set; }

    /// <summary>Ticket devuelto por SUNAT en <c>sendSummary</c> (Resumen Diario o baja).</summary>
    public string? Ticket { get; set; }

    public string? UltimoError { get; set; }
    public int? UltimoCodigoHttp { get; set; }

    /// <summary>Bitácora JSON sanitizada con el resultado de cada intento de despacho.</summary>
    public string? HistorialIntentosJson { get; set; }
}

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

    /// <summary>Código del medio de pago de la detracción (catálogo 59). "001" = depósito en cuenta.</summary>
    public string? MedioPagoDetraccionCodigo { get; set; } = "001";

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
    ComunicacionBaja = 3,
    /// <summary>CDR de un comprobante que SUNAT dio por registrado (1033) sin devolverlo (<c>getStatusCdr</c>, solo producción).</summary>
    ConsultarCdr = 4
}

/// <summary>Estado de un registro de la cola de envío a SUNAT.</summary>
public enum EstadoOutboxComprobante
{
    Pendiente = 0,
    Procesando = 1,
    Enviado = 2,
    Fallido = 3,
    /// <summary>Resultado incierto tras contactar a SUNAT; se consulta antes de reintentar.</summary>
    Indeterminado = 4,
    /// <summary>El comprobante se anuló antes de enviarse: el trabajo ya no se hace.</summary>
    Cancelado = 5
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

    /// <summary>Resumen Diario asociado, en el envío del resumen y la consulta de su ticket.</summary>
    public Guid? ResumenDiarioId { get; set; }
    public ResumenDiario? ResumenDiario { get; set; }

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

/// <summary>Qué hace una línea del Resumen Diario con su boleta (catálogo 19 de SUNAT).</summary>
public enum CondicionResumen
{
    Adicionar = 1,
    Modificar = 2,
    Anular = 3
}

/// <summary>
/// Resumen Diario de boletas (<c>RC-AAAAMMDD-n</c>): agrupa hasta 500 boletas de una misma
/// fecha de emisión y se envía con <c>sendSummary</c>. SUNAT responde un ticket y el CDR,
/// que vale para todas sus boletas, llega al consultarlo con <c>getStatus</c>.
/// </summary>
public class ResumenDiario : BaseEntity
{
    /// <summary>
    /// Discriminador del lote: <c>RC</c> (Resumen Diario de boletas, <c>SummaryDocuments</c>) o
    /// <c>RA</c> (comunicación de baja de facturas, <c>VoidedDocuments</c>). Los dos van por
    /// <c>sendSummary</c> y devuelven un ticket.
    /// </summary>
    public string Tipo { get; set; } = TipoLoteResumen.ResumenBoletas;

    /// <summary>RC-AAAAMMDD-n (o RA-AAAAMMDD-n en una baja), con la fecha en que se genera.</summary>
    public string Identificador { get; set; } = string.Empty;

    /// <summary>Día (hora de Perú) en que se genera el resumen: va en el identificador.</summary>
    public DateOnly FechaGeneracion { get; set; }

    /// <summary>Correlativo del día (la n de RC-AAAAMMDD-n).</summary>
    public int Correlativo { get; set; }

    /// <summary>Fecha de emisión de todas las boletas del resumen.</summary>
    public DateOnly FechaReferencia { get; set; }

    public EstadoSunat Estado { get; set; } = EstadoSunat.Firmado;
    public int CantidadLineas { get; set; }

    public string? Ticket { get; set; }
    public string? SunatCodigoRespuesta { get; set; }
    public string? SunatDescripcionRespuesta { get; set; }

    public string? XmlRutaRelativa { get; set; }
    public string? XmlHashSha256 { get; set; }
    public string? CdrRutaRelativa { get; set; }
    public string? CdrHashSha256 { get; set; }

    public ICollection<ResumenDiarioDetalle> Detalles { get; set; } = new List<ResumenDiarioDetalle>();
}

/// <summary>Una boleta dentro de un Resumen Diario. Una boleta puede estar en varios (agregarla y luego anularla).</summary>
public class ResumenDiarioDetalle : BaseEntity
{
    public Guid ResumenDiarioId { get; set; }
    public ResumenDiario ResumenDiario { get; set; } = null!;

    public Guid ComprobanteId { get; set; }
    public Comprobante Comprobante { get; set; } = null!;

    public int Linea { get; set; }
    public CondicionResumen Condicion { get; set; } = CondicionResumen.Adicionar;

    /// <summary>
    /// En una baja (RA): el motivo de la anulación que va en <c>sac:VoidReasonDescription</c>.
    /// Null en un Resumen Diario de boletas (RC).
    /// </summary>
    public string? MotivoBaja { get; set; }
}

/// <summary>Valores del discriminador <see cref="ResumenDiario.Tipo"/> y del prefijo de su identificador.</summary>
public static class TipoLoteResumen
{
    public const string ResumenBoletas = "RC";
    public const string ComunicacionBaja = "RA";
}

/// <summary>
/// Contador por día para los identificadores RC-AAAAMMDD-n (y RA- de las bajas). Se reserva
/// con bloqueo de fila, nunca con MAX()+1.
/// </summary>
public class CorrelativoDiario : BaseEntity
{
    /// <summary>RC (Resumen Diario) o RA (comunicación de baja).</summary>
    public string Tipo { get; set; } = string.Empty;
    public DateOnly Fecha { get; set; }
    public int Ultimo { get; set; }
}

using CRMTeamBenavides.Domain.Entities;
using CRMTeamBenavides.Api.Features.Ventas;

namespace CRMTeamBenavides.Api.Features.OrdenesServicio;

/// <summary>
/// Apertura de una orden. La unidad es una registrada (VehiculoId) o una nueva
/// (UnidadNueva) de un cliente registrado (ClienteId) o nuevo (ClienteNuevo): lo
/// nuevo se crea junto con la orden, en la misma transacción.
/// </summary>
public record AperturaOrdenServicioRequest(
    Guid? VehiculoId,
    Guid? TecnicoAsignadoId,
    string? Observaciones,
    string? MotivoFalla = null,
    DateTime? FechaEstimadaEntrega = null,
    TipoAtencion TipoAtencion = TipoAtencion.MantenimientoPreventivo,
    ModalidadAtencion ModalidadAtencion = ModalidadAtencion.EnTaller,
    TipoFalla? TipoFalla = null,
    int? KilometrajeIngreso = null,
    decimal? HorasUsoIngreso = null,
    decimal? LecturaMedidorIngreso = null,
    Guid? ClienteId = null,
    ClienteNuevoRequest? ClienteNuevo = null,
    UnidadNuevaRequest? UnidadNueva = null,
    // Varios tipos de atención; sin la lista, la orden lleva solo TipoAtencion.
    List<TipoAtencion>? TiposAtencion = null,
    bool ReportarAYamaha = false,
    string? NumeroOrden = null,
    DateTime? FechaIngreso = null);

/// <summary>Cliente que se registra al abrir su primera orden.</summary>
public record ClienteNuevoRequest(
    TipoDocumentoCliente? TipoDocumento,
    string NumeroDocumento,
    string NombreCompleto,
    string? Telefono = null,
    string? Email = null,
    // Una persona: nombres, primer y segundo apellido, como en su DNI. Con nombres, el
    // nombre completo se arma con ellos; sin nombres (empresa), se usa NombreCompleto.
    string? Nombres = null,
    string? ApellidoPaterno = null,
    string? ApellidoMaterno = null);

/// <summary>Unidad que se registra al abrir la orden. La lectura de ingreso pasa a ser su lectura actual.</summary>
public record UnidadNuevaRequest(
    TipoUnidad TipoUnidad,
    TipoMedidor TipoMedidor,
    string Marca,
    string Modelo,
    string? Placa = null,
    string? NumeroSerieVIN = null,
    string? NumeroMotor = null,
    int? Anio = null,
    string? Color = null);

public record RegistrarDiagnosticoRequest(
    string Diagnostico,
    Guid? TecnicoAsignadoId,
    string? Observaciones,
    string? Solucion = null,
    DateTime? FechaEstimadaEntrega = null,
    TipoFalla? TipoFalla = null);

public record ActualizarOrdenServicioRequest(
    string? MotivoFalla = null,
    string? Diagnostico = null,
    string? Solucion = null,
    string? Observaciones = null,
    DateTime? FechaEstimadaEntrega = null,
    TipoAtencion? TipoAtencion = null,
    ModalidadAtencion? ModalidadAtencion = null,
    TipoFalla? TipoFalla = null,
    List<TipoAtencion>? TiposAtencion = null,
    int? KilometrajeIngreso = null,
    decimal? HorasUsoIngreso = null,
    decimal? LecturaMedidorIngreso = null,
    Guid? TecnicoAsignadoId = null,
    bool? ReportarAYamaha = null,
    string? NumeroOrden = null,
    DateTime? FechaIngreso = null,
    DateTime? FechaSalida = null,
    DateTime? FechaCierre = null);

/// <summary>
/// Corrección acotada del número de OS, la fecha y hora de ingreso y, en órdenes cerradas,
/// la fecha real de entrega (FechaSalida, solo en Entregada) y la fecha de cierre/cancelación (FechaCierre).
/// No habilita la edición del resto de datos de una orden cerrada ni altera FechaCreacion/FechaApertura ni pagos.
/// </summary>
public record ActualizarIdentificacionOrdenRequest(
    string? NumeroOrden = null,
    DateTime? FechaIngreso = null,
    DateTime? FechaSalida = null,
    DateTime? FechaCierre = null);

/// <summary>
/// <c>PrecioIncluyeIgv</c> solo vale para mano de obra y terceros: si el precio escrito
/// ya incluye IGV. Sin él, va sin IGV, como antes. El repuesto y el servicio lo toman
/// de su catálogo.
/// </summary>
public record AgregarDetalleServicioRequest(
    Guid? ProductoId = null,
    string? Descripcion = null,
    int Cantidad = 1,
    decimal? PrecioUnitario = null,
    Guid? ServicioId = null,
    TipoItemServicio? TipoItem = null,
    TipoAfectacionIgv? TipoAfectacionIgv = null,
    bool? PrecioIncluyeIgv = null);

public record ActualizarDetalleServicioRequest(
    decimal? PrecioUnitario = null,
    int? Cantidad = null,
    string? Descripcion = null,
    TipoAfectacionIgv? TipoAfectacionIgv = null);

public record AsignarTecnicoRequest(
    Guid? TecnicoId = null,
    Guid? TecnicoAsignadoId = null,
    string? Observaciones = null)
{
    public Guid TecnicoEfectivoId => TecnicoId ?? TecnicoAsignadoId ?? Guid.Empty;
}

public record CambiarEstadoOrdenServicioRequest(
    EstadoOrdenServicio NuevoEstado,
    string? Observaciones,
    DateTime? FechaSalida = null,
    DateTime? FechaCierre = null);

public record ResponderPresupuestoClienteRequest(
    EstadoPresupuestoCliente Estado,
    string? Observaciones = null);

public record SolicitarAprobacionGerenciaRequest(
    string Observaciones);

public record AprobacionGerenciaRequest(
    EstadoAprobacionGerencia Estado,
    string? Observaciones = null);

public record DetalleServicioResponse(
    Guid Id,
    Guid? ProductoId,
    string? ProductoCodigo,
    string Descripcion,
    int Cantidad,
    decimal PrecioUnitario,
    decimal Subtotal,
    bool EsRepuesto,
    Guid? ServicioId = null,
    string? ServicioNombre = null,
    TipoItemServicio TipoItem = TipoItemServicio.Repuesto,
    string? TipoItemNombre = null,
    decimal CostoUnitarioHistorico = 0m,
    TipoAfectacionIgv TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
    string? TipoAfectacionIgvNombre = null,
    decimal SubtotalGravado = 0m,
    decimal PorcentajeIgvAplicado = 18.00m,
    decimal MontoIgv = 0m,
    decimal Total = 0m,
    decimal? PrecioUnitarioConIgv = null,
    // Lo que se habría cobrado si la línea es gratuita; 0 si se cobra.
    decimal ValorReferencial = 0m);

public record HistorialEstadoOrdenResponse(
    Guid Id,
    Guid OrdenServicioId,
    string? EstadoAnterior,
    int? EstadoAnteriorId,
    string EstadoNuevo,
    int EstadoNuevoId,
    Guid? UsuarioId,
    string? UsuarioNombre,
    DateTime FechaCambio,
    string? Observaciones);

public record OrdenServicioResponse(
    Guid Id,
    Guid VehiculoId,
    string? VehiculoPlaca,
    string VehiculoMarca,
    string VehiculoModelo,
    Guid ClienteId,
    string ClienteNombre,
    Guid? TecnicoAsignadoId,
    string? TecnicoNombre,
    string Estado,
    int EstadoId,
    DateTime FechaApertura,
    DateTime? FechaCierre,
    string? Diagnostico,
    string? Observaciones,
    bool Activo,
    string? NumeroOrden = null,
    DateTime? FechaIngreso = null,
    DateTime? FechaEstimadaEntrega = null,
    DateTime? FechaSalida = null,
    string? MotivoFalla = null,
    string? Solucion = null,
    string? TipoAtencion = null,
    int? TipoAtencionId = null,
    string? ModalidadAtencion = null,
    int? ModalidadAtencionId = null,
    string? TipoFalla = null,
    int? TipoFallaId = null,
    int? KilometrajeIngreso = null,
    decimal? HorasUsoIngreso = null,
    decimal? LecturaMedidorIngreso = null,
    decimal SubtotalGravado = 0m,
    decimal SubtotalExonerado = 0m,
    decimal SubtotalInafecto = 0m,
    decimal MontoIgv = 0m,
    decimal Total = 0m,
    int EstadoPresupuestoClienteId = 0,
    string EstadoPresupuestoCliente = "Pendiente",
    DateTime? FechaRespuestaCliente = null,
    string? ObservacionesPresupuestoCliente = null,
    int EstadoAprobacionGerenciaId = 0,
    string EstadoAprobacionGerencia = "NoAplica",
    DateTime? FechaAprobacionGerencia = null,
    Guid? UsuarioAprobacionGerenciaId = null,
    string? UsuarioAprobacionGerenciaNombre = null,
    string? ObservacionesAprobacionGerencia = null,
    Guid? VentaId = null,
    string? ComprobanteSerieNumero = null,
    string? TipoMedidor = null,
    decimal TotalPagado = 0m,
    decimal Saldo = 0m,
    string EstadoPago = "Pendiente",
    DateTime? FechaEnvioPresupuesto = null,
    List<int>? TiposAtencionIds = null,
    // Op. gratuitas: lo que valen las líneas gratuitas, con IGV. No se suma al total.
    decimal SubtotalGratuito = 0m,
    bool ReportarAYamaha = false,
    DateTime? FechaCreacion = null,
    // Si la orden fue liquidada en una venta vigente con descuento global, saldo y estadoPago usan TotalVenta.
    decimal MontoDescuentoVenta = 0m,
    decimal? TotalVenta = null);

public record OrdenServicioDetalleResponse(
    Guid Id,
    Guid VehiculoId,
    string? VehiculoPlaca,
    string VehiculoMarca,
    string VehiculoModelo,
    int? VehiculoAnio,
    int? VehiculoKilometraje,
    string? VehiculoColor,
    Guid ClienteId,
    string ClienteNombre,
    string? ClienteTelefono,
    string? ClienteDocumentoIdentidad,
    Guid? TecnicoAsignadoId,
    string? TecnicoNombre,
    string Estado,
    int EstadoId,
    DateTime FechaApertura,
    DateTime? FechaCierre,
    string? Diagnostico,
    string? Observaciones,
    bool Activo,
    List<DetalleServicioResponse> Detalles,
    decimal Total,
    string? NumeroOrden = null,
    DateTime? FechaIngreso = null,
    DateTime? FechaEstimadaEntrega = null,
    DateTime? FechaSalida = null,
    string? MotivoFalla = null,
    string? Solucion = null,
    string? TipoAtencion = null,
    int? TipoAtencionId = null,
    string? ModalidadAtencion = null,
    int? ModalidadAtencionId = null,
    string? TipoFalla = null,
    int? TipoFallaId = null,
    int? KilometrajeIngreso = null,
    decimal? HorasUsoIngreso = null,
    decimal? LecturaMedidorIngreso = null,
    decimal SubtotalGravado = 0m,
    decimal SubtotalExonerado = 0m,
    decimal SubtotalInafecto = 0m,
    decimal MontoIgv = 0m,
    int EstadoPresupuestoClienteId = 0,
    string EstadoPresupuestoCliente = "Pendiente",
    DateTime? FechaRespuestaCliente = null,
    string? ObservacionesPresupuestoCliente = null,
    int EstadoAprobacionGerenciaId = 0,
    string EstadoAprobacionGerencia = "NoAplica",
    DateTime? FechaAprobacionGerencia = null,
    Guid? UsuarioAprobacionGerenciaId = null,
    string? UsuarioAprobacionGerenciaNombre = null,
    string? ObservacionesAprobacionGerencia = null,
    string? TipoUnidad = null,
    string? NumeroSerieVIN = null,
    string? NumeroMotor = null,
    List<HistorialEstadoOrdenResponse>? Historial = null,
    Guid? VentaId = null,
    string? ComprobanteSerieNumero = null,
    string? TipoMedidor = null,
    decimal TotalPagado = 0m,
    decimal Saldo = 0m,
    string EstadoPago = "Pendiente",
    List<PagoResponse>? Pagos = null,
    DateTime? FechaEnvioPresupuesto = null,
    List<int>? TiposAtencionIds = null,
    // Op. gratuitas: lo que valen las líneas gratuitas, con IGV. No se suma al total.
    decimal SubtotalGratuito = 0m,
    bool ReportarAYamaha = false,
    DateTime? FechaCreacion = null,
    // Si la orden fue liquidada en una venta vigente con descuento global, saldo y estadoPago usan TotalVenta.
    decimal MontoDescuentoVenta = 0m,
    decimal MontoDescuentoBaseVenta = 0m,
    decimal MontoDescuentoIgvVenta = 0m,
    decimal? MontoIgvVenta = null,
    decimal? TotalVenta = null);

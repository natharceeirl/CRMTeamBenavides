namespace CRMTeamBenavides.Domain.Entities;

public enum EstadoBorradorTrabajo
{
    Borrador = 0,
    EnviadoRevision = 1,
    Observado = 2,
    Aprobado = 3,
    Rechazado = 4
}

public enum TipoConceptoBorrador
{
    Repuesto = 0,
    MaterialConsumible = 1,
    TrabajoRealizado = 2,
    ServicioCatalogo = 3,
    OtroGasto = 4
}

public enum EstadoAplicacionItemBorrador
{
    Pendiente = 0,
    AplicadoAOrden = 1,
    Omitido = 2
}

/// <summary>
/// Borrador técnico asociado a una Orden de Servicio. Permite al técnico anotar
/// repuestos, consumibles, trabajos, gastos, observaciones y alertas de precio
/// sin alterar el stock, los precios oficiales del catálogo ni los totales de la OS.
/// </summary>
public class BorradorTrabajoOrden : BaseEntity
{
    public Guid OrdenServicioId { get; set; }
    public OrdenServicio OrdenServicio { get; set; } = null!;

    public Guid TecnicoAutorId { get; set; }
    public Usuario TecnicoAutor { get; set; } = null!;

    /// <summary>Correlativo por orden (1, 2, 3...) para identificar el borrador.</summary>
    public int NumeroSecuencia { get; set; }

    public string? Titulo { get; set; }
    public string? ObservacionesTecnicas { get; set; }

    public EstadoBorradorTrabajo Estado { get; set; } = EstadoBorradorTrabajo.Borrador;

    public DateTime? FechaEnvioRevision { get; set; }
    public Guid? UsuarioEnvioId { get; set; }
    public Usuario? UsuarioEnvio { get; set; }

    public DateTime? FechaRevision { get; set; }
    public Guid? UsuarioRevisorId { get; set; }
    public Usuario? UsuarioRevisor { get; set; }

    /// <summary>Motivo de observación o rechazo (obligatorio), o comentario al aprobar.</summary>
    public string? MotivoRevision { get; set; }

    public ICollection<ItemBorradorTrabajoOrden> Items { get; set; } = new List<ItemBorradorTrabajoOrden>();
    public ICollection<HistorialBorradorTrabajoOrden> Historial { get; set; } = new List<HistorialBorradorTrabajoOrden>();
}

/// <summary>
/// Concepto individual dentro de un borrador técnico. No exige producto o servicio de catálogo
/// y los precios sugeridos/observados son estrictamente informativos.
/// </summary>
public class ItemBorradorTrabajoOrden : BaseEntity
{
    public Guid BorradorTrabajoOrdenId { get; set; }
    public BorradorTrabajoOrden BorradorTrabajoOrden { get; set; } = null!;

    public int Orden { get; set; }
    public TipoConceptoBorrador TipoConcepto { get; set; }

    public Guid? ProductoId { get; set; }
    public Producto? Producto { get; set; }

    public Guid? ServicioId { get; set; }
    public Servicio? Servicio { get; set; }

    public string Descripcion { get; set; } = string.Empty;
    public decimal Cantidad { get; set; } = 1m;
    public string UnidadMedida { get; set; } = "UND";
    public string? Observaciones { get; set; }

    // --- Alerta informativa de revisión de precio (nunca modifica catálogo ni OS) ---
    public bool RequiereRevisionPrecio { get; set; }
    public decimal? PrecioActualReferencia { get; set; }
    public decimal? PrecioSugerido { get; set; }
    public string? MotivoRevisionPrecio { get; set; }

    // --- Seguimiento de revisión independiente de precio ---
    public bool PrecioRevisado { get; set; }
    public Guid? PrecioRevisadoPorId { get; set; }
    public Usuario? PrecioRevisadoPor { get; set; }
    public DateTime? FechaPrecioRevisado { get; set; }
    public string? ObservacionRevisionPrecio { get; set; }

    // --- Seguimiento de pase a limpio (acción independiente de Gerencia/Admin) ---
    public EstadoAplicacionItemBorrador EstadoAplicacion { get; set; } = EstadoAplicacionItemBorrador.Pendiente;
    public Guid? DetalleServicioGeneradoId { get; set; }
    public DetalleServicio? DetalleServicioGenerado { get; set; }
    public Guid? AplicadoPorId { get; set; }
    public Usuario? AplicadoPor { get; set; }
    public DateTime? FechaAplicacion { get; set; }
}

/// <summary>Bitácora de eventos y cambios de estado de un borrador técnico.</summary>
public class HistorialBorradorTrabajoOrden : BaseEntity
{
    public Guid BorradorTrabajoOrdenId { get; set; }
    public BorradorTrabajoOrden BorradorTrabajoOrden { get; set; } = null!;

    public string Accion { get; set; } = string.Empty;
    public EstadoBorradorTrabajo? EstadoAnterior { get; set; }
    public EstadoBorradorTrabajo EstadoNuevo { get; set; }

    public Guid? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }

    public DateTime Fecha { get; set; } = DateTime.UtcNow;
    public string? Observaciones { get; set; }
    public string? DetalleJson { get; set; }
}

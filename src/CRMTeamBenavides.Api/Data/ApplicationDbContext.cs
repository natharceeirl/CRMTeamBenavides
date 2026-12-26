using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Data;

public class ApplicationDbContext : IdentityUserContext<Usuario, Guid>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options) { }

    // Usuarios / RBAC
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Rol> Roles => Set<Rol>();
    public DbSet<Permiso> Permisos => Set<Permiso>();
    public DbSet<RolPermiso> RolPermisos => Set<RolPermiso>();
    public DbSet<UsuarioRol> UsuarioRoles => Set<UsuarioRol>();

    // CRM
    public DbSet<Cliente> Clientes => Set<Cliente>();
    public DbSet<Vehiculo> Vehiculos => Set<Vehiculo>();

    // Taller
    public DbSet<OrdenServicio> OrdenesServicio => Set<OrdenServicio>();
    public DbSet<DetalleServicio> DetallesServicio => Set<DetalleServicio>();
    public DbSet<HistorialEstadoOrden> HistorialEstadosOrden => Set<HistorialEstadoOrden>();
    public DbSet<Servicio> Servicios => Set<Servicio>();
    public DbSet<FotoOrdenServicio> FotosOrdenServicio => Set<FotoOrdenServicio>();
    public DbSet<BorradorTrabajoOrden> BorradoresTrabajoOrden => Set<BorradorTrabajoOrden>();
    public DbSet<ItemBorradorTrabajoOrden> ItemsBorradorTrabajoOrden => Set<ItemBorradorTrabajoOrden>();
    public DbSet<HistorialBorradorTrabajoOrden> HistorialBorradoresTrabajoOrden => Set<HistorialBorradorTrabajoOrden>();

    // Agenda / Citas
    public DbSet<Cita> Citas => Set<Cita>();
    public DbSet<HistorialEstadoCita> HistorialEstadosCita => Set<HistorialEstadoCita>();

    // Pedidos Lima
    public DbSet<PedidoLima> PedidosLima => Set<PedidoLima>();
    public DbSet<DetallePedidoLima> DetallesPedidoLima => Set<DetallePedidoLima>();
    public DbSet<HistorialEstadoPedidoLima> HistorialEstadosPedidoLima => Set<HistorialEstadoPedidoLima>();

    // Configuración
    public DbSet<ConfiguracionEmpresa> ConfiguracionesEmpresa => Set<ConfiguracionEmpresa>();
    public DbSet<HistorialTipoCambio> HistorialTiposCambio => Set<HistorialTipoCambio>();

    // Caja Chica
    public DbSet<CajaChica> CajasChicas => Set<CajaChica>();
    public DbSet<MovimientoCajaChica> MovimientosCajaChica => Set<MovimientoCajaChica>();

    // Inventario
    public DbSet<CategoriaProducto> CategoriasProducto => Set<CategoriaProducto>();
    public DbSet<Producto> Productos => Set<Producto>();
    public DbSet<MovimientoInventario> MovimientosInventario => Set<MovimientoInventario>();
    public DbSet<UnidadInventario> UnidadesInventario => Set<UnidadInventario>();

    // Ventas y Pagos
    public DbSet<Venta> Ventas => Set<Venta>();
    public DbSet<DetalleVenta> DetallesVenta => Set<DetalleVenta>();
    public DbSet<Comprobante> Comprobantes => Set<Comprobante>();
    public DbSet<DetalleNota> DetallesNota => Set<DetalleNota>();
    public DbSet<MetodoPago> MetodosPago => Set<MetodoPago>();
    public DbSet<Pago> Pagos => Set<Pago>();

    // Facturación electrónica SUNAT
    public DbSet<CuotaComprobante> CuotasComprobante => Set<CuotaComprobante>();
    public DbSet<EmisorElectronico> EmisoresElectronicos => Set<EmisorElectronico>();
    public DbSet<SerieComprobante> SeriesComprobante => Set<SerieComprobante>();
    public DbSet<OutboxComprobante> OutboxComprobantes => Set<OutboxComprobante>();
    public DbSet<ResumenDiario> ResumenesDiarios => Set<ResumenDiario>();
    public DbSet<ResumenDiarioDetalle> ResumenDiarioDetalles => Set<ResumenDiarioDetalle>();
    public DbSet<CorrelativoDiario> CorrelativosDiarios => Set<CorrelativoDiario>();

    // Notificaciones
    public DbSet<DispositivoNotificacion> DispositivosNotificacion => Set<DispositivoNotificacion>();
    public DbSet<Notificacion> Notificaciones => Set<Notificacion>();

    // Compras
    public DbSet<Proveedor> Proveedores => Set<Proveedor>();
    public DbSet<Compra> Compras => Set<Compra>();
    public DbSet<DetalleCompra> DetallesCompra => Set<DetalleCompra>();
    public DbSet<PagoCompra> PagosCompra => Set<PagoCompra>();

    // Chatbot
    public DbSet<FaqItem> FaqItems => Set<FaqItem>();
    public DbSet<ConsultaChatbot> ConsultasChatbot => Set<ConsultaChatbot>();

    // Auditoría y Aprobaciones
    public DbSet<EventoAuditoria> EventosAuditoria => Set<EventoAuditoria>();
    public DbSet<SolicitudAprobacion> SolicitudesAprobacion => Set<SolicitudAprobacion>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    // Integración Yamaha Motor del Perú v3
    public DbSet<YamahaSyncLog> YamahaSyncLogs => Set<YamahaSyncLog>();

    // Integración WhatsApp Business Cloud API
    public DbSet<ConversacionWhatsApp> ConversacionesWhatsApp => Set<ConversacionWhatsApp>();
    public DbSet<MensajeWhatsApp> MensajesWhatsApp => Set<MensajeWhatsApp>();
    public DbSet<OutboxMensajeWhatsApp> OutboxMensajesWhatsApp => Set<OutboxMensajeWhatsApp>();
    public DbSet<EventoWebhookWhatsApp> EventosWebhookWhatsApp => Set<EventoWebhookWhatsApp>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("RefreshTokens");

            entity.Property(rt => rt.Token)
                .IsRequired()
                .HasMaxLength(256);

            entity.HasIndex(rt => rt.Token).IsUnique();

            entity.Property(rt => rt.ReemplazadoPorToken)
                .HasMaxLength(256);

            entity.Property(rt => rt.CreadoPorIp)
                .HasMaxLength(45);

            entity.HasOne(rt => rt.Usuario)
                .WithMany()
                .HasForeignKey(rt => rt.UsuarioId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Identity por defecto mapea a "AspNetUsers"; se conserva el nombre
        // de tabla que ya existe en la migración inicial.
        modelBuilder.Entity<Usuario>().ToTable("Usuarios");

        // --- Claves compuestas para tablas puente ---
        modelBuilder.Entity<RolPermiso>().HasKey(rp => new { rp.RolId, rp.PermisoId });
        modelBuilder.Entity<UsuarioRol>().HasKey(ur => new { ur.UsuarioId, ur.RolId });

        // --- Índices únicos ---
        modelBuilder.Entity<Usuario>().HasIndex(u => u.Email).IsUnique();
        modelBuilder.Entity<Rol>().HasIndex(r => r.Nombre).IsUnique();
        modelBuilder.Entity<Permiso>().HasIndex(p => p.Codigo).IsUnique();

        // Producto e Inventario: precisión monetaria (numeric(12,2)) e índices
        modelBuilder.Entity<Producto>(entity =>
        {
            entity.Property(p => p.PrecioVenta).HasPrecision(12, 2);
            entity.Property(p => p.Costo).HasPrecision(12, 2);
            // Único entre los activos, como la placa y la serie: un código dado de baja se reutiliza.
            entity.HasIndex(p => p.Codigo)
                .IsUnique()
                .HasFilter("\"Activo\" = true");
        });

        modelBuilder.Entity<MovimientoInventario>(entity =>
        {
            entity.Property(m => m.CostoUnitario).HasPrecision(12, 2);
        });

        // Cada moto del inventario: serie única entre las activas, como en las unidades de los clientes.
        modelBuilder.Entity<UnidadInventario>(entity =>
        {
            entity.ToTable("UnidadesInventario");
            entity.Property(u => u.NumeroSerieVIN).HasMaxLength(50);
            entity.Property(u => u.NumeroMotor).HasMaxLength(50);
            entity.Property(u => u.Color).HasMaxLength(50);
            entity.Property(u => u.Dua).HasMaxLength(50);
            entity.Property(u => u.ItemDua).HasMaxLength(20);
            entity.Property(u => u.CostoUnitario).HasPrecision(12, 2);

            entity.HasIndex(u => u.NumeroSerieVIN)
                .IsUnique()
                .HasFilter("\"Activo\" = true");
            entity.HasIndex(u => new { u.ProductoId, u.Estado });

            entity.HasOne(u => u.Producto).WithMany().HasForeignKey(u => u.ProductoId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(u => u.Compra).WithMany().HasForeignKey(u => u.CompraId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(u => u.Venta).WithMany().HasForeignKey(u => u.VentaId).OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(u => u.Vehiculo).WithMany().HasForeignKey(u => u.VehiculoId).OnDelete(DeleteBehavior.SetNull);
        });

        // Vehiculo: placa opcional con índice único filtrado por unidades activas con placa, índices de búsqueda y precisión
        modelBuilder.Entity<Vehiculo>(entity =>
        {
            entity.Property(v => v.LecturaMedidorActual).HasPrecision(12, 2);
            entity.Property(v => v.ValorEstimado).HasPrecision(12, 2);
            entity.Property(v => v.HorasUso).HasPrecision(12, 2);

            entity.HasIndex(v => v.Placa)
                .IsUnique()
                .HasFilter("\"Activo\" = true AND \"Placa\" IS NOT NULL AND \"Placa\" <> ''");

            // Cada unidad activa tiene una serie distinta (VIN o número de serie), guardada en mayúsculas.
            entity.HasIndex(v => v.NumeroSerieVIN)
                .IsUnique()
                .HasFilter("\"Activo\" = true AND \"NumeroSerieVIN\" IS NOT NULL AND \"NumeroSerieVIN\" <> ''");
            entity.HasIndex(v => v.NumeroMotor);
            entity.HasIndex(v => v.Modelo);
            entity.HasIndex(v => v.Marca);
        });

        // Relación Usuario-Cliente e índice único filtrado de NumeroDocumento para clientes activos
        modelBuilder.Entity<Cliente>(entity =>
        {
            entity.HasOne(c => c.Usuario)
                .WithMany()
                .HasForeignKey(c => c.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(c => c.UsuarioId)
                .IsUnique()
                .HasFilter("\"Activo\" = true AND \"UsuarioId\" IS NOT NULL");

            entity.HasIndex(c => c.NumeroDocumento)
                .IsUnique()
                .HasFilter("\"Activo\" = true AND \"NumeroDocumento\" IS NOT NULL AND \"NumeroDocumento\" <> ''");

            // SHA-256 en hexadecimal.
            entity.Property(c => c.CodigoActivacionHash).HasMaxLength(64);
        });

        // --- Propiedades calculadas ---
        modelBuilder.Entity<DetalleServicio>().Ignore(d => d.Subtotal);
        modelBuilder.Entity<DetalleServicio>().Ignore(d => d.ValorReferencial);
        modelBuilder.Entity<DetalleVenta>().Ignore(d => d.Subtotal);
        modelBuilder.Entity<DetalleVenta>().Ignore(d => d.ValorReferencial);
        modelBuilder.Entity<DetallePedidoLima>().Ignore(d => d.Subtotal);

        modelBuilder.HasSequence<long>("OrdenServicioNumeroSeq")
            .StartsAt(1)
            .IncrementsBy(1);

        modelBuilder.HasSequence<long>("CitaNumeroSeq")
            .StartsAt(1)
            .IncrementsBy(1);

        modelBuilder.HasSequence<long>("PedidoLimaNumeroSeq")
            .StartsAt(1)
            .IncrementsBy(1);

        modelBuilder.HasSequence<long>("CompraNumeroSeq")
            .StartsAt(1)
            .IncrementsBy(1);

        // Configuración de Empresa
        modelBuilder.Entity<ConfiguracionEmpresa>(entity =>
        {
            entity.Property(c => c.PorcentajeIgv).HasPrecision(5, 2);
            entity.Property(c => c.TipoCambioVigente).HasPrecision(8, 4);
        });

        // Tipo de Cambio
        modelBuilder.Entity<HistorialTipoCambio>(entity =>
        {
            entity.Property(h => h.ValorCompra).HasPrecision(8, 4);
            entity.Property(h => h.ValorVenta).HasPrecision(8, 4);

            entity.HasOne(h => h.Usuario)
                .WithMany()
                .HasForeignKey(h => h.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(h => h.FechaVigencia);
        });

        // Caja Chica
        modelBuilder.Entity<CajaChica>(entity =>
        {
            entity.Property(c => c.MontoApertura).HasPrecision(12, 2);
            entity.Property(c => c.MontoCierre).HasPrecision(12, 2);
            entity.Property(c => c.SaldoCalculado).HasPrecision(12, 2);

            entity.HasOne(c => c.UsuarioApertura)
                .WithMany()
                .HasForeignKey(c => c.UsuarioAperturaId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(c => c.UsuarioCierre)
                .WithMany()
                .HasForeignKey(c => c.UsuarioCierreId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(c => c.Movimientos)
                .WithOne(m => m.CajaChica)
                .HasForeignKey(m => m.CajaChicaId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(c => c.Estado)
                .IsUnique()
                .HasFilter("\"Estado\" = 0");
            entity.HasIndex(c => c.FechaApertura);
        });

        modelBuilder.Entity<MovimientoCajaChica>(entity =>
        {
            entity.Property(m => m.Monto).HasPrecision(12, 2);

            entity.HasOne(m => m.Usuario)
                .WithMany()
                .HasForeignKey(m => m.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(m => m.CajaChicaId);
            entity.HasIndex(m => m.Fecha);
            entity.HasIndex(m => m.Tipo);
        });

        // Catálogo de Servicios
        modelBuilder.Entity<Servicio>(entity =>
        {
            entity.Property(s => s.PrecioSugerido).HasPrecision(12, 2);
            entity.HasIndex(s => s.Nombre);
        });

        // --- Evitar borrado en cascada accidental y configurar Taller ---
        modelBuilder.Entity<OrdenServicio>(entity =>
        {
            entity.HasOne(o => o.Vehiculo)
                .WithMany(v => v.OrdenesServicio)
                .HasForeignKey(o => o.VehiculoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(o => o.Cliente)
                .WithMany()
                .HasForeignKey(o => o.ClienteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(o => o.LecturaMedidorIngreso).HasPrecision(12, 2);
            entity.Property(o => o.HorasUsoIngreso).HasPrecision(12, 2);
            entity.Property(o => o.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(o => o.SubtotalExonerado).HasPrecision(12, 2);
            entity.Property(o => o.SubtotalInafecto).HasPrecision(12, 2);
            entity.Property(o => o.SubtotalGratuito).HasPrecision(12, 2);
            entity.Property(o => o.MontoIgv).HasPrecision(12, 2);
            entity.Property(o => o.Total).HasPrecision(12, 2);

            entity.HasOne(o => o.UsuarioAprobacionGerencia)
                .WithMany()
                .HasForeignKey(o => o.UsuarioAprobacionGerenciaId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(o => o.NumeroOrden)
                .IsUnique();
            entity.HasIndex(o => o.FechaIngreso);
            entity.HasIndex(o => o.ClienteId);

            entity.Property(o => o.ReportarAYamaha)
                .HasDefaultValue(false)
                .IsRequired();
            entity.HasIndex(o => new { o.ReportarAYamaha, o.Activo });
        });

        modelBuilder.Entity<HistorialEstadoOrden>(entity =>
        {
            entity.ToTable("HistorialEstadosOrden");

            entity.HasOne(h => h.OrdenServicio)
                .WithMany(o => o.HistorialEstados)
                .HasForeignKey(h => h.OrdenServicioId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(h => h.Usuario)
                .WithMany()
                .HasForeignKey(h => h.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(h => h.OrdenServicioId);
            entity.HasIndex(h => h.FechaCambio);
        });

        modelBuilder.Entity<DetalleServicio>(entity =>
        {
            entity.Property(d => d.PrecioUnitario).HasPrecision(12, 2);
            entity.Property(d => d.PrecioUnitarioConIgv).HasPrecision(12, 2);
            entity.Property(d => d.CostoUnitarioHistorico).HasPrecision(12, 2);
            entity.Property(d => d.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(d => d.PorcentajeIgvAplicado).HasPrecision(5, 2);
            entity.Property(d => d.MontoIgv).HasPrecision(12, 2);
            entity.Property(d => d.Total).HasPrecision(12, 2);

            entity.HasOne(d => d.OrdenServicio)
                .WithMany(o => o.Detalles)
                .HasForeignKey(d => d.OrdenServicioId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Producto)
                .WithMany()
                .HasForeignKey(d => d.ProductoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Servicio)
                .WithMany()
                .HasForeignKey(d => d.ServicioId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // Borradores y notas técnicas de OS (desacoplados de detalles comerciales e inventario)
        modelBuilder.Entity<BorradorTrabajoOrden>(entity =>
        {
            entity.ToTable("BorradoresTrabajoOrden");

            entity.Property(b => b.Titulo).HasMaxLength(200);
            entity.Property(b => b.ObservacionesTecnicas).HasMaxLength(2000);
            entity.Property(b => b.MotivoRevision).HasMaxLength(1000);

            entity.HasOne(b => b.OrdenServicio)
                .WithMany()
                .HasForeignKey(b => b.OrdenServicioId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(b => b.TecnicoAutor)
                .WithMany()
                .HasForeignKey(b => b.TecnicoAutorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(b => b.UsuarioEnvio)
                .WithMany()
                .HasForeignKey(b => b.UsuarioEnvioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(b => b.UsuarioRevisor)
                .WithMany()
                .HasForeignKey(b => b.UsuarioRevisorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(b => new { b.OrdenServicioId, b.NumeroSecuencia }).IsUnique();
            entity.HasIndex(b => new { b.OrdenServicioId, b.Activo });
            entity.HasIndex(b => new { b.TecnicoAutorId, b.Estado, b.Activo });
            entity.HasIndex(b => new { b.Estado, b.FechaEnvioRevision });
        });

        modelBuilder.Entity<ItemBorradorTrabajoOrden>(entity =>
        {
            entity.ToTable("ItemsBorradorTrabajoOrden");

            entity.Property(i => i.Descripcion).IsRequired().HasMaxLength(300);
            entity.Property(i => i.Cantidad).HasPrecision(12, 3);
            entity.Property(i => i.UnidadMedida).IsRequired().HasMaxLength(30);
            entity.Property(i => i.Observaciones).HasMaxLength(500);
            entity.Property(i => i.PrecioActualReferencia).HasPrecision(12, 2);
            entity.Property(i => i.PrecioSugerido).HasPrecision(12, 2);
            entity.Property(i => i.MotivoRevisionPrecio).HasMaxLength(500);
            entity.Property(i => i.ObservacionRevisionPrecio).HasMaxLength(500);

            entity.HasOne(i => i.BorradorTrabajoOrden)
                .WithMany(b => b.Items)
                .HasForeignKey(i => i.BorradorTrabajoOrdenId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(i => i.Producto)
                .WithMany()
                .HasForeignKey(i => i.ProductoId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(i => i.Servicio)
                .WithMany()
                .HasForeignKey(i => i.ServicioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(i => i.PrecioRevisadoPor)
                .WithMany()
                .HasForeignKey(i => i.PrecioRevisadoPorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(i => i.DetalleServicioGenerado)
                .WithMany()
                .HasForeignKey(i => i.DetalleServicioGeneradoId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(i => i.AplicadoPor)
                .WithMany()
                .HasForeignKey(i => i.AplicadoPorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(i => i.BorradorTrabajoOrdenId);
            entity.HasIndex(i => i.RequiereRevisionPrecio);
            entity.HasIndex(i => i.DetalleServicioGeneradoId)
                .IsUnique()
                .HasFilter("\"DetalleServicioGeneradoId\" IS NOT NULL");
        });

        modelBuilder.Entity<HistorialBorradorTrabajoOrden>(entity =>
        {
            entity.ToTable("HistorialBorradoresTrabajoOrden");

            entity.Property(h => h.Accion).IsRequired().HasMaxLength(60);
            entity.Property(h => h.Observaciones).HasMaxLength(1000);

            entity.HasOne(h => h.BorradorTrabajoOrden)
                .WithMany(b => b.Historial)
                .HasForeignKey(h => h.BorradorTrabajoOrdenId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(h => h.Usuario)
                .WithMany()
                .HasForeignKey(h => h.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(h => new { h.BorradorTrabajoOrdenId, h.Fecha });
        });

        modelBuilder.Entity<MetodoPago>(entity =>
        {
            entity.HasIndex(m => m.Codigo).IsUnique();
        });

        modelBuilder.Entity<Pago>(entity =>
        {
            entity.Property(p => p.Monto).HasPrecision(12, 2);

            entity.HasOne(p => p.MetodoPago)
                .WithMany()
                .HasForeignKey(p => p.MetodoPagoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(p => p.Venta)
                .WithMany(v => v.Pagos)
                .HasForeignKey(p => p.VentaId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(p => p.OrdenServicio)
                .WithMany(o => o.Pagos)
                .HasForeignKey(p => p.OrdenServicioId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(p => p.Usuario)
                .WithMany()
                .HasForeignKey(p => p.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(p => p.VentaId);
            entity.HasIndex(p => p.OrdenServicioId);
            entity.HasIndex(p => p.Fecha);
        });

        modelBuilder.Entity<Venta>(entity =>
        {
            entity.Property(v => v.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(v => v.SubtotalExonerado).HasPrecision(12, 2);
            entity.Property(v => v.SubtotalInafecto).HasPrecision(12, 2);
            entity.Property(v => v.SubtotalGratuito).HasPrecision(12, 2);
            entity.Property(v => v.MontoIgv).HasPrecision(12, 2);
            entity.Property(v => v.Total).HasPrecision(12, 2);

            entity.Property(v => v.TipoDescuento)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(TipoDescuento.Ninguno)
                .IsRequired();
            entity.Property(v => v.ValorDescuento).HasPrecision(12, 2);
            entity.Property(v => v.SubtotalGravadoBruto).HasPrecision(12, 2);
            entity.Property(v => v.MontoDescuento).HasPrecision(12, 2).HasDefaultValue(0m).IsRequired();
            entity.Property(v => v.MontoDescuentoBase).HasPrecision(12, 2).HasDefaultValue(0m).IsRequired();
            entity.Property(v => v.MontoDescuentoIgv).HasPrecision(12, 2).HasDefaultValue(0m).IsRequired();
            entity.Property(v => v.FactorDescuentoSunat).HasPrecision(10, 5);
            entity.Property(v => v.PorcentajeIgvDescuento).HasPrecision(5, 2);
            entity.Property(v => v.CodigoDescuentoSunat).HasMaxLength(2);
            entity.Property(v => v.MotivoDescuento).HasMaxLength(500);

            entity.HasOne(v => v.DescuentoAplicadoPor)
                .WithMany()
                .HasForeignKey(v => v.DescuentoAplicadoPorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(v => v.Cliente)
                .WithMany()
                .HasForeignKey(v => v.ClienteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(v => v.OrdenServicio)
                .WithMany(o => o.Ventas)
                .HasForeignKey(v => v.OrdenServicioId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(v => v.Declarada)
                .HasDefaultValue(false)
                .IsRequired();
            entity.HasIndex(v => new { v.Declarada, v.Activo });

            entity.Property(v => v.ReportarAYamaha)
                .HasDefaultValue(false)
                .IsRequired();
            entity.HasIndex(v => new { v.ReportarAYamaha, v.Activo });
        });

        modelBuilder.Entity<DetalleVenta>(entity =>
        {
            entity.Property(d => d.PrecioUnitario).HasPrecision(12, 2);
            entity.Property(d => d.PrecioUnitarioConIgv).HasPrecision(12, 2);
            entity.Property(d => d.CostoUnitarioHistorico).HasPrecision(12, 2);
            entity.Property(d => d.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(d => d.PorcentajeIgvAplicado).HasPrecision(5, 2);
            entity.Property(d => d.MontoIgv).HasPrecision(12, 2);
            entity.Property(d => d.Total).HasPrecision(12, 2);

            entity.HasOne(d => d.Producto)
                .WithMany()
                .HasForeignKey(d => d.ProductoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(d => d.Servicio)
                .WithMany()
                .HasForeignKey(d => d.ServicioId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Comprobante>(entity =>
        {
            entity.Property(c => c.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalExonerado).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalInafecto).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalGratuito).HasPrecision(12, 2);
            entity.Property(c => c.PorcentajeIgv).HasPrecision(5, 2);
            entity.Property(c => c.MontoIgv).HasPrecision(12, 2);
            entity.Property(c => c.Total).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalGravadoBruto).HasPrecision(12, 2);
            entity.Property(c => c.MontoDescuentoGlobal).HasPrecision(12, 2).HasDefaultValue(0m).IsRequired();
            entity.Property(c => c.MontoDescuentoBase).HasPrecision(12, 2).HasDefaultValue(0m).IsRequired();
            entity.Property(c => c.MontoDescuentoIgv).HasPrecision(12, 2).HasDefaultValue(0m).IsRequired();
            entity.Property(c => c.FactorDescuentoSunat).HasPrecision(10, 5);
            entity.Property(c => c.CodigoDescuentoSunat).HasMaxLength(2);
            entity.Property(c => c.MotivoDescuento).HasMaxLength(500);

            entity.HasOne(c => c.OrdenServicio)
                .WithMany(o => o.Comprobantes)
                .HasForeignKey(c => c.OrdenServicioId)
                .OnDelete(DeleteBehavior.SetNull);

            // --- Emisión electrónica SUNAT ---
            entity.Property(c => c.EstadoSunat)
                .HasConversion<string>()
                .HasMaxLength(30);

            entity.Property(c => c.Moneda).HasMaxLength(3);
            entity.Property(c => c.TipoCambio).HasPrecision(10, 4);

            entity.Property(c => c.CondicionPago)
                .HasConversion<string>()
                .HasMaxLength(20);

            entity.Property(c => c.ReceptorTipoDocumento).HasMaxLength(1);
            entity.Property(c => c.ReceptorNumeroDocumento).HasMaxLength(20);
            entity.Property(c => c.ReceptorRazonSocial).HasMaxLength(300);
            entity.Property(c => c.ReceptorDireccion).HasMaxLength(500);

            entity.Property(c => c.SunatTicket).HasMaxLength(64);
            entity.Property(c => c.SunatCodigoRespuesta).HasMaxLength(10);
            entity.Property(c => c.SunatDescripcionRespuesta).HasMaxLength(1000);

            entity.Property(c => c.XmlRutaRelativa).HasMaxLength(500);
            entity.Property(c => c.XmlHashSha256).HasMaxLength(64);
            entity.Property(c => c.CdrRutaRelativa).HasMaxLength(500);
            entity.Property(c => c.CdrHashSha256).HasMaxLength(64);
            entity.Property(c => c.HashFirma).HasMaxLength(100);

            entity.Property(c => c.CodigoMotivoNota).HasMaxLength(2);
            entity.Property(c => c.MotivoNota).HasMaxLength(500);

            entity.Property(c => c.CodigoTipoOperacion).HasMaxLength(4);
            entity.Property(c => c.DetraccionCodigoBienServicio).HasMaxLength(3);
            entity.Property(c => c.DetraccionPorcentaje).HasPrecision(5, 2);
            entity.Property(c => c.DetraccionMonto).HasPrecision(12, 2);
            entity.Property(c => c.DetraccionCuentaBanco).HasMaxLength(50);
            entity.Property(c => c.DetraccionMedioPagoCodigo).HasMaxLength(3);
            entity.Property(c => c.MontoNetoPendiente).HasPrecision(12, 2);

            entity.HasOne(c => c.ComprobanteAfectado)
                .WithMany()
                .HasForeignKey(c => c.ComprobanteAfectadoId)
                .OnDelete(DeleteBehavior.Restrict);

            // Venta ↔ Comprobante: una venta tiene a lo sumo un comprobante (factura/boleta). Una
            // nota de crédito/débito no tiene venta (VentaId nulo) y se vincula por ComprobanteAfectadoId.
            entity.HasOne(c => c.Venta)
                .WithOne(v => v.Comprobante)
                .HasForeignKey<Comprobante>(c => c.VentaId)
                .OnDelete(DeleteBehavior.Cascade)
                .IsRequired(false);

            // Índice único filtrado: una sola venta por comprobante, pero muchas notas sin venta.
            entity.HasIndex(c => c.VentaId)
                .IsUnique()
                .HasFilter("\"VentaId\" IS NOT NULL");

            entity.HasIndex(c => c.EstadoSunat);
            entity.HasIndex(c => c.ComprobanteAfectadoId);

            // Un mismo tipo, serie y número no se repite: SUNAT identifica el comprobante así.
            // Un anulado conserva su número (sigue Activo con Estado = "Anulado").
            entity.HasIndex(c => new { c.Tipo, c.Serie, c.Numero })
                .IsUnique()
                .HasFilter("\"Activo\" = true AND \"Serie\" IS NOT NULL AND \"Numero\" IS NOT NULL");
        });

        modelBuilder.Entity<CuotaComprobante>(entity =>
        {
            entity.ToTable("CuotasComprobante");
            entity.Property(c => c.Monto).HasPrecision(12, 2);
            entity.HasOne(c => c.Comprobante)
                .WithMany(c => c.Cuotas)
                .HasForeignKey(c => c.ComprobanteId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(c => c.ComprobanteId);
        });

        // --- Facturación electrónica SUNAT ---
        modelBuilder.Entity<EmisorElectronico>(entity =>
        {
            entity.ToTable("EmisoresElectronicos");

            entity.Property(e => e.Ruc).IsRequired().HasMaxLength(11);
            entity.Property(e => e.RazonSocial).IsRequired().HasMaxLength(300);
            entity.Property(e => e.NombreComercial).HasMaxLength(300);
            entity.Property(e => e.DireccionFiscal).IsRequired().HasMaxLength(500);
            entity.Property(e => e.Ubigeo).IsRequired().HasMaxLength(6);
            entity.Property(e => e.CodigoEstablecimiento).IsRequired().HasMaxLength(4);
            entity.Property(e => e.CuentaDetracciones).HasMaxLength(50);
            entity.Property(e => e.MedioPagoDetraccionCodigo).HasMaxLength(3);
            entity.Property(e => e.UsuarioSolPrincipal).HasMaxLength(50);

            entity.Property(e => e.Ambiente)
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();

            entity.Property(e => e.CertificadoRutaRelativa).HasMaxLength(500);
            entity.Property(e => e.CertificadoTitular).HasMaxLength(300);
            entity.Property(e => e.CertificadoThumbprint).HasMaxLength(100);

            // Un emisor activo por RUC.
            entity.HasIndex(e => e.Ruc)
                .IsUnique()
                .HasFilter("\"Activo\" = true");
        });

        modelBuilder.Entity<SerieComprobante>(entity =>
        {
            entity.ToTable("SeriesComprobante");

            entity.Property(s => s.TipoComprobante)
                .HasConversion<string>()
                .HasMaxLength(20)
                .IsRequired();

            entity.Property(s => s.Serie).IsRequired().HasMaxLength(4);
            entity.Property(s => s.Descripcion).HasMaxLength(200);

            // Una sola serie activa por (Tipo, Serie): base del correlativo con bloqueo de fila.
            entity.HasIndex(s => new { s.TipoComprobante, s.Serie })
                .IsUnique()
                .HasFilter("\"Activo\" = true");
        });

        modelBuilder.Entity<OutboxComprobante>(entity =>
        {
            entity.ToTable("OutboxComprobantes");

            entity.Property(o => o.IdempotencyKey).IsRequired().HasMaxLength(128);
            entity.Property(o => o.ReferenciaLote).HasMaxLength(64);
            entity.Property(o => o.Ticket).HasMaxLength(64);
            entity.Property(o => o.UltimoError).HasMaxLength(500);
            entity.Property(o => o.HistorialIntentosJson).HasMaxLength(4000);

            entity.HasOne(o => o.Comprobante)
                .WithMany()
                .HasForeignKey(o => o.ComprobanteId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(o => o.ResumenDiario)
                .WithMany()
                .HasForeignKey(o => o.ResumenDiarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(o => o.IdempotencyKey).IsUnique();
            entity.HasIndex(o => new { o.Estado, o.ProximoIntentoUtc, o.ReservadoHastaUtc });
            entity.HasIndex(o => o.ComprobanteId);
            entity.HasIndex(o => o.ResumenDiarioId);
        });

        modelBuilder.Entity<ResumenDiario>(entity =>
        {
            entity.ToTable("ResumenesDiarios");

            entity.Property(r => r.Tipo).IsRequired().HasMaxLength(2);
            entity.Property(r => r.Identificador).IsRequired().HasMaxLength(20);
            entity.Property(r => r.Estado).HasConversion<string>().HasMaxLength(30);
            entity.Property(r => r.Ticket).HasMaxLength(64);
            entity.Property(r => r.SunatCodigoRespuesta).HasMaxLength(10);
            entity.Property(r => r.SunatDescripcionRespuesta).HasMaxLength(1000);
            entity.Property(r => r.XmlRutaRelativa).HasMaxLength(500);
            entity.Property(r => r.XmlHashSha256).HasMaxLength(64);
            entity.Property(r => r.CdrRutaRelativa).HasMaxLength(500);
            entity.Property(r => r.CdrHashSha256).HasMaxLength(64);

            entity.HasIndex(r => r.Identificador).IsUnique();
            entity.HasIndex(r => r.Estado);
        });

        modelBuilder.Entity<ResumenDiarioDetalle>(entity =>
        {
            entity.ToTable("ResumenDiarioDetalles");

            entity.HasOne(d => d.ResumenDiario)
                .WithMany(r => r.Detalles)
                .HasForeignKey(d => d.ResumenDiarioId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(d => d.Comprobante)
                .WithMany()
                .HasForeignKey(d => d.ComprobanteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(d => d.MotivoBaja).HasMaxLength(500);

            entity.HasIndex(d => new { d.ResumenDiarioId, d.Linea }).IsUnique();
            entity.HasIndex(d => d.ComprobanteId);
        });

        modelBuilder.Entity<DetalleNota>(entity =>
        {
            entity.ToTable("DetallesNota");

            entity.Property(d => d.Descripcion).IsRequired().HasMaxLength(500);
            entity.Property(d => d.CodigoInterno).HasMaxLength(50);
            entity.Property(d => d.CodigoProductoSunat).HasMaxLength(10);
            entity.Property(d => d.CodigoUnidad).IsRequired().HasMaxLength(5);
            entity.Property(d => d.Cantidad).HasPrecision(12, 2);
            entity.Property(d => d.ValorVenta).HasPrecision(12, 2);
            entity.Property(d => d.Igv).HasPrecision(12, 2);
            entity.Property(d => d.PorcentajeIgv).HasPrecision(5, 2);

            entity.HasOne(d => d.Comprobante)
                .WithMany(c => c.DetallesNota)
                .HasForeignKey(d => d.ComprobanteId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(d => d.ComprobanteId);
        });

        modelBuilder.Entity<CorrelativoDiario>(entity =>
        {
            entity.ToTable("CorrelativosDiarios");

            entity.Property(c => c.Tipo).IsRequired().HasMaxLength(2);
            entity.HasIndex(c => new { c.Tipo, c.Fecha }).IsUnique();
        });

        modelBuilder.Entity<ConsultaChatbot>()
            .HasOne(c => c.Cliente)
            .WithMany()
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ConsultaChatbot>()
            .HasOne(c => c.AgenteAsignado)
            .WithMany()
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<ConsultaChatbot>()
            .HasOne(c => c.FaqItem)
            .WithMany()
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<FotoOrdenServicio>(entity =>
        {
            entity.ToTable("FotosOrdenServicio");

            entity.HasOne(f => f.OrdenServicio)
                .WithMany(o => o.Fotos)
                .HasForeignKey(f => f.OrdenServicioId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(f => f.Usuario)
                .WithMany()
                .HasForeignKey(f => f.UsuarioId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.Property(f => f.NombreArchivoOriginal).HasMaxLength(255);
            entity.Property(f => f.NombreArchivoAlmacenado).HasMaxLength(255);
            entity.Property(f => f.RutaRelativa).HasMaxLength(500);
            entity.Property(f => f.ContentType).HasMaxLength(100);
            entity.Property(f => f.Observacion).HasMaxLength(1000);

            entity.HasIndex(f => f.OrdenServicioId);
        });

        // --- Citas / Agenda del Taller ---
        modelBuilder.Entity<Cita>(entity =>
        {
            entity.ToTable("Citas");

            entity.HasOne(c => c.Cliente)
                .WithMany()
                .HasForeignKey(c => c.ClienteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.Vehiculo)
                .WithMany()
                .HasForeignKey(c => c.VehiculoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.OrdenServicio)
                .WithMany()
                .HasForeignKey(c => c.OrdenServicioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(c => c.HistorialEstados)
                .WithOne(h => h.Cita)
                .HasForeignKey(h => h.CitaId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(c => c.NumeroCita).IsUnique();
            entity.HasIndex(c => c.ClienteId);
            entity.HasIndex(c => c.VehiculoId);
            entity.HasIndex(c => c.FechaHoraProgramada);
            entity.HasIndex(c => c.Estado);
        });

        modelBuilder.Entity<HistorialEstadoCita>(entity =>
        {
            entity.ToTable("HistorialEstadosCita");

            entity.HasOne(h => h.Usuario)
                .WithMany()
                .HasForeignKey(h => h.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(h => h.CitaId);
            entity.HasIndex(h => h.Fecha);
        });

        // --- Pedidos Especiales de Lima ---
        modelBuilder.Entity<PedidoLima>(entity =>
        {
            entity.ToTable("PedidosLima");

            entity.Property(p => p.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(p => p.SubtotalExonerado).HasPrecision(12, 2);
            entity.Property(p => p.SubtotalInafecto).HasPrecision(12, 2);
            entity.Property(p => p.PorcentajeIgv).HasPrecision(5, 2);
            entity.Property(p => p.MontoIgv).HasPrecision(12, 2);
            entity.Property(p => p.Total).HasPrecision(12, 2);

            entity.HasOne(p => p.Cliente)
                .WithMany()
                .HasForeignKey(p => p.ClienteId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasMany(p => p.Detalles)
                .WithOne(d => d.PedidoLima)
                .HasForeignKey(d => d.PedidoLimaId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(p => p.HistorialEstados)
                .WithOne(h => h.PedidoLima)
                .HasForeignKey(h => h.PedidoLimaId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(p => p.NumeroPedido).IsUnique();
            entity.HasIndex(p => p.ClienteId);
            entity.HasIndex(p => p.Fecha);
            entity.HasIndex(p => p.Estado);
            entity.HasIndex(p => p.NumeroGuia);
        });

        modelBuilder.Entity<DetallePedidoLima>(entity =>
        {
            entity.ToTable("DetallesPedidoLima");

            entity.Property(d => d.PrecioUnitario).HasPrecision(12, 2);
            entity.Property(d => d.PrecioUnitarioConIgv).HasPrecision(12, 2);
            entity.Property(d => d.CostoUnitarioHistorico).HasPrecision(12, 2);
            entity.Property(d => d.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(d => d.PorcentajeIgvAplicado).HasPrecision(5, 2);
            entity.Property(d => d.MontoIgv).HasPrecision(12, 2);
            entity.Property(d => d.Total).HasPrecision(12, 2);

            entity.HasOne(d => d.Producto)
                .WithMany()
                .HasForeignKey(d => d.ProductoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(d => d.PedidoLimaId);
            entity.HasIndex(d => d.ProductoId);
        });

        modelBuilder.Entity<HistorialEstadoPedidoLima>(entity =>
        {
            entity.ToTable("HistorialEstadosPedidoLima");

            entity.HasOne(h => h.Usuario)
                .WithMany()
                .HasForeignKey(h => h.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(h => h.PedidoLimaId);
            entity.HasIndex(h => h.Fecha);
        });

        modelBuilder.Entity<Pago>(entity =>
        {
            entity.HasOne(p => p.PedidoLima)
                .WithMany(pl => pl.Pagos)
                .HasForeignKey(p => p.PedidoLimaId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(p => p.PedidoLimaId);
        });

        modelBuilder.Entity<MovimientoCajaChica>(entity =>
        {
            entity.HasOne(m => m.Pago)
                .WithMany()
                .HasForeignKey(m => m.PagoId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(m => m.MetodoPago)
                .WithMany()
                .HasForeignKey(m => m.MetodoPagoId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(m => m.PagoId);
            entity.HasIndex(m => m.MetodoPagoId);
        });

        modelBuilder.Entity<Venta>(entity =>
        {
            entity.HasOne(v => v.UsuarioAprobacionGerencia)
                .WithMany()
                .HasForeignKey(v => v.UsuarioAprobacionGerenciaId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PedidoLima>(entity =>
        {
            entity.HasOne(p => p.UsuarioAprobacionGerencia)
                .WithMany()
                .HasForeignKey(p => p.UsuarioAprobacionGerenciaId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<SolicitudAprobacion>(entity =>
        {
            entity.ToTable("SolicitudesAprobacion");

            entity.Property(s => s.Tipo).HasMaxLength(50).IsRequired();
            entity.Property(s => s.Entidad).HasMaxLength(50).IsRequired();
            entity.Property(s => s.EntidadId).HasMaxLength(100).IsRequired();
            entity.Property(s => s.DetalleCambio).HasMaxLength(1000).IsRequired();
            entity.Property(s => s.ClaveObjetivo).HasMaxLength(200);
            entity.HasIndex(s => s.DetalleId);
            entity.Property(s => s.ValorAnterior).HasPrecision(12, 2);
            entity.Property(s => s.ValorSolicitado).HasPrecision(12, 2);
            entity.Property(s => s.Motivo).HasMaxLength(500);
            entity.Property(s => s.UsuarioSolicitanteNombre).HasMaxLength(150);
            entity.Property(s => s.UsuarioAprobadorNombre).HasMaxLength(150);
            entity.Property(s => s.ObservacionesRespuesta).HasMaxLength(500);

            entity.HasOne(s => s.UsuarioSolicitante)
                .WithMany()
                .HasForeignKey(s => s.UsuarioSolicitanteId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(s => s.UsuarioAprobador)
                .WithMany()
                .HasForeignKey(s => s.UsuarioAprobadorId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(s => s.Estado);
            entity.HasIndex(s => s.Entidad);
            entity.HasIndex(s => s.EntidadId);
            entity.HasIndex(s => s.FechaSolicitud);
        });

        // --- Compras a proveedores ---
        modelBuilder.Entity<Proveedor>(entity =>
        {
            entity.ToTable("Proveedores");

            entity.Property(p => p.NumeroDocumento).HasMaxLength(20).IsRequired();
            entity.Property(p => p.RazonSocial).HasMaxLength(200).IsRequired();
            entity.Property(p => p.Telefono).HasMaxLength(30);
            entity.Property(p => p.Email).HasMaxLength(150);
            entity.Property(p => p.Direccion).HasMaxLength(300);
            entity.Property(p => p.Contacto).HasMaxLength(150);

            entity.HasIndex(p => p.NumeroDocumento)
                .IsUnique()
                .HasFilter("\"Activo\" = true");
            entity.HasIndex(p => p.RazonSocial);
        });

        modelBuilder.Entity<Compra>(entity =>
        {
            entity.ToTable("Compras");

            entity.Property(c => c.NumeroCompra).HasMaxLength(20).IsRequired();
            entity.Property(c => c.Serie).HasMaxLength(10).IsRequired();
            entity.Property(c => c.Numero).HasMaxLength(20).IsRequired();
            entity.Property(c => c.TipoCambio).HasPrecision(10, 4);
            entity.Property(c => c.PorcentajeIgv).HasPrecision(5, 2);
            entity.Property(c => c.SubtotalGravado).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalExonerado).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalInafecto).HasPrecision(12, 2);
            entity.Property(c => c.SubtotalGratuito).HasPrecision(12, 2);
            entity.Property(c => c.MontoIgv).HasPrecision(12, 2);
            entity.Property(c => c.Total).HasPrecision(12, 2);
            entity.Property(c => c.TotalSoles).HasPrecision(12, 2);
            entity.Property(c => c.GuiaRemision).HasMaxLength(50);
            entity.Property(c => c.Observaciones).HasMaxLength(500);
            entity.Property(c => c.MotivoAnulacion).HasMaxLength(500);

            entity.HasOne(c => c.Proveedor)
                .WithMany()
                .HasForeignKey(c => c.ProveedorId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.PedidoLima)
                .WithMany()
                .HasForeignKey(c => c.PedidoLimaId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.Usuario)
                .WithMany()
                .HasForeignKey(c => c.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(c => c.UsuarioAnulacion)
                .WithMany()
                .HasForeignKey(c => c.UsuarioAnulacionId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(c => c.Detalles)
                .WithOne(d => d.Compra)
                .HasForeignKey(d => d.CompraId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(c => c.Pagos)
                .WithOne(p => p.Compra)
                .HasForeignKey(p => p.CompraId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(c => c.NumeroCompra).IsUnique();

            // Un comprobante del proveedor se registra una sola vez; anulado, se puede volver a registrar.
            entity.HasIndex(c => new { c.ProveedorId, c.TipoComprobante, c.Serie, c.Numero })
                .IsUnique()
                .HasFilter("\"Activo\" = true AND \"Estado\" = 0");

            entity.HasIndex(c => c.FechaEmision);
            entity.HasIndex(c => c.Estado);
            entity.HasIndex(c => c.PedidoLimaId);
        });

        modelBuilder.Entity<DetalleCompra>(entity =>
        {
            entity.ToTable("DetallesCompra");

            entity.Property(d => d.Descripcion).HasMaxLength(250).IsRequired();
            entity.Property(d => d.PrecioUnitario).HasPrecision(12, 4);
            entity.Property(d => d.Subtotal).HasPrecision(12, 2);
            entity.Property(d => d.MontoIgv).HasPrecision(12, 2);
            entity.Property(d => d.Total).HasPrecision(12, 2);
            entity.Property(d => d.CostoUnitarioSoles).HasPrecision(12, 4);
            entity.Property(d => d.CostoAnteriorProducto).HasPrecision(12, 2);
            entity.Property(d => d.CostoResultanteProducto).HasPrecision(12, 2);

            entity.HasOne(d => d.Producto)
                .WithMany()
                .HasForeignKey(d => d.ProductoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(d => d.CompraId);
            entity.HasIndex(d => d.ProductoId);
        });

        modelBuilder.Entity<PagoCompra>(entity =>
        {
            entity.ToTable("PagosCompra");

            entity.Property(p => p.Monto).HasPrecision(12, 2);
            entity.Property(p => p.MontoSoles).HasPrecision(12, 2);
            entity.Property(p => p.Referencia).HasMaxLength(100);
            entity.Property(p => p.Observaciones).HasMaxLength(500);
            entity.Property(p => p.MotivoAnulacion).HasMaxLength(500);

            entity.HasOne(p => p.MetodoPago)
                .WithMany()
                .HasForeignKey(p => p.MetodoPagoId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(p => p.Usuario)
                .WithMany()
                .HasForeignKey(p => p.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(p => p.UsuarioAnulacion)
                .WithMany()
                .HasForeignKey(p => p.UsuarioAnulacionId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(p => p.CompraId);
            entity.HasIndex(p => p.Fecha);
        });

        modelBuilder.Entity<MovimientoCajaChica>(entity =>
        {
            entity.HasOne(m => m.PagoCompra)
                .WithMany()
                .HasForeignKey(m => m.PagoCompraId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(m => m.PagoCompraId);
        });

        modelBuilder.Entity<MovimientoInventario>(entity =>
        {
            entity.HasIndex(m => m.CompraId);
        });

        // --- Notificaciones ---
        modelBuilder.Entity<DispositivoNotificacion>(entity =>
        {
            entity.ToTable("DispositivosNotificacion");

            entity.Property(d => d.Token).HasMaxLength(500).IsRequired();

            entity.HasOne(d => d.Usuario)
                .WithMany()
                .HasForeignKey(d => d.UsuarioId)
                .OnDelete(DeleteBehavior.Cascade);

            // Un token es una instalación de la app: si otro usuario entra en ese teléfono, el token pasa a él.
            entity.HasIndex(d => d.Token).IsUnique();
            entity.HasIndex(d => d.UsuarioId);
        });

        modelBuilder.Entity<Notificacion>(entity =>
        {
            entity.ToTable("Notificaciones");

            entity.Property(n => n.Titulo).HasMaxLength(120).IsRequired();
            entity.Property(n => n.Mensaje).HasMaxLength(300).IsRequired();
            entity.Property(n => n.Entidad).HasMaxLength(50);
            entity.Property(n => n.ClaveAgrupacion).HasMaxLength(150);
            entity.Property(n => n.UltimoError).HasMaxLength(500);

            entity.HasOne(n => n.Usuario)
                .WithMany()
                .HasForeignKey(n => n.UsuarioId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(n => new { n.UsuarioId, n.FechaLeida });
            entity.HasIndex(n => new { n.EstadoEnvio, n.ProximoIntento });
            entity.HasIndex(n => new { n.UsuarioId, n.ClaveAgrupacion });
        });

        // --- Integración Yamaha v3: Auditoría y Trazabilidad ---
        modelBuilder.Entity<YamahaSyncLog>(entity =>
        {
            entity.ToTable("YamahaSyncLogs");

            entity.HasKey(l => l.Id);

            entity.Property(l => l.Servicio)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(l => l.Estado)
                .HasConversion<string>()
                .HasMaxLength(30)
                .IsRequired();

            entity.Property(l => l.FechaInicio)
                .IsRequired();

            entity.Property(l => l.FechaFin);

            // Rango exportado en Ventas y Servicio Técnico; base del watermark incremental (nulo en Stock).
            entity.Property(l => l.RangoDesdeUtc);
            entity.Property(l => l.RangoHastaUtc);

            entity.Property(l => l.RegistrosProcesados)
                .IsRequired();

            entity.Property(l => l.RegistrosValidos)
                .IsRequired();

            entity.Property(l => l.RegistrosRechazados)
                .IsRequired();

            entity.Property(l => l.PayloadHash)
                .HasMaxLength(YamahaSyncLog.MaxPayloadHashLongitud);

            entity.Property(l => l.CodigoHttp);

            entity.Property(l => l.RespuestaCuerpo)
                .HasMaxLength(YamahaSyncLog.MaxRespuestaCuerpoLongitud);

            entity.Property(l => l.MensajeError)
                .HasMaxLength(YamahaSyncLog.MaxMensajeErrorLongitud);

            entity.Property(l => l.ModoEnvio)
                .HasMaxLength(YamahaSyncLog.MaxModoEnvioLongitud);

            entity.Property(l => l.Exitoso)
                .IsRequired();

            entity.Property(l => l.EsSimulacion)
                .IsRequired();

            entity.HasOne(l => l.Usuario)
                .WithMany()
                .HasForeignKey(l => l.UsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            // Índices operativos sin unicidad para permitir reintentos legítimos
            entity.HasIndex(l => new { l.Servicio, l.FechaInicio });
            entity.HasIndex(l => l.Estado);
            entity.HasIndex(l => l.FechaInicio);
            entity.HasIndex(l => l.Exitoso);
        });

        // --- Integración WhatsApp Business Cloud API ---
        modelBuilder.Entity<ConversacionWhatsApp>(entity =>
        {
            entity.ToTable("ConversacionesWhatsApp");

            entity.Property(c => c.TelefonoE164)
                .IsRequired()
                .HasMaxLength(20);

            entity.Property(c => c.WhatsAppId)
                .HasMaxLength(32);

            entity.Property(c => c.NombrePerfilWhatsApp)
                .HasMaxLength(150);

            entity.HasOne(c => c.Cliente)
                .WithMany()
                .HasForeignKey(c => c.ClienteId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(c => c.AgenteAsignado)
                .WithMany()
                .HasForeignKey(c => c.AgenteAsignadoId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(c => c.TelefonoE164)
                .IsUnique()
                .HasFilter("\"Activo\" = true");

            entity.HasIndex(c => c.WhatsAppId);
            entity.HasIndex(c => c.ClienteId);
            entity.HasIndex(c => new { c.Estado, c.ModoAtencion, c.FechaUltimoMensaje });
            entity.HasIndex(c => c.FechaUltimoMensaje);
        });

        modelBuilder.Entity<MensajeWhatsApp>(entity =>
        {
            entity.ToTable("MensajesWhatsApp");

            entity.Property(m => m.ExternalMessageId)
                .HasMaxLength(128);

            entity.Property(m => m.IdempotencyKey)
                .HasMaxLength(128);

            entity.Property(m => m.ContenidoTexto)
                .HasMaxLength(4096);

            entity.Property(m => m.MediaId)
                .HasMaxLength(128);

            entity.Property(m => m.MediaMimeType)
                .HasMaxLength(100);

            entity.Property(m => m.MediaSha256)
                .HasMaxLength(128);

            entity.Property(m => m.MediaNombreArchivo)
                .HasMaxLength(255);

            entity.Property(m => m.MetadataTecnicaJson)
                .HasMaxLength(2000);

            entity.Property(m => m.ErrorDetalle)
                .HasMaxLength(500);

            entity.HasOne(m => m.Conversacion)
                .WithMany(c => c.Mensajes)
                .HasForeignKey(m => m.ConversacionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(m => m.EnviadoPorUsuario)
                .WithMany()
                .HasForeignKey(m => m.EnviadoPorUsuarioId)
                .OnDelete(DeleteBehavior.SetNull);

            // Unicidad estricta del wamid de Meta para evitar duplicados ante reintentos/concurrencia
            entity.HasIndex(m => m.ExternalMessageId)
                .IsUnique()
                .HasFilter("\"ExternalMessageId\" IS NOT NULL");

            // Unicidad de clave idempotente para evitar envíos salientes duplicados
            entity.HasIndex(m => m.IdempotencyKey)
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL");

            entity.HasIndex(m => new { m.ConversacionId, m.FechaEventoUtc });
            entity.HasIndex(m => new { m.ConversacionId, m.FechaRecepcionUtc });
            entity.HasIndex(m => m.Estado);
        });

        modelBuilder.Entity<OutboxMensajeWhatsApp>(entity =>
        {
            entity.ToTable("OutboxMensajesWhatsApp");

            entity.Property(o => o.DestinatarioE164)
                .IsRequired()
                .HasMaxLength(20);

            entity.Property(o => o.ContenidoTexto)
                .IsRequired()
                .HasMaxLength(4096);

            entity.Property(o => o.IdempotencyKey)
                .IsRequired()
                .HasMaxLength(128);

            entity.Property(o => o.UltimoError)
                .HasMaxLength(500);

            entity.Property(o => o.HistorialIntentosJson)
                .HasMaxLength(4000);

            entity.HasOne(o => o.MensajeWhatsApp)
                .WithOne()
                .HasForeignKey<OutboxMensajeWhatsApp>(o => o.MensajeWhatsAppId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(o => o.MensajeWhatsAppId).IsUnique();
            entity.HasIndex(o => o.IdempotencyKey).IsUnique();
            entity.HasIndex(o => new { o.Estado, o.ProximoIntentoUtc, o.ReservadoHastaUtc });
            entity.HasIndex(o => o.ConversacionId);
        });

        modelBuilder.Entity<EventoWebhookWhatsApp>(entity =>
        {
            entity.ToTable("EventosWebhookWhatsApp");

            entity.Property(e => e.PayloadHashSha256)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(e => e.TipoEvento)
                .IsRequired()
                .HasMaxLength(64);

            entity.Property(e => e.ExternalMessageId)
                .HasMaxLength(128);

            entity.Property(e => e.Resumen)
                .HasMaxLength(500);

            entity.HasIndex(e => e.FechaRecepcionUtc);
            entity.HasIndex(e => e.ExternalMessageId);
            entity.HasIndex(e => e.PayloadHashSha256);
        });
    }
}

namespace CRMTeamBenavides.Api.Configuration.Autorizacion;

public static class PermisosDefinidos
{
    // Usuarios y Roles
    public const string UsuariosVer = "usuarios.ver";
    public const string UsuariosCrear = "usuarios.crear";
    public const string UsuariosEditar = "usuarios.editar";
    public const string UsuariosEliminar = "usuarios.eliminar";
    public const string UsuariosResetPassword = "usuarios.reset_password";
    public const string RolesVer = "roles.ver";
    public const string RolesGestionar = "roles.gestionar";

    // Clientes (CRM)
    public const string ClientesVer = "clientes.ver";
    public const string ClientesCrear = "clientes.crear";
    public const string ClientesEditar = "clientes.editar";
    public const string ClientesEliminar = "clientes.eliminar";

    // Unidades (Vehículos)
    public const string UnidadesVer = "unidades.ver";
    public const string UnidadesCrear = "unidades.crear";
    public const string UnidadesEditar = "unidades.editar";
    public const string UnidadesEliminar = "unidades.eliminar";

    // Órdenes de Servicio
    public const string OrdenesVerTodas = "ordenes.ver_todas";
    public const string OrdenesVerAsignadas = "ordenes.ver_asignadas";
    public const string OrdenesCrear = "ordenes.crear";
    public const string OrdenesEditar = "ordenes.editar";
    public const string OrdenesEditarIdentificacion = "ordenes.editar_identificacion";
    public const string OrdenesDiagnostico = "ordenes.diagnostico";
    public const string OrdenesCambiarEstado = "ordenes.cambiar_estado";
    public const string OrdenesAsignarTecnico = "ordenes.asignar_tecnico";
    public const string OrdenesAprobarGerencia = "ordenes.aprobar_gerencia";
    public const string OrdenesAgregarItems = "ordenes.agregar_items";
    public const string OrdenesBorradoresCrear = "ordenes.borradores_crear";
    public const string OrdenesBorradoresVerTodos = "ordenes.borradores_ver_todos";
    public const string OrdenesBorradoresRevisar = "ordenes.borradores_revisar";
    public const string OrdenesBorradoresAplicar = "ordenes.borradores_aplicar";
    public const string PreciosModificar = "precios.modificar";

    // Inventario y Repuestos
    public const string InventarioVer = "inventario.ver";
    public const string InventarioCrear = "inventario.crear";
    public const string InventarioEditar = "inventario.editar";
    public const string InventarioAjustar = "inventario.ajustar";
    public const string InventarioEliminar = "inventario.eliminar";

    // Catálogo de Servicios
    public const string ServiciosVer = "servicios.ver";
    public const string ServiciosCrear = "servicios.crear";
    public const string ServiciosEditar = "servicios.editar";
    public const string ServiciosEliminar = "servicios.eliminar";

    // Ventas y Comprobantes
    public const string VentasVer = "ventas.ver";
    public const string VentasCrear = "ventas.crear";
    public const string VentasAnular = "ventas.anular";
    public const string VentasDeclarar = "ventas.declarar";
    public const string DescuentosAplicar = "descuentos.aplicar";

    // Caja
    public const string CajaConsultar = "caja.consultar";
    public const string CajaRegistrarIngreso = "caja.registrar_ingreso";
    public const string CajaRegistrarEgreso = "caja.registrar_egreso";
    public const string CajaAperturar = "caja.aperturar";
    public const string CajaCerrar = "caja.cerrar";

    // Reportes y Dashboard
    public const string ReportesVerOperativos = "reportes.ver_operativos";
    public const string ReportesVerFinancieros = "reportes.ver_financieros";

    // Configuración y Auditoría
    public const string ConfiguracionEditar = "configuracion.editar";
    public const string AuditoriaVer = "auditoria.ver";

    // Portal Cliente
    public const string PortalAcceso = "portal.acceso";

    // Citas / Agenda del Taller
    public const string CitasVer = "citas.ver";
    public const string CitasCrear = "citas.crear";
    public const string CitasEditar = "citas.editar";
    public const string CitasCancelar = "citas.cancelar";

    // Pedidos Lima
    public const string PedidosLimaVer = "pedidos_lima.ver";
    public const string PedidosLimaCrear = "pedidos_lima.crear";
    public const string PedidosLimaEditar = "pedidos_lima.editar";
    public const string PedidosLimaDespachar = "pedidos_lima.despachar";
    public const string PedidosLimaCancelar = "pedidos_lima.cancelar";

    // Compras a proveedores
    public const string ComprasVer = "compras.ver";
    public const string ComprasRegistrar = "compras.registrar";
    public const string ComprasAnular = "compras.anular";

    // WhatsApp Business Cloud API
    public const string WhatsAppVer = "whatsapp.ver";
    public const string WhatsAppGestionar = "whatsapp.gestionar";

    public static readonly IReadOnlyList<string> Todos = new[]
    {
        UsuariosVer, UsuariosCrear, UsuariosEditar, UsuariosEliminar, UsuariosResetPassword,
        RolesVer, RolesGestionar,
        ClientesVer, ClientesCrear, ClientesEditar, ClientesEliminar,
        UnidadesVer, UnidadesCrear, UnidadesEditar, UnidadesEliminar,
        OrdenesVerTodas, OrdenesVerAsignadas, OrdenesCrear, OrdenesEditar, OrdenesEditarIdentificacion, OrdenesDiagnostico,
        OrdenesCambiarEstado, OrdenesAsignarTecnico, OrdenesAprobarGerencia, OrdenesAgregarItems,
        OrdenesBorradoresCrear, OrdenesBorradoresVerTodos, OrdenesBorradoresRevisar, OrdenesBorradoresAplicar,
        PreciosModificar,
        InventarioVer, InventarioCrear, InventarioEditar, InventarioAjustar, InventarioEliminar,
        ServiciosVer, ServiciosCrear, ServiciosEditar, ServiciosEliminar,
        VentasVer, VentasCrear, VentasAnular, VentasDeclarar, DescuentosAplicar,
        CajaConsultar, CajaRegistrarIngreso, CajaRegistrarEgreso, CajaAperturar, CajaCerrar,
        ReportesVerOperativos, ReportesVerFinancieros,
        ConfiguracionEditar, AuditoriaVer,
        PortalAcceso,
        CitasVer, CitasCrear, CitasEditar, CitasCancelar,
        PedidosLimaVer, PedidosLimaCrear, PedidosLimaEditar, PedidosLimaDespachar, PedidosLimaCancelar,
        ComprasVer, ComprasRegistrar, ComprasAnular,
        WhatsAppVer, WhatsAppGestionar
    };
}

public static class RolesDefinidos
{
    public const string GerenciaAdmin = "Gerencia/Admin";
    public const string Recepcion = "Recepcion";
    public const string Tecnico = "Tecnico";
    public const string Vendedor = "Vendedor";
    public const string Cliente = "Cliente";

    public static readonly IReadOnlyList<string> Todos = new[]
    {
        GerenciaAdmin, Recepcion, Tecnico, Vendedor, Cliente
    };
}

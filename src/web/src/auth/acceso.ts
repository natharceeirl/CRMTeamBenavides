/**
 * Códigos de permiso del backend (PermisosDefinidos en
 * src/CRMTeamBenavides.Api/Configuration/Autorizacion/Permisos.cs).
 *
 * La API es la que decide: aquí solo se usan para no mostrar lo que igual
 * respondería 403.
 */
export const PERMISOS = {
  usuariosVer: 'usuarios.ver',
  usuariosCrear: 'usuarios.crear',
  usuariosEditar: 'usuarios.editar',
  usuariosEliminar: 'usuarios.eliminar',
  usuariosResetPassword: 'usuarios.reset_password',
  rolesVer: 'roles.ver',
  rolesGestionar: 'roles.gestionar',
  clientesVer: 'clientes.ver',
  clientesCrear: 'clientes.crear',
  clientesEditar: 'clientes.editar',
  clientesEliminar: 'clientes.eliminar',
  unidadesVer: 'unidades.ver',
  unidadesCrear: 'unidades.crear',
  unidadesEditar: 'unidades.editar',
  unidadesEliminar: 'unidades.eliminar',
  ordenesVerTodas: 'ordenes.ver_todas',
  ordenesVerAsignadas: 'ordenes.ver_asignadas',
  ordenesCrear: 'ordenes.crear',
  ordenesEditar: 'ordenes.editar',
  ordenesEditarIdentificacion: 'ordenes.editar_identificacion',
  ordenesDiagnostico: 'ordenes.diagnostico',
  ordenesCambiarEstado: 'ordenes.cambiar_estado',
  ordenesAsignarTecnico: 'ordenes.asignar_tecnico',
  ordenesAprobarGerencia: 'ordenes.aprobar_gerencia',
  ordenesAgregarItems: 'ordenes.agregar_items',
  ordenesBorradoresCrear: 'ordenes.borradores_crear',
  ordenesBorradoresVerTodos: 'ordenes.borradores_ver_todos',
  ordenesBorradoresRevisar: 'ordenes.borradores_revisar',
  ordenesBorradoresAplicar: 'ordenes.borradores_aplicar',
  preciosModificar: 'precios.modificar',
  serviciosVer: 'servicios.ver',
  serviciosCrear: 'servicios.crear',
  serviciosEditar: 'servicios.editar',
  serviciosEliminar: 'servicios.eliminar',
  inventarioVer: 'inventario.ver',
  inventarioCrear: 'inventario.crear',
  inventarioEditar: 'inventario.editar',
  inventarioAjustar: 'inventario.ajustar',
  inventarioEliminar: 'inventario.eliminar',
  ventasVer: 'ventas.ver',
  ventasCrear: 'ventas.crear',
  ventasAnular: 'ventas.anular',
  ventasDeclarar: 'ventas.declarar',
  descuentosAplicar: 'descuentos.aplicar',
  cajaConsultar: 'caja.consultar',
  cajaRegistrarIngreso: 'caja.registrar_ingreso',
  cajaRegistrarEgreso: 'caja.registrar_egreso',
  cajaAperturar: 'caja.aperturar',
  cajaCerrar: 'caja.cerrar',
  citasVer: 'citas.ver',
  citasCrear: 'citas.crear',
  citasEditar: 'citas.editar',
  citasCancelar: 'citas.cancelar',
  pedidosLimaVer: 'pedidos_lima.ver',
  pedidosLimaCrear: 'pedidos_lima.crear',
  pedidosLimaEditar: 'pedidos_lima.editar',
  pedidosLimaDespachar: 'pedidos_lima.despachar',
  pedidosLimaCancelar: 'pedidos_lima.cancelar',
  comprasVer: 'compras.ver',
  comprasRegistrar: 'compras.registrar',
  comprasAnular: 'compras.anular',
  reportesVerOperativos: 'reportes.ver_operativos',
  reportesVerFinancieros: 'reportes.ver_financieros',
  configuracionEditar: 'configuracion.editar',
  auditoriaVer: 'auditoria.ver',
  portalAcceso: 'portal.acceso',
} as const

/** Quién puede entrar a una pantalla: basta con cumplir una de las condiciones que tenga. */
export type Acceso = {
  permiso?: string
  permisos?: string[]
  roles?: string[]
}

type SesionAcceso = {
  esGerencia: boolean
  roles: string[]
  tienePermiso: (permiso: string) => boolean
  tieneAlgunPermiso: (permisos: string[]) => boolean
}

const ROLES_PERSONAL = ['Gerencia/Admin', 'Admin', 'Recepcion', 'Recepción', 'Tecnico', 'Técnico', 'Vendedor']

/**
 * En la orden de servicio, Gerencia, Recepción y quien tiene `precios.modificar`
 * fijan un precio fuera de lista sin pedir aprobación, igual que el backend. En
 * ventas y pedidos a Lima la aprobación sigue siendo para todos.
 */
export function fijaPreciosDeOrdenSinAprobacion(sesion: SesionAcceso & { esRecepcion: boolean }): boolean {
  return sesion.esGerencia || sesion.esRecepcion || sesion.tienePermiso(PERMISOS.preciosModificar)
}

export function esSoloCliente(sesion: SesionAcceso): boolean {
  return sesion.roles.includes('Cliente') && !sesion.roles.some((rol) => ROLES_PERSONAL.includes(rol))
}

const esPantallaDePortal = (acceso: Acceso) =>
  acceso.permiso === PERMISOS.portalAcceso || (acceso.permisos?.includes(PERMISOS.portalAcceso) ?? false)

export function cumpleAcceso(acceso: Acceso, sesion: SesionAcceso): boolean {
  // El portal es la vista del cliente. El personal no la usa, ni siquiera
  // Gerencia, que tiene todos los permisos.
  if (esPantallaDePortal(acceso)) {
    return esSoloCliente(sesion) && sesion.tienePermiso(PERMISOS.portalAcceso)
  }

  // Un cliente solo puede ingresar al Portal del Cliente; nunca a pantallas operativas o administrativas del taller
  if (esSoloCliente(sesion)) return false

  if (sesion.esGerencia) return true

  if (acceso.roles && !acceso.roles.some((rol) => sesion.roles.includes(rol))) return false
  if (acceso.permiso && !sesion.tienePermiso(acceso.permiso)) return false
  if (acceso.permisos && !sesion.tieneAlgunPermiso(acceso.permisos)) return false
  return true
}

export type EnlaceMenu = Acceso & {
  ruta: string
  texto: string
  exacto?: boolean
}

export const ACCESO_PORTAL: Acceso = {
  permiso: PERMISOS.portalAcceso,
}

export const ACCESO_ORDENES: Acceso = {
  permisos: [PERMISOS.ordenesVerTodas, PERMISOS.ordenesVerAsignadas],
}

export const ACCESO_APROBACIONES: Acceso = {
  permisos: [
    PERMISOS.ordenesAprobarGerencia,
    PERMISOS.ordenesBorradoresVerTodos,
    PERMISOS.ordenesBorradoresRevisar,
  ],
}

/** La bandeja del chatbot no tiene permiso propio en el backend: se limita por rol. */
export const ACCESO_CHATBOT: Acceso = {
  roles: ['Gerencia/Admin', 'Admin', 'Recepcion', 'Recepción'],
}

/** El menú, en orden. La primera pantalla permitida es la de inicio del usuario. */
export const enlaces: EnlaceMenu[] = [
  { ruta: '/portal', texto: 'Mi Portal', exacto: true, permiso: PERMISOS.portalAcceso },
  { ruta: '/', texto: 'Tablero', exacto: true, permiso: PERMISOS.reportesVerOperativos },
  { ruta: '/aprobaciones', texto: 'Aprobaciones', ...ACCESO_APROBACIONES },
  { ruta: '/ordenes', texto: 'Órdenes', ...ACCESO_ORDENES },
  { ruta: '/citas', texto: 'Agenda', permiso: PERMISOS.citasVer },
  { ruta: '/clientes', texto: 'Clientes', permiso: PERMISOS.clientesVer },
  { ruta: '/unidades', texto: 'Unidades', permiso: PERMISOS.unidadesVer },
  { ruta: '/repuestos', texto: 'Inventario', permiso: PERMISOS.inventarioVer },
  { ruta: '/compras', texto: 'Compras', permiso: PERMISOS.comprasVer },
  { ruta: '/pedidos-lima', texto: 'Pedidos a Lima', permiso: PERMISOS.pedidosLimaVer },
  { ruta: '/ventas', texto: 'Ventas', permiso: PERMISOS.ventasVer },
  { ruta: '/caja', texto: 'Caja chica', permiso: PERMISOS.cajaConsultar },
  { ruta: '/reportes', texto: 'Reportes', permiso: PERMISOS.reportesVerOperativos },
  { ruta: '/chatbot', texto: 'Chatbot', ...ACCESO_CHATBOT },
  { ruta: '/usuarios', texto: 'Usuarios', permiso: PERMISOS.usuariosVer },
  { ruta: '/facturacion', texto: 'Facturación electrónica', permiso: PERMISOS.configuracionEditar },
  { ruta: '/auditoria', texto: 'Auditoría', permiso: PERMISOS.auditoriaVer },
  { ruta: '/configuracion', texto: 'Configuración', permiso: PERMISOS.configuracionEditar },
  { ruta: '/importaciones', texto: 'Importar datos', permiso: PERMISOS.configuracionEditar },
]

/** Primera pantalla del menú a la que puede entrar, o null si no tiene ninguna. */
export function rutaInicial(sesion: SesionAcceso): string | null {
  if (esSoloCliente(sesion)) {
    return sesion.tienePermiso(PERMISOS.portalAcceso) ? '/portal' : null
  }
  const enlacesPersonal = enlaces.filter((e) => e.ruta !== '/portal')
  return enlacesPersonal.find((enlace) => cumpleAcceso(enlace, sesion))?.ruta ?? null
}

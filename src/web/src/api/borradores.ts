import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { solicitar } from './http'
import { avisoSegun } from './avisos'
import { clavesOrdenes, ESTADO, esEstadoTerminal } from './ordenes'
import { clavesInventario } from './inventario'
import type {
  AccionRevisionBorrador,
  ActualizarBorradorTrabajoRequest,
  AplicarBorradorAOrdenRequest,
  BorradorTrabajoDetalleResponse,
  BorradorTrabajoResumenResponse,
  CrearBorradorTrabajoRequest,
  EstadoBorradorTrabajo,
  MarcarPrecioRevisadoItemRequest,
  ResultadoAplicarBorradorResponse,
  RevisarBorradorTrabajoRequest,
  TipoConceptoBorrador,
} from './tipos'
import type { TonoEstado } from '../components/EtiquetaEstado'

export const ESTADO_BORRADOR = {
  borrador: 0,
  enviadoRevision: 1,
  observado: 2,
  aprobado: 3,
  rechazado: 4,
} as const

export const nombresEstadoBorrador: Record<number, string> = {
  [ESTADO_BORRADOR.borrador]: 'Borrador',
  [ESTADO_BORRADOR.enviadoRevision]: 'Enviado a revisión',
  [ESTADO_BORRADOR.observado]: 'Observado',
  [ESTADO_BORRADOR.aprobado]: 'Aprobado',
  [ESTADO_BORRADOR.rechazado]: 'Rechazado',
}

export const tonoEstadoBorrador: Record<number, TonoEstado> = {
  [ESTADO_BORRADOR.borrador]: 'neutro',
  [ESTADO_BORRADOR.enviadoRevision]: 'alerta',
  [ESTADO_BORRADOR.observado]: 'suave',
  [ESTADO_BORRADOR.aprobado]: 'hecho',
  [ESTADO_BORRADOR.rechazado]: 'apagado',
}

export const TIPO_CONCEPTO_BORRADOR = {
  repuesto: 0,
  materialConsumible: 1,
  trabajoRealizado: 2,
  servicioCatalogo: 3,
  otroGasto: 4,
} as const

export const nombresTipoConceptoBorrador: Record<number, string> = {
  [TIPO_CONCEPTO_BORRADOR.repuesto]: 'Repuesto',
  [TIPO_CONCEPTO_BORRADOR.materialConsumible]: 'Material / consumible',
  [TIPO_CONCEPTO_BORRADOR.trabajoRealizado]: 'Trabajo realizado',
  [TIPO_CONCEPTO_BORRADOR.servicioCatalogo]: 'Servicio de catálogo',
  [TIPO_CONCEPTO_BORRADOR.otroGasto]: 'Otro gasto',
}

export const opcionesTipoConceptoBorrador: { value: TipoConceptoBorrador; label: string }[] = [
  { value: TIPO_CONCEPTO_BORRADOR.repuesto, label: 'Repuesto' },
  { value: TIPO_CONCEPTO_BORRADOR.materialConsumible, label: 'Material / consumible' },
  { value: TIPO_CONCEPTO_BORRADOR.trabajoRealizado, label: 'Trabajo realizado' },
  { value: TIPO_CONCEPTO_BORRADOR.servicioCatalogo, label: 'Servicio de catálogo' },
  { value: TIPO_CONCEPTO_BORRADOR.otroGasto, label: 'Otro gasto' },
]

export const ESTADO_APLICACION_ITEM = {
  pendiente: 0,
  aplicadoAOrden: 1,
  omitido: 2,
} as const

export const ACCION_REVISION_BORRADOR = {
  aprobar: 0,
  observar: 1,
  rechazar: 2,
} as const

export const esCantidadDecimal = (cantidad: number) => Math.abs(cantidad - Math.trunc(cantidad)) > 0.0001

/**
 * Motivo por el cual no se pueden pasar conceptos aprobados a la OS, o null si la orden admite nuevos ítems.
 */
export function motivoBloqueoAplicarBorrador(estadoOrden: number, ordenLiquidada: boolean): string | null {
  if (ordenLiquidada) {
    return 'La orden ya está liquidada: anula su venta para pasar conceptos a limpio.'
  }
  if (esEstadoTerminal(estadoOrden)) {
    return 'No se pueden aplicar conceptos en una orden entregada o cancelada.'
  }
  if (estadoOrden === ESTADO.lista) {
    return 'La orden está «Lista»: reábrela a «En proceso» para pasar conceptos a limpio.'
  }
  return null
}

export type FiltrosBorradoresBandeja = {
  estado?: EstadoBorradorTrabajo
  ordenServicioId?: string
  tecnicoId?: string
  soloConAlertaPrecio?: boolean
  busqueda?: string
}

export const clavesBorradores = {
  todos: ['borradores-trabajo'] as const,
  porOrden: (ordenId: string) => ['borradores-trabajo', 'orden', ordenId] as const,
  bandeja: (filtros: FiltrosBorradoresBandeja) => ['borradores-trabajo', 'bandeja', filtros] as const,
  detalle: (borradorId: string) => ['borradores-trabajo', 'detalle', borradorId] as const,
}

export function rutaBandejaBorradores(filtros: FiltrosBorradoresBandeja): string {
  const params = new URLSearchParams()
  if (filtros.estado != null) params.set('estado', String(filtros.estado))
  if (filtros.ordenServicioId) params.set('ordenServicioId', filtros.ordenServicioId)
  if (filtros.tecnicoId) params.set('tecnicoId', filtros.tecnicoId)
  if (filtros.soloConAlertaPrecio) params.set('soloConAlertaPrecio', 'true')
  if (filtros.busqueda?.trim()) params.set('busqueda', filtros.busqueda.trim())
  const q = params.toString()
  return q ? `/borradores-trabajo?${q}` : '/borradores-trabajo'
}

export function useBorradoresOrden(ordenId: string | undefined, habilitado = true) {
  return useQuery({
    queryKey: clavesBorradores.porOrden(ordenId ?? ''),
    queryFn: () => solicitar<BorradorTrabajoDetalleResponse[]>(`/ordenes-servicio/${ordenId}/borradores`),
    enabled: Boolean(ordenId) && habilitado,
  })
}

export function useBorradoresBandeja(filtros: FiltrosBorradoresBandeja, habilitado = true) {
  return useQuery({
    queryKey: clavesBorradores.bandeja(filtros),
    queryFn: () => solicitar<BorradorTrabajoResumenResponse[]>(rutaBandejaBorradores(filtros)),
    enabled: habilitado,
  })
}

export function useBorradorDetalle(borradorId: string | null) {
  return useQuery({
    queryKey: clavesBorradores.detalle(borradorId ?? ''),
    queryFn: () => solicitar<BorradorTrabajoDetalleResponse>(`/borradores-trabajo/${borradorId}`),
    enabled: Boolean(borradorId),
  })
}

export function useCrearBorrador() {
  const consultas = useQueryClient()
  return useMutation({
    meta: {
      exito: avisoSegun<{ datos: CrearBorradorTrabajoRequest }>(({ datos }) =>
        datos.enviarARevision ? 'Borrador creado y enviado a revisión' : 'Borrador guardado',
      ),
    },
    mutationFn: ({ ordenId, datos }: { ordenId: string; datos: CrearBorradorTrabajoRequest }) =>
      solicitar<BorradorTrabajoDetalleResponse>(`/ordenes-servicio/${ordenId}/borradores`, {
        metodo: 'POST',
        cuerpo: datos,
      }),
    onSuccess: () => consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
  })
}

export function useActualizarBorrador() {
  const consultas = useQueryClient()
  return useMutation({
    meta: {
      exito: avisoSegun<{ datos: ActualizarBorradorTrabajoRequest }>(({ datos }) =>
        datos.enviarARevision ? 'Borrador actualizado y enviado a revisión' : 'Borrador actualizado',
      ),
    },
    mutationFn: ({
      ordenId,
      borradorId,
      datos,
    }: {
      ordenId: string
      borradorId: string
      datos: ActualizarBorradorTrabajoRequest
    }) =>
      solicitar<BorradorTrabajoDetalleResponse>(`/ordenes-servicio/${ordenId}/borradores/${borradorId}`, {
        metodo: 'PUT',
        cuerpo: datos,
      }),
    onSuccess: () => consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
  })
}

export function useEliminarBorrador() {
  const consultas = useQueryClient()
  return useMutation({
    meta: { exito: 'Borrador eliminado' },
    mutationFn: ({ ordenId, borradorId }: { ordenId: string; borradorId: string }) =>
      solicitar<void>(`/ordenes-servicio/${ordenId}/borradores/${borradorId}`, { metodo: 'DELETE' }),
    onSuccess: () => consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
  })
}

export function useEnviarBorrador() {
  const consultas = useQueryClient()
  return useMutation({
    meta: { exito: 'Borrador enviado a revisión de Gerencia/Admin' },
    mutationFn: ({ ordenId, borradorId }: { ordenId: string; borradorId: string }) =>
      solicitar<BorradorTrabajoDetalleResponse>(`/ordenes-servicio/${ordenId}/borradores/${borradorId}/enviar`, {
        metodo: 'POST',
      }),
    onSuccess: () => consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
  })
}

export function useRevisarBorrador() {
  const consultas = useQueryClient()
  return useMutation({
    meta: {
      exito: avisoSegun<{ datos: RevisarBorradorTrabajoRequest }>(({ datos }) => {
        const accion: AccionRevisionBorrador = datos.accion
        if (accion === ACCION_REVISION_BORRADOR.aprobar) return 'Borrador aprobado (sin cambios automáticos en la OS)'
        if (accion === ACCION_REVISION_BORRADOR.observar) return 'Borrador devuelto con observaciones al técnico'
        return 'Borrador rechazado'
      }),
    },
    mutationFn: ({ borradorId, datos }: { borradorId: string; datos: RevisarBorradorTrabajoRequest }) =>
      solicitar<BorradorTrabajoDetalleResponse>(`/borradores-trabajo/${borradorId}/revisar`, {
        metodo: 'POST',
        cuerpo: datos,
      }),
    onSuccess: () => consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
  })
}

export function useAplicarBorradorAOrden() {
  const consultas = useQueryClient()
  return useMutation({
    meta: { exito: 'Conceptos pasados a limpio en la orden de servicio' },
    mutationFn: ({ borradorId, datos }: { borradorId: string; datos: AplicarBorradorAOrdenRequest }) =>
      solicitar<ResultadoAplicarBorradorResponse>(`/borradores-trabajo/${borradorId}/aplicar-a-orden`, {
        metodo: 'POST',
        cuerpo: datos,
      }),
    onSuccess: async () => {
      await Promise.all([
        consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
        consultas.invalidateQueries({ queryKey: clavesOrdenes.todas }),
        consultas.invalidateQueries({ queryKey: clavesInventario.productos }),
        consultas.invalidateQueries({ queryKey: clavesInventario.movimientos }),
      ])
    },
  })
}

export function useMarcarPrecioRevisado() {
  const consultas = useQueryClient()
  return useMutation({
    meta: { exito: 'Alerta de precio marcada como revisada' },
    mutationFn: ({
      borradorId,
      itemId,
      datos,
    }: {
      borradorId: string
      itemId: string
      datos: MarcarPrecioRevisadoItemRequest
    }) =>
      solicitar<BorradorTrabajoDetalleResponse>(
        `/borradores-trabajo/${borradorId}/items/${itemId}/marcar-precio-revisado`,
        {
          metodo: 'POST',
          cuerpo: datos,
        },
      ),
    onSuccess: () => consultas.invalidateQueries({ queryKey: clavesBorradores.todos }),
  })
}

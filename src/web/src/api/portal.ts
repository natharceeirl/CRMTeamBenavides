import { useQuery } from '@tanstack/react-query'
import { solicitar } from './http'
import type { PortalComprobanteResponse, RepresentacionFiscalResponse } from './tipos'

export type PortalResumen = {
  clienteId: string
  clienteNombre: string
  cantidadUnidades: number
  cantidadOrdenesActivas: number
  cantidadPresupuestosPendientes: number
  saldoPendienteTotal: number
}

export type PortalComprobante = PortalComprobanteResponse

export type HistorialServicioItem = {
  id: string
  descripcion: string
  servicioNombre: string | null
  productoCodigo: string | null
  tipoItem: number
  tipoItemNombre: string
  cantidad: number
  precioUnitario: number
  total: number
  /** Se cobró S/ 0.00. */
  esGratuita: boolean
}

export type AtencionServicioUnidad = {
  ordenServicioId: string
  numeroOrden: string | null
  fechaIngreso: string
  fechaSalida: string | null
  estado: string
  estadoId: number
  kilometrajeIngreso: number | null
  horasUsoIngreso: number | null
  lecturaMedidorIngreso: number | null
  tipoMedidor: string | null
  motivoFalla: string | null
  solucion: string | null
  observacionesCliente: string | null
  total: number
  items: HistorialServicioItem[]
}

export const clavesPortal = {
  todas: ['portal'] as const,
  resumen: () => [...clavesPortal.todas, 'resumen'] as const,
  comprobantes: () => [...clavesPortal.todas, 'comprobantes'] as const,
  historialUnidad: (vehiculoId: string) => [...clavesPortal.todas, 'unidades', vehiculoId, 'historial'] as const,
}

export function usePortalResumen() {
  return useQuery({
    queryKey: clavesPortal.resumen(),
    queryFn: () => solicitar<PortalResumen>('/portal/resumen'),
  })
}

export function usePortalComprobantes() {
  return useQuery({
    queryKey: clavesPortal.comprobantes(),
    queryFn: () => solicitar<PortalComprobante[]>('/portal/comprobantes'),
  })
}

export const rutaComprobantePortal = (id: string, formato: 'xml' | 'cdr' | 'representacion') =>
  `/portal/comprobantes/${id}/${formato}`

export const obtenerRepresentacionPortal = (id: string) =>
  solicitar<RepresentacionFiscalResponse>(rutaComprobantePortal(id, 'representacion'))

export function useHistorialServicioUnidad(vehiculoId: string | null) {
  return useQuery({
    queryKey: vehiculoId ? clavesPortal.historialUnidad(vehiculoId) : ['historial-nulo'],
    queryFn: () => (vehiculoId ? solicitar<AtencionServicioUnidad[]>(`/vehiculos/${vehiculoId}/historial-servicio`) : Promise.resolve([])),
    enabled: Boolean(vehiculoId),
  })
}

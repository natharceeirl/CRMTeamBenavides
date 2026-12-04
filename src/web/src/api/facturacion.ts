import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { solicitar } from './http'
import type { ComunicacionBajaRequest, DetraccionConfigResponse, DistribucionComprobanteResponse, EnvioComprobanteCorreoResponse, RepresentacionFiscalResponse } from './tipos'

// Contratos de Services/Facturacion que no genera el cliente de la API.
export type ComprobantePendienteSunat = {
  id: string
  ventaId: string | null
  tipo: string
  serie: string | null
  numero: string | null
  fechaCreacion: string
  total: number
  estadoSunat: string
  codigoRespuesta: string | null
  descripcionRespuesta: string | null
  resumen: string | null
  estadoCola: string | null
  intentos: number | null
  proximoIntentoUtc: string | null
  ultimoError: string | null
}

export type ResumenPendienteSunat = {
  id: string
  identificador: string
  fechaReferencia: string
  lineas: number
  estado: string
  ticket: string | null
  codigoRespuesta: string | null
  descripcionRespuesta: string | null
  estadoCola: string | null
  ultimoError: string | null
}

export type PendientesSunatResponse = {
  comprobantes: ComprobantePendienteSunat[]
  resumenes: ResumenPendienteSunat[]
}

export type ItemNotaCredito = {
  detalleVentaId: string
  cantidad: number
}

export type EmitirNotaRequest = {
  tipoNota: string
  codigoMotivo: string
  descripcion?: string | null
  serie?: string | null
  items?: ItemNotaCredito[] | null
  montoDebito?: number | null
  debitoGravado?: boolean
}

export type ResultadoEmision = {
  comprobanteId: string
  nombreArchivo: string
  estadoSunat: string
  hashFirma: string | null
  codigoRespuesta: string | null
  descripcionRespuesta: string | null
  observaciones: string[]
}

export type ResultadoNota = {
  notaId: string
  tipo: string
  serie: string
  numero: string
  estadoSunat: string
  total: number
  descripcion: string | null
}

export const clavesFacturacion = {
  pendientes: ['facturacion', 'pendientes'] as const,
  detraccionConfig: ['facturacion', 'detraccion-config'] as const,
}

export function usePendientesSunat(habilitado = true) {
  return useQuery({
    queryKey: clavesFacturacion.pendientes,
    queryFn: () => solicitar<PendientesSunatResponse>('/facturacion/pendientes'),
    refetchInterval: 30_000,
    enabled: habilitado,
  })
}

export function useDetraccionConfig(habilitado = true) {
  return useQuery({
    queryKey: clavesFacturacion.detraccionConfig,
    queryFn: () => solicitar<DetraccionConfigResponse>('/facturacion/detraccion-config'),
    enabled: habilitado,
  })
}

export function useEmitirComprobante() {
  const consultas = useQueryClient()

  return useMutation({
    meta: { exito: 'Comprobante enviado a SUNAT' },
    mutationFn: (id: string) =>
      solicitar<ResultadoEmision>(`/comprobantes/${id}/emitir`, { metodo: 'POST' }),
    onSuccess: async () => {
      await Promise.all([
        consultas.invalidateQueries({ queryKey: clavesFacturacion.pendientes }),
        consultas.invalidateQueries({ queryKey: ['ventas'] }),
      ])
    },
  })
}

export function useEmitirNota() {
  const consultas = useQueryClient()

  return useMutation({
    meta: { exito: 'Nota emitida' },
    mutationFn: ({ id, datos }: { id: string; datos: EmitirNotaRequest }) =>
      solicitar<ResultadoNota>(`/comprobantes/${id}/notas`, { metodo: 'POST', cuerpo: datos }),
    onSuccess: async () => {
      await Promise.all([
        consultas.invalidateQueries({ queryKey: ['ventas'] }),
        consultas.invalidateQueries({ queryKey: clavesFacturacion.pendientes }),
      ])
    },
  })
}

export function useComunicarBaja() {
  const consultas = useQueryClient()

  return useMutation({
    meta: { exito: 'Comunicación de baja enviada' },
    mutationFn: ({ id, motivo }: { id: string } & ComunicacionBajaRequest) =>
      solicitar<void>(`/comprobantes/${id}/baja`, { metodo: 'POST', cuerpo: { motivo } }),
    onSuccess: async () => {
      await Promise.all([
        consultas.invalidateQueries({ queryKey: ['ventas'] }),
        consultas.invalidateQueries({ queryKey: clavesFacturacion.pendientes }),
      ])
    },
  })
}

export function useDescartarComprobante() {
  const consultas = useQueryClient()
  return useMutation({
    meta: { exito: 'Comprobante descartado' },
    mutationFn: (id: string) => solicitar<void>(`/comprobantes/${id}/descartar`, { metodo: 'POST' }),
    onSuccess: async () => {
      await Promise.all([
        consultas.invalidateQueries({ queryKey: ['ventas'] }),
        consultas.invalidateQueries({ queryKey: clavesFacturacion.pendientes }),
      ])
    },
  })
}

export const rutaDescargaXml = (id: string) => `/comprobantes/${id}/xml`
export const rutaDescargaCdr = (id: string) => `/comprobantes/${id}/cdr`

export const obtenerRepresentacionFiscal = (ventaId: string) =>
  solicitar<RepresentacionFiscalResponse | undefined>(`/ventas/${ventaId}/comprobante/representacion`)

export function useDistribucionComprobante(ventaId?: string) {
  return useQuery({
    queryKey: ['ventas', 'distribucion-comprobante', ventaId],
    queryFn: () => solicitar<DistribucionComprobanteResponse>(`/ventas/${ventaId}/comprobante/distribucion`),
    enabled: Boolean(ventaId),
  })
}

export function useEnviarComprobantePorCorreo(ventaId: string) {
  return useMutation({
    mutationFn: (correoDestino: string) => solicitar<EnvioComprobanteCorreoResponse>(
      `/ventas/${ventaId}/comprobante/enviar-correo`, { metodo: 'POST', cuerpo: { correoDestino } },
    ),
  })
}

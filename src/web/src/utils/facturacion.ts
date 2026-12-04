import dayjs, { type Dayjs } from 'dayjs'
import type { DetalleVentaResponse, RegistrarComprobanteRequest } from '../api/tipos'
import type { EmitirNotaRequest } from '../api/facturacion'

export const estadosConEmision = ['NoEnviado', 'Firmado', 'EnColaEnvio', 'Rechazado']
export const estadosConCdr = ['Aceptado', 'AceptadoConObservaciones', 'Rechazado']
export const estadosAceptados = ['Aceptado', 'AceptadoConObservaciones']

export function dentroPlazoBaja(fechaCreacion: string, hoy = dayjs()): boolean {
  const fecha = dayjs(fechaCreacion)
  const dias = hoy.startOf('day').diff(fecha.startOf('day'), 'day')
  return fecha.isValid() && dias >= 0 && dias <= 7
}

export const montoDetraccion = (total: number, porcentaje: number) =>
  Math.round((total * porcentaje / 100 + Number.EPSILON) * 100) / 100

export const sugiereDetraccion = (detalles: DetalleVentaResponse[]) =>
  detalles.filter((detalle) => detalle.tipoItem !== 0)
    .reduce((suma, detalle) => suma + (detalle.total ?? detalle.subtotal), 0) > 700

export type CamposComprobante = {
  tipo: 'Boleta' | 'Factura'
  serie: string
  numero: string
  metodoPagoPrincipal: string | null
  observaciones: string
  tieneDetraccion?: boolean
  detraccionCodigoBienServicio?: string
  condicionPago: 0 | 1
  cuotas?: { monto: number | null; fechaVencimiento: Dayjs | null }[]
}

export function errorCuotas(cuotas: CamposComprobante['cuotas'], neto: number): string | undefined {
  if (!cuotas?.length) return 'Agrega al menos una cuota.'
  const suma = cuotas.reduce((acumulado, cuota) => acumulado + (cuota?.monto ?? 0), 0)
  if (Math.abs(suma - neto) > 0.01 + 1e-8) {
    return 'La suma de las cuotas debe coincidir con el monto neto pendiente (tolerancia S/ 0.01).'
  }
}

/** Una serie de 4 caracteres que empieza con F o B es "electrónica" y debe coincidir con el tipo;
 *  las demás (papel u otro talonario) no se restringen. Devuelve el mensaje de error o undefined. */
export function errorSerieTipo(tipo: 'Boleta' | 'Factura', serie: string | null | undefined): string | undefined {
  const s = (serie ?? '').trim().toUpperCase()
  if (s.length !== 4 || (s[0] !== 'F' && s[0] !== 'B')) return undefined
  const inicial = tipo === 'Factura' ? 'F' : 'B'
  if (s[0] === inicial) return undefined
  return s[0] === 'F'
    ? `La serie ${s} es de factura electrónica (empieza con F); una Boleta debe usar una serie que empiece con B (p. ej. B001).`
    : `La serie ${s} es de boleta electrónica (empieza con B); una Factura debe usar una serie que empiece con F (p. ej. F001).`
}

export function solicitudComprobante(campos: CamposComprobante): RegistrarComprobanteRequest {
  return {
    tipo: campos.tipo,
    serie: campos.serie.trim() || null,
    numero: campos.numero.trim() || null,
    metodoPagoPrincipal: campos.metodoPagoPrincipal || null,
    observaciones: campos.observaciones.trim() || null,
    tieneDetraccion: campos.tipo === 'Factura' && Boolean(campos.tieneDetraccion),
    detraccionCodigoBienServicio: campos.tipo === 'Factura' && campos.tieneDetraccion ? (campos.detraccionCodigoBienServicio?.trim() || null) : null,
    condicionPago: campos.condicionPago,
    ...(campos.condicionPago === 1 ? {
      cuotas: (campos.cuotas ?? []).map((cuota, indice) => ({
        numero: indice + 1,
        monto: cuota.monto ?? 0,
        fechaVencimiento: cuota.fechaVencimiento?.format('YYYY-MM-DD') ?? '',
      })),
    } : {}),
  }
}

export const motivosCredito = [
  { value: '01', label: 'Anulación de la operación' },
  { value: '02', label: 'Anulación por error en el RUC' },
  { value: '06', label: 'Devolución total' },
  { value: '07', label: 'Devolución por ítem' },
]
export const motivosDebito = [
  { value: '01', label: 'Intereses por mora' },
  { value: '02', label: 'Aumento en el valor' },
  { value: '03', label: 'Penalidades' },
]

export type CamposNota = {
  tipoNota: 'NotaCredito' | 'NotaDebito'
  serie: string
  codigoMotivo: string
  descripcion?: string
  items?: { detalleVentaId: string; cantidad: number }[]
  montoDebito?: number | null
  debitoGravado?: boolean
}

export function solicitudNota(campos: CamposNota): EmitirNotaRequest {
  const datos = { tipoNota: campos.tipoNota, serie: campos.serie.trim().toUpperCase(), codigoMotivo: campos.codigoMotivo }
  if (campos.tipoNota === 'NotaDebito') {
    return { ...datos, montoDebito: campos.montoDebito, debitoGravado: campos.debitoGravado }
  }
  return {
    ...datos,
    descripcion: campos.descripcion?.trim() || null,
    ...(campos.codigoMotivo === '07' ? { items: (campos.items ?? []).filter((item) => item.cantidad > 0) } : {}),
  }
}

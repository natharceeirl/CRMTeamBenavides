import type { TipoDescuento, VentaDetalleResponse } from '../api/tipos'
import { TIPO_DESCUENTO } from '../api/ventas'

export type BrutosOperacion = {
  baseGravadaBruta: number
  igvBruto: number
  subtotalExonerado: number
  subtotalInafecto: number
  subtotalGratuito: number
  porcentajeIgv: number
}

export type EntradaVistaPreviaDescuento = BrutosOperacion & {
  tipo: TipoDescuento
  valor?: number | null
}

export type VistaPreviaDescuento = {
  baseGravadaBruta: number
  igvBruto: number
  totalGravadoBruto: number
  subtotalExonerado: number
  subtotalInafecto: number
  subtotalGratuito: number
  subtotalBruto: number
  esMixta: boolean
  tieneDescuento: boolean
  montoDescuento: number
  montoDescuentoBase: number
  montoDescuentoIgv: number
  baseNeta: number
  igvNeto: number
  totalNeto: number
  error: string | null
}

export function redondear2(valor: number): number {
  if (!Number.isFinite(valor)) return 0
  return Math.round((valor + Math.sign(valor) * 1e-12) * 100) / 100
}

function quitarIgv(totalConIgv: number, tasaIgv: number): number {
  if (tasaIgv <= 0) return redondear2(totalConIgv)
  return redondear2(totalConIgv / (1 + tasaIgv / 100))
}

/**
 * Descompone una línea gravada en base e IGV con la misma regla de redondeo del backend.
 * Solo informativo para vista previa; el backend calcula y congela los importes definitivos.
 */
export function descomponerLineaGravada(
  precio: number,
  cantidad: number,
  incluyeIgv: boolean,
  porcentajeIgv = 18,
): { base: number; igv: number } {
  if (precio <= 0 || cantidad <= 0) return { base: 0, igv: 0 }
  if (incluyeIgv) {
    const total = redondear2(precio * cantidad)
    const base = quitarIgv(total, porcentajeIgv)
    return { base, igv: redondear2(total - base) }
  }
  const base = redondear2(precio * cantidad)
  const igv = redondear2(base * (porcentajeIgv / 100))
  return { base, igv }
}

/** Reconstruye los totales brutos (antes de descuento) de una venta para evitar doble descuento. */
export function brutosDesdeVenta(
  venta: Pick<
    VentaDetalleResponse,
    | 'subtotalGravado'
    | 'subtotalGravadoBruto'
    | 'subtotalExonerado'
    | 'subtotalInafecto'
    | 'subtotalGratuito'
    | 'montoIgv'
    | 'montoDescuentoBase'
    | 'montoDescuentoIgv'
    | 'porcentajeIgvDescuento'
  >,
  porcentajeIgvDefecto = 18,
): BrutosOperacion {
  const baseGravadaBruta = redondear2(
    venta.subtotalGravadoBruto ?? venta.subtotalGravado + venta.montoDescuentoBase,
  )
  const igvBruto = redondear2(venta.montoIgv + venta.montoDescuentoIgv)
  return {
    baseGravadaBruta,
    igvBruto,
    subtotalExonerado: redondear2(venta.subtotalExonerado),
    subtotalInafecto: redondear2(venta.subtotalInafecto),
    subtotalGratuito: redondear2(venta.subtotalGratuito),
    porcentajeIgv: venta.porcentajeIgvDescuento ?? porcentajeIgvDefecto,
  }
}

/**
 * Vista previa del descuento global (SUNAT Catálogo 53, código 02).
 * Replica las reglas de DescuentoGlobalCalculator.cs sobre importes brutos:
 * - Solo afecta la porción gravada (base e IGV); exonerado, inafecto y gratuito quedan intactos.
 * - Monto fijo se ingresa con IGV incluido; porcentaje se aplica sobre el total gravado con IGV.
 */
export function calcularVistaPreviaDescuento(entrada: EntradaVistaPreviaDescuento): VistaPreviaDescuento {
  const baseGravadaBruta = redondear2(Math.max(0, entrada.baseGravadaBruta))
  const igvBruto = redondear2(Math.max(0, entrada.igvBruto))
  const subtotalExonerado = redondear2(Math.max(0, entrada.subtotalExonerado))
  const subtotalInafecto = redondear2(Math.max(0, entrada.subtotalInafecto))
  const subtotalGratuito = redondear2(Math.max(0, entrada.subtotalGratuito))
  const totalGravadoBruto = redondear2(baseGravadaBruta + igvBruto)
  const subtotalBruto = redondear2(totalGravadoBruto + subtotalExonerado + subtotalInafecto)
  const esMixta = subtotalExonerado > 0 || subtotalInafecto > 0 || subtotalGratuito > 0

  const sinDescuento = (error: string | null = null): VistaPreviaDescuento => ({
    baseGravadaBruta,
    igvBruto,
    totalGravadoBruto,
    subtotalExonerado,
    subtotalInafecto,
    subtotalGratuito,
    subtotalBruto,
    esMixta,
    tieneDescuento: false,
    montoDescuento: 0,
    montoDescuentoBase: 0,
    montoDescuentoIgv: 0,
    baseNeta: baseGravadaBruta,
    igvNeto: igvBruto,
    totalNeto: subtotalBruto,
    error,
  })

  if (entrada.tipo === TIPO_DESCUENTO.ninguno) {
    return sinDescuento()
  }

  if (totalGravadoBruto <= 0 || baseGravadaBruta <= 0) {
    return sinDescuento('El descuento global (SUNAT código 02) solo aplica cuando existen ítems gravados.')
  }

  const valor = entrada.valor
  if (valor == null || !Number.isFinite(valor) || valor <= 0) {
    return sinDescuento()
  }

  const valorNormalizado = redondear2(valor)
  let montoDescuento: number
  if (entrada.tipo === TIPO_DESCUENTO.porcentaje) {
    if (valorNormalizado >= 100) {
      return sinDescuento('El porcentaje debe ser menor al 100 %. Para no cobrar un ítem, regístralo como gratuito.')
    }
    montoDescuento = redondear2((totalGravadoBruto * valorNormalizado) / 100)
  } else {
    montoDescuento = valorNormalizado
  }

  if (montoDescuento <= 0) {
    return sinDescuento('El descuento calculado resulta en S/ 0.00; ingresa un valor mayor.')
  }

  if (montoDescuento >= totalGravadoBruto) {
    return sinDescuento(
      `El descuento (S/ ${montoDescuento.toFixed(2)}) debe ser menor al total gravado (S/ ${totalGravadoBruto.toFixed(2)}).`,
    )
  }

  const tasaIgv = entrada.porcentajeIgv < 0 ? 0 : redondear2(entrada.porcentajeIgv)
  const totalGravadoNeto = redondear2(totalGravadoBruto - montoDescuento)
  let baseNeta: number
  let igvNeto: number
  if (igvBruto <= 0 || tasaIgv <= 0) {
    baseNeta = totalGravadoNeto
    igvNeto = 0
  } else {
    baseNeta = quitarIgv(totalGravadoNeto, tasaIgv)
    if (baseNeta > baseGravadaBruta) baseNeta = baseGravadaBruta
    if (baseNeta < 0.01) baseNeta = Math.min(0.01, totalGravadoNeto)
    igvNeto = redondear2(totalGravadoNeto - baseNeta)
    if (igvNeto > igvBruto) {
      igvNeto = igvBruto
      baseNeta = redondear2(totalGravadoNeto - igvNeto)
    } else if (igvNeto < 0) {
      igvNeto = 0
      baseNeta = totalGravadoNeto
    }
  }

  const montoDescuentoBase = redondear2(baseGravadaBruta - baseNeta)
  const montoDescuentoIgv = redondear2(igvBruto - igvNeto)
  const totalNeto = redondear2(totalGravadoNeto + subtotalExonerado + subtotalInafecto)

  return {
    baseGravadaBruta,
    igvBruto,
    totalGravadoBruto,
    subtotalExonerado,
    subtotalInafecto,
    subtotalGratuito,
    subtotalBruto,
    esMixta,
    tieneDescuento: true,
    montoDescuento,
    montoDescuentoBase,
    montoDescuentoIgv,
    baseNeta,
    igvNeto,
    totalNeto,
    error: null,
  }
}

export function etiquetaTipoDescuento(tipoDescuentoId: number, valorDescuento: number | null | undefined): string {
  if (tipoDescuentoId === TIPO_DESCUENTO.porcentaje && valorDescuento != null) {
    return `${valorDescuento} %`
  }
  if (tipoDescuentoId === TIPO_DESCUENTO.montoFijo) {
    return 'Monto fijo'
  }
  return ''
}

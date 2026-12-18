import { describe, expect, it } from 'vitest'
import { TIPO_DESCUENTO } from '../api/ventas'
import {
  brutosDesdeVenta,
  calcularVistaPreviaDescuento,
  descomponerLineaGravada,
} from './descuentos'

describe('vista previa de descuentos globales (SUNAT código 02)', () => {
  it('calcula descuento fijo con IGV incluido en venta totalmente gravada', () => {
    const linea = descomponerLineaGravada(100, 1, true, 18)
    expect(linea).toEqual({ base: 84.75, igv: 15.25 })

    const res = calcularVistaPreviaDescuento({
      baseGravadaBruta: linea.base,
      igvBruto: linea.igv,
      subtotalExonerado: 0,
      subtotalInafecto: 0,
      subtotalGratuito: 0,
      porcentajeIgv: 18,
      tipo: TIPO_DESCUENTO.montoFijo,
      valor: 25,
    })

    expect(res.error).toBeNull()
    expect(res.tieneDescuento).toBe(true)
    expect(res.esMixta).toBe(false)
    expect(res.subtotalBruto).toBe(100)
    expect(res.montoDescuento).toBe(25)
    expect(res.montoDescuentoBase).toBe(21.19)
    expect(res.montoDescuentoIgv).toBe(3.81)
    expect(res.baseNeta).toBe(63.56)
    expect(res.igvNeto).toBe(11.44)
    expect(res.totalNeto).toBe(75)
  })

  it('calcula descuento porcentual únicamente sobre la parte gravada en venta mixta', () => {
    const res = calcularVistaPreviaDescuento({
      baseGravadaBruta: 84.75,
      igvBruto: 15.25,
      subtotalExonerado: 30,
      subtotalInafecto: 20,
      subtotalGratuito: 50,
      porcentajeIgv: 18,
      tipo: TIPO_DESCUENTO.porcentaje,
      valor: 10,
    })

    expect(res.error).toBeNull()
    expect(res.esMixta).toBe(true)
    expect(res.totalGravadoBruto).toBe(100)
    expect(res.subtotalBruto).toBe(150)
    expect(res.montoDescuento).toBe(10)
    expect(res.totalNeto).toBe(140)
    expect(res.subtotalExonerado).toBe(30)
    expect(res.subtotalInafecto).toBe(20)
    expect(res.subtotalGratuito).toBe(50)
  })

  it('rechaza 100 %, descuento igual o mayor al total gravado y ventas sin ítems gravados', () => {
    const cien = calcularVistaPreviaDescuento({
      baseGravadaBruta: 84.75, igvBruto: 15.25, subtotalExonerado: 0, subtotalInafecto: 0, subtotalGratuito: 0,
      porcentajeIgv: 18, tipo: TIPO_DESCUENTO.porcentaje, valor: 100,
    })
    expect(cien.error).toMatch(/menor al 100 %/)

    const excesivo = calcularVistaPreviaDescuento({
      baseGravadaBruta: 84.75, igvBruto: 15.25, subtotalExonerado: 200, subtotalInafecto: 0, subtotalGratuito: 0,
      porcentajeIgv: 18, tipo: TIPO_DESCUENTO.montoFijo, valor: 100,
    })
    expect(excesivo.error).toMatch(/menor al total gravado/)

    const sinGravado = calcularVistaPreviaDescuento({
      baseGravadaBruta: 0, igvBruto: 0, subtotalExonerado: 100, subtotalInafecto: 0, subtotalGratuito: 0,
      porcentajeIgv: 18, tipo: TIPO_DESCUENTO.montoFijo, valor: 10,
    })
    expect(sinGravado.error).toMatch(/ítems gravados/)
  })

  it('reconstruye los brutos desde una venta con descuento previo sin aplicar doble descuento', () => {
    const brutos = brutosDesdeVenta({
      subtotalGravado: 63.56,
      subtotalGravadoBruto: 84.75,
      subtotalExonerado: 0,
      subtotalInafecto: 0,
      subtotalGratuito: 0,
      montoIgv: 11.44,
      montoDescuentoBase: 21.19,
      montoDescuentoIgv: 3.81,
      porcentajeIgvDescuento: 18,
    })
    expect(brutos.baseGravadaBruta).toBe(84.75)
    expect(brutos.igvBruto).toBe(15.25)
  })
})

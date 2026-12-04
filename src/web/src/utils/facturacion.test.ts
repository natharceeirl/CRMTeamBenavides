import dayjs from 'dayjs'
import { describe, expect, it } from 'vitest'
import { configDetraccion, detalleFacturacion } from '../test/facturacion'
import { dentroPlazoBaja, errorCuotas, errorSerieTipo, montoDetraccion, solicitudComprobante, solicitudNota, sugiereDetraccion, type CamposComprobante, type CamposNota } from './facturacion'

const manana = () => dayjs().add(1, 'day')
const campos = (): CamposComprobante => ({
  tipo: 'Factura', serie: ' F001 ', numero: ' 123 ', metodoPagoPrincipal: null, observaciones: ' Prueba ',
  tieneDetraccion: true, condicionPago: 1, cuotas: [{ monto: 830.72, fechaVencimiento: manana() }],
})
const nota = (): CamposNota => ({
  tipoNota: 'NotaCredito', serie: 'FC03', codigoMotivo: '07', descripcion: '',
  items: [{ detalleVentaId: 'detalle-1', cantidad: 1 }], montoDebito: null, debitoGravado: true,
})

describe('captura de comprobantes electrónicos', () => {
  it.each([
    ['Boleta', 'F003', 'empieza con F'],
    ['Factura', 'B001', 'empieza con B'],
    ['Boleta', 'f003', 'empieza con F'],
    ['Boleta', ' F003 ', 'empieza con F'],
  ] as const)('rechaza el cruce electrónico de %s con serie %s', (tipo, serie, mensaje) => {
    expect(errorSerieTipo(tipo, serie)).toContain(mensaje)
  })

  it.each([
    ['Factura', 'F001'], ['Boleta', 'B001'], ['Factura', '0001'], ['Boleta', ''],
    ['Boleta', 'F0031'], ['Factura', 'B01'], ['Boleta', null], ['Factura', undefined],
  ] as const)('permite %s con serie %s sin cruce electrónico', (tipo, serie) => {
    expect(errorSerieTipo(tipo, serie)).toBeUndefined()
  })

  it('sugiere detracción solo por servicios mayores a S/ 700 y redondea el importe', () => {
    expect(sugiereDetraccion([detalleFacturacion({ tipoItem: 0, total: 2000 })])).toBe(false)
    expect(sugiereDetraccion([detalleFacturacion({ tipoItem: 1, total: 350 }), detalleFacturacion({ tipoItem: 3, total: 350 })])).toBe(false)
    expect(sugiereDetraccion([detalleFacturacion({ tipoItem: 2, total: 350 }), detalleFacturacion({ tipoItem: 3, total: 350.01 })])).toBe(true)
    expect(montoDetraccion(944, 12)).toBe(113.28)
    expect(montoDetraccion(701.13, 12)).toBe(84.14)
  })

  it('valida las cuotas y el neto, con tolerancia de un céntimo', () => {
    const neto = 944 - montoDetraccion(944, configDetraccion.porcentaje)
    expect(errorCuotas(campos().cuotas, neto)).toBeUndefined()
    expect(errorCuotas([{ monto: 830.73, fechaVencimiento: manana() }], neto)).toBeUndefined()
    for (const monto of [830.74, 944]) {
      expect(errorCuotas([{ monto, fechaVencimiento: manana() }], neto)).toBe('La suma de las cuotas debe coincidir con el monto neto pendiente (tolerancia S/ 0.01).')
    }
    expect(errorCuotas([], neto)).toBe('Agrega al menos una cuota.')
    expect(errorCuotas([{ monto: 944, fechaVencimiento: manana() }], 944)).toBeUndefined()
  })

  it('envía cuotas numeradas, fechas ISO y limpia la detracción y cuotas al cambiar a boleta/contado', () => {
    const solicitud = solicitudComprobante({ ...campos(), cuotas: [{ monto: 400, fechaVencimiento: manana() }, { monto: 430.72, fechaVencimiento: manana() }] })
    expect(solicitud).toMatchObject({ serie: 'F001', numero: '123', observaciones: 'Prueba', tieneDetraccion: true, condicionPago: 1 })
    expect(solicitud.cuotas?.map((cuota) => cuota.numero)).toEqual([1, 2])
    expect(solicitud.cuotas?.[0].fechaVencimiento).toBe(manana().format('YYYY-MM-DD'))
    expect(solicitudComprobante({ ...campos(), tipo: 'Boleta', condicionPago: 0 })).toMatchObject({ tieneDetraccion: false, condicionPago: 0 })
    expect(solicitudComprobante({ ...campos(), condicionPago: 0 })).not.toHaveProperty('cuotas')
  })

  it('limita la baja por días calendario, incluyendo el día siete completo', () => {
    const hoy = dayjs('2026-12-03T23:59:59')
    expect(dentroPlazoBaja('2026-11-26T00:00:00', hoy)).toBe(true)
    expect(dentroPlazoBaja('2026-11-25T23:59:59', hoy)).toBe(false)
    expect(dentroPlazoBaja('2026-12-04T00:00:00', hoy)).toBe(false)
    expect(dentroPlazoBaja('invalida', hoy)).toBe(false)
  })

  it('envía el código elegido solo para facturas con detracción y usa null si está vacío', () => {
    expect(solicitudComprobante({ ...campos(), detraccionCodigoBienServicio: ' 037 ' }).detraccionCodigoBienServicio).toBe('037')
    expect(solicitudComprobante({ ...campos(), detraccionCodigoBienServicio: '039' }).detraccionCodigoBienServicio).toBe('039')
    expect(solicitudComprobante({ ...campos(), tieneDetraccion: false, detraccionCodigoBienServicio: '037' }).detraccionCodigoBienServicio).toBeNull()
    expect(solicitudComprobante({ ...campos(), tipo: 'Boleta', detraccionCodigoBienServicio: '037' }).detraccionCodigoBienServicio).toBeNull()
    expect(solicitudComprobante({ ...campos(), detraccionCodigoBienServicio: '   ' }).detraccionCodigoBienServicio).toBeNull()
    expect(solicitudComprobante(campos()).detraccionCodigoBienServicio).toBeNull()
  })
})

describe('notas electrónicas', () => {
  it('envía solo las cantidades positivas para el motivo 07 y omite ítems en los otros motivos', () => {
    expect(solicitudNota({ ...nota(), items: [...nota().items!, { detalleVentaId: 'detalle-2', cantidad: 0 }] }).items).toEqual(nota().items)
    for (const codigoMotivo of ['01', '02', '06']) {
      expect(solicitudNota({ ...nota(), codigoMotivo })).not.toHaveProperty('items')
    }
  })

  it('envía motivo, importe y afectación del débito sin líneas de crédito', () => {
    const debito = { ...nota(), tipoNota: 'NotaDebito' as const, serie: 'FD03', codigoMotivo: '03', montoDebito: 20, debitoGravado: false }
    expect(solicitudNota(debito)).toEqual({ tipoNota: 'NotaDebito', serie: 'FD03', codigoMotivo: '03', montoDebito: 20, debitoGravado: false })
  })
})

// @vitest-environment jsdom
import dayjs from 'dayjs'
import { fireEvent, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { VentaDetalleResponse } from '../api/tipos'
import { apiFalsa, montar } from '../test/pantalla'
import { configDetraccion, detalleFacturacion, ventaFacturacion } from '../test/facturacion'
import { FormularioComprobante } from './FormularioComprobante'

const preparar = (venta: VentaDetalleResponse = ventaFacturacion()) => {
  const { llamadas } = apiFalsa({ 'GET /metodos-pago': [], 'GET /facturacion/detraccion-config': configDetraccion })
  const registrar = vi.fn().mockResolvedValue(undefined)
  montar(<FormularioComprobante venta={venta} guardando={false} error={null} onRegistrar={registrar} onCancelar={() => undefined} />)
  return { usuario: userEvent.setup(), registrar, llamadas }
}

const elegir = async (usuario: ReturnType<typeof userEvent.setup>, campo: string, opcion: string) => {
  await usuario.click(screen.getByLabelText(campo))
  await usuario.click(await screen.findByTitle(opcion))
}

const fechaCuota = async (usuario: ReturnType<typeof userEvent.setup>, numero: number, fecha = dayjs().add(1, 'day').format('DD/MM/YYYY')) => {
  await usuario.type(screen.getByLabelText(`Vencimiento cuota ${numero}`), fecha)
  await usuario.tab()
}

describe('formulario Ant Design de comprobantes', () => {
  it('conserva los campos existentes y registra una boleta al contado sin cuotas ni detracción', async () => {
    const { usuario, registrar, llamadas } = preparar()
    expect(screen.getByText(/Sin comprobante \(Nota interna\).*Boleta \/ Factura electrónica/)).toBeTruthy()
    expect(screen.queryByLabelText('Tipo de operación')).toBeNull()
    await usuario.type(screen.getByLabelText('Serie'), ' B001 ')
    await usuario.type(screen.getByLabelText('Número'), ' 123 ')
    await usuario.type(screen.getByLabelText('Observaciones'), ' Prueba ')
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    await vi.waitFor(() => expect(registrar).toHaveBeenCalledExactlyOnceWith({
      tipo: 'Boleta', serie: 'B001', numero: '123', metodoPagoPrincipal: null, observaciones: 'Prueba',
      tieneDetraccion: false, condicionPago: 0, detraccionCodigoBienServicio: null,
    }))
    expect(llamadas.some((llamada) => llamada.ruta === '/facturacion/detraccion-config')).toBe(false)
  })

  it.each([
    { tipoItem: 0, total: 2000 }, { tipoItem: 1, total: 700 },
  ])('sugiere venta interna para líneas $tipoItem con total $total y permite activar detracción', async (detalle) => {
    const { usuario, registrar, llamadas } = preparar(ventaFacturacion({ detalles: [detalleFacturacion(detalle)] }))
    await elegir(usuario, 'Tipo de comprobante', 'Factura')
    expect(screen.getByTitle('Venta interna')).toBeTruthy()
    expect(llamadas.some((llamada) => llamada.ruta === '/facturacion/detraccion-config')).toBe(false)
    await elegir(usuario, 'Tipo de operación', 'Operación sujeta a detracción')
    expect(await screen.findByText('00123456789')).toBeTruthy()
    expect(screen.getByText('001')).toBeTruthy()
    expect(screen.getByText('12%')).toBeTruthy()
    expect(screen.getByText('020 · Mantenimiento y reparación de bienes muebles')).toBeTruthy()
    expect(screen.getByText('S/ 113.28')).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    await vi.waitFor(() => expect(registrar).toHaveBeenCalledExactlyOnceWith({
      tipo: 'Factura', serie: null, numero: null, metodoPagoPrincipal: null, observaciones: null, tieneDetraccion: true, condicionPago: 0,
      detraccionCodigoBienServicio: '020',
    }))
  })

  it('valida la suma neta, admite un céntimo de diferencia y numera las cuotas tras quitar una fila', async () => {
    const { usuario, registrar } = preparar()
    await elegir(usuario, 'Tipo de comprobante', 'Factura')
    await screen.findByText('00123456789')
    await elegir(usuario, 'Forma de pago', 'Crédito')
    expect(screen.getByText('S/ 830.72')).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    await usuario.type(screen.getByLabelText('Monto cuota 1'), '400')
    await fechaCuota(usuario, 1)
    await usuario.type(screen.getByLabelText('Monto cuota 3'), '430.74')
    await fechaCuota(usuario, 3)
    await usuario.click(screen.getByRole('button', { name: 'Quitar cuota 2' }))
    expect(screen.getByLabelText('Monto cuota 2')).toHaveProperty('value', '430.74')
    expect(screen.queryByLabelText('Monto cuota 3')).toBeNull()
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    expect(await screen.findByText('La suma de las cuotas debe coincidir con el monto neto pendiente (tolerancia S/ 0.01).')).toBeTruthy()
    expect(registrar).not.toHaveBeenCalled()
    await usuario.clear(screen.getByLabelText('Monto cuota 2'))
    await usuario.type(screen.getByLabelText('Monto cuota 2'), '430.73')
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    await vi.waitFor(() => expect(registrar).toHaveBeenCalledExactlyOnceWith({
      tipo: 'Factura', serie: null, numero: null, metodoPagoPrincipal: null, observaciones: null, tieneDetraccion: true, condicionPago: 1,
      detraccionCodigoBienServicio: '020',
      cuotas: [
        { numero: 1, monto: 400, fechaVencimiento: dayjs().add(1, 'day').format('YYYY-MM-DD') },
        { numero: 2, monto: 430.73, fechaVencimiento: dayjs().add(1, 'day').format('YYYY-MM-DD') },
      ],
    }))
  }, 10000)

  it('aplica la tasa de 019 a la detracción y al neto que deben sumar las cuotas', async () => {
    const { usuario, registrar } = preparar()
    await elegir(usuario, 'Tipo de comprobante', 'Factura')
    await screen.findByText('00123456789')
    await elegir(usuario, 'Código de bien/servicio (detracción)', '019 · Arrendamiento de bienes')
    expect(screen.getByText('10%')).toBeTruthy()
    expect(screen.getByText('S/ 94.40')).toBeTruthy()
    await elegir(usuario, 'Forma de pago', 'Crédito')
    expect(screen.getByText('S/ 849.60')).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    const campo = screen.getByLabelText('Monto cuota 1')
    await usuario.type(campo, '830.72')
    await fechaCuota(usuario, 1)
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    expect(await screen.findByText(/La suma de las cuotas debe coincidir/)).toBeTruthy()
    expect(registrar).not.toHaveBeenCalled()
    await usuario.clear(campo)
    await usuario.type(campo, '849.60')
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    await vi.waitFor(() => expect(registrar).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
      detraccionCodigoBienServicio: '019', cuotas: [expect.objectContaining({ monto: 849.60 })],
    })))
  }, 10000)

  it.each(['', '0', '-1'])('exige un monto de cuota positivo: "%s"', async (monto) => {
    const { usuario, registrar } = preparar()
    await elegir(usuario, 'Forma de pago', 'Crédito')
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    const campo = screen.getByLabelText('Monto cuota 1')
    if (monto) await usuario.type(campo, monto)
    fireEvent.submit(campo.closest('form')!)
    expect(await screen.findByText('Ingresa un monto mayor a cero.')).toBeTruthy()
    expect(registrar).not.toHaveBeenCalled()
  })

  it.each(['vacía', 'hoy', 'ayer', 'inválida'])('exige una fecha de cuota válida y posterior a hoy: %s', async (caso) => {
    const { usuario, registrar } = preparar()
    await elegir(usuario, 'Forma de pago', 'Crédito')
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    await usuario.type(screen.getByLabelText('Monto cuota 1'), '944')
    if (caso !== 'vacía') {
      await fechaCuota(usuario, 1, caso === 'inválida' ? '30/02/2027' : dayjs().subtract(caso === 'ayer' ? 1 : 0, 'day').format('DD/MM/YYYY'))
    }
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    expect(await screen.findByText('El vencimiento debe ser posterior a hoy.')).toBeTruthy()
    expect(registrar).not.toHaveBeenCalled()
  })

  it('valida el crédito en boletas y omite cuotas y detracción al volver a contado', async () => {
    const { usuario, registrar } = preparar()
    await elegir(usuario, 'Tipo de comprobante', 'Factura')
    await screen.findByText('00123456789')
    await elegir(usuario, 'Tipo de operación', 'Venta interna')
    expect(screen.queryByText('Cuenta de detracción')).toBeNull()
    await elegir(usuario, 'Tipo de comprobante', 'Boleta')
    await elegir(usuario, 'Forma de pago', 'Crédito')
    expect(screen.getByText('S/ 944.00')).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    expect(await screen.findByText('Agrega al menos una cuota.')).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    await usuario.type(screen.getByLabelText('Monto cuota 1'), '944')
    await fechaCuota(usuario, 1)
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    await vi.waitFor(() => expect(registrar).toHaveBeenCalledExactlyOnceWith({
      tipo: 'Boleta', serie: null, numero: null, metodoPagoPrincipal: null, observaciones: null, tieneDetraccion: false, condicionPago: 1,
      detraccionCodigoBienServicio: null,
      cuotas: [{ numero: 1, monto: 944, fechaVencimiento: dayjs().add(1, 'day').format('YYYY-MM-DD') }],
    }))
    await elegir(usuario, 'Forma de pago', 'Contado')
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    await vi.waitFor(() => expect(registrar).toHaveBeenCalledTimes(2))
    expect(registrar).toHaveBeenLastCalledWith({
      tipo: 'Boleta', serie: null, numero: null, metodoPagoPrincipal: null, observaciones: null, tieneDetraccion: false, condicionPago: 0, detraccionCodigoBienServicio: null,
    })
  })
})

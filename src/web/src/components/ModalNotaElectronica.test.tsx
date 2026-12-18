// @vitest-environment jsdom
import { fireEvent, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar } from '../test/pantalla'
import { comprobanteFacturacion, detalleFacturacion } from '../test/facturacion'
import { ModalNotaElectronica } from './ModalNotaElectronica'

describe('emisión de notas electrónicas', () => {
  it.each([
    ['Factura', 'F003', 'FC03', 'FD03'],
    ['Boleta', 'B003', 'BC03', 'BD03'],
  ])('sugiere las series de crédito y débito para %s %s', async (tipo, serie, serieCredito, serieDebito) => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    const { llamadas } = apiFalsa({ 'POST /comprobantes/comprobante-1/notas': { notaId: 'nota-1' } })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion({ tipo, serie })}
      detalles={[detalleFacturacion()]} abierto onCerrar={cerrar} />)
    const campoSerie = screen.getByRole('textbox', { name: 'Serie' })
    expect(campoSerie).toHaveProperty('value', serieCredito)
    await usuario.click(screen.getByText('Nota de débito'))
    expect(campoSerie).toHaveProperty('value', serieDebito)
    await usuario.type(screen.getByLabelText('Monto de débito'), '20')
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    await vi.waitFor(() => expect(cerrar).toHaveBeenCalledOnce())
    expect(llamadas).toHaveLength(1)
    expect(JSON.parse(llamadas[0].cuerpo as string)).toMatchObject({ tipoNota: 'NotaDebito', serie: serieDebito })
  })

  it('valida la devolución por ítem, conserva el formulario ante error y envía solo las cantidades elegidas', async () => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    let rechazar = true
    const { llamadas } = apiFalsa({
      'POST /comprobantes/comprobante-1/notas': () => rechazar
        ? new Response(JSON.stringify({ error: 'SUNAT rechazó la devolución.' }), { status: 400 })
        : { notaId: 'nota-1' },
    })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion()} abierto onCerrar={cerrar}
      detalles={[detalleFacturacion(), detalleFacturacion({ id: 'detalle-2', productoNombre: 'Repuesto' })]} />)
    await usuario.click(screen.getByLabelText('Motivo'))
    await usuario.click(await screen.findByTitle('Devolución por ítem'))
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    expect(await screen.findByText(/Selecciona al menos un ítem/)).toBeTruthy()
    expect(llamadas.filter((llamada) => llamada.metodo === 'POST')).toHaveLength(0)
    await usuario.clear(screen.getByRole('spinbutton', { name: 'Cantidad a devolver de Mantenimiento' }))
    await usuario.type(screen.getByRole('spinbutton', { name: 'Cantidad a devolver de Mantenimiento' }), '1')
    await usuario.type(screen.getByLabelText('Descripción (opcional)'), ' Devolución parcial ')
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'SUNAT rechazó la devolución.')
    expect(cerrar).not.toHaveBeenCalled()
    expect(screen.getByRole('spinbutton', { name: 'Cantidad a devolver de Mantenimiento' })).toHaveProperty('value', '1')
    expect(screen.getByRole('spinbutton', { name: 'Cantidad a devolver de Repuesto' })).toHaveProperty('value', '0')
    expect(screen.getByLabelText('Descripción (opcional)')).toHaveProperty('value', ' Devolución parcial ')
    rechazar = false
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    await vi.waitFor(() => expect(cerrar).toHaveBeenCalledOnce())
    const pedidos = llamadas.filter((llamada) => llamada.metodo === 'POST')
    expect(pedidos).toHaveLength(2)
    expect(pedidos[0].cuerpo).toBe(pedidos[1].cuerpo)
    expect(JSON.parse(pedidos[1].cuerpo as string)).toEqual({
      tipoNota: 'NotaCredito', serie: 'FC01', codigoMotivo: '07', descripcion: 'Devolución parcial',
      items: [{ detalleVentaId: 'detalle-1', cantidad: 1 }],
    })
  })

  it('mantiene las devoluciones entre cero y la cantidad original', async () => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    const { llamadas } = apiFalsa({ 'POST /comprobantes/comprobante-1/notas': { notaId: 'nota-1' } })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion()} detalles={[detalleFacturacion()]} abierto onCerrar={cerrar} />)
    await usuario.click(screen.getByLabelText('Motivo'))
    await usuario.click(await screen.findByTitle('Devolución por ítem'))
    const campo = screen.getByRole('spinbutton', { name: 'Cantidad a devolver de Mantenimiento' })
    await usuario.clear(campo)
    await usuario.type(campo, '-1')
    await usuario.tab()
    expect(campo).toHaveProperty('value', '0')
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    expect(await screen.findByText(/Selecciona al menos un ítem/)).toBeTruthy()
    expect(llamadas).toHaveLength(0)
    expect(cerrar).not.toHaveBeenCalled()
    await usuario.clear(campo)
    await usuario.type(campo, '3')
    await usuario.tab()
    expect(campo).toHaveProperty('value', '2')
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    await vi.waitFor(() => expect(cerrar).toHaveBeenCalledOnce())
    expect(llamadas).toHaveLength(1)
    expect(JSON.parse(llamadas[0].cuerpo as string)).toEqual({
      tipoNota: 'NotaCredito', serie: 'FC01', codigoMotivo: '07', descripcion: null, items: [{ detalleVentaId: 'detalle-1', cantidad: 2 }],
    })
  })

  it.each([
    ['01', 'Anulación de la operación'], ['02', 'Anulación por error en el RUC'], ['06', 'Devolución total'],
  ])('emite una nota de crédito %s sin requerir ni enviar cantidades', async (codigoMotivo, etiqueta) => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    const { llamadas } = apiFalsa({ 'POST /comprobantes/comprobante-1/notas': { notaId: 'nota-1' } })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion()} detalles={[detalleFacturacion()]} abierto onCerrar={cerrar} />)
    if (codigoMotivo !== '01') {
      await usuario.click(screen.getByLabelText('Motivo'))
      await usuario.click(await screen.findByTitle(etiqueta))
    }
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    await vi.waitFor(() => expect(cerrar).toHaveBeenCalledOnce())
    expect(llamadas).toHaveLength(1)
    expect(JSON.parse(llamadas[0].cuerpo as string)).toEqual({ tipoNota: 'NotaCredito', serie: 'FC01', codigoMotivo, descripcion: null })
  })

  it('requiere un débito positivo y permite editar la serie y su afectación a IGV', async () => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    const { llamadas } = apiFalsa({ 'POST /comprobantes/comprobante-1/notas': { notaId: 'nota-1' } })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion({ serie: 'F003' })}
      detalles={[detalleFacturacion()]} abierto onCerrar={cerrar} />)
    await usuario.click(screen.getByText('Nota de débito'))
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    expect(await screen.findByText('Ingresa un monto mayor a cero.')).toBeTruthy()
    expect(llamadas).toHaveLength(0)
    await usuario.type(screen.getByLabelText('Monto de débito'), '20')
    const campoSerie = screen.getByRole('textbox', { name: 'Serie' })
    await usuario.clear(campoSerie)
    await usuario.type(campoSerie, 'fd09')
    expect(screen.getByRole('switch').getAttribute('aria-checked')).toBe('true')
    await usuario.click(screen.getByRole('switch'))
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    await vi.waitFor(() => expect(cerrar).toHaveBeenCalledOnce())
    expect(JSON.parse(llamadas[0].cuerpo as string)).toEqual({ tipoNota: 'NotaDebito', serie: 'FD09', codigoMotivo: '01', montoDebito: 20, debitoGravado: false })
  })

  it.each([0, -1])('rechaza un débito sin importe positivo: %s', async (monto) => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    const { llamadas } = apiFalsa({ 'POST /comprobantes/comprobante-1/notas': { notaId: 'nota-1' } })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion()} detalles={[detalleFacturacion()]} abierto onCerrar={cerrar} />)
    await usuario.click(screen.getByText('Nota de débito'))
    const campo = screen.getByLabelText('Monto de débito')
    await usuario.type(campo, String(monto))
    fireEvent.submit(campo.closest('form')!)
    expect(await screen.findByText('Ingresa un monto mayor a cero.')).toBeTruthy()
    expect(llamadas).toHaveLength(0)
    expect(cerrar).not.toHaveBeenCalled()
  })

  it.each([['02', 'Aumento en el valor'], ['03', 'Penalidades']])('emite un débito %s gravado por defecto y reinicia el motivo al cambiar de tipo', async (codigoMotivo, etiqueta) => {
    const usuario = userEvent.setup()
    const cerrar = vi.fn()
    const { llamadas } = apiFalsa({ 'POST /comprobantes/comprobante-1/notas': { notaId: 'nota-1' } })
    montar(<ModalNotaElectronica comprobante={comprobanteFacturacion()} detalles={[detalleFacturacion()]} abierto onCerrar={cerrar} />)
    await usuario.click(screen.getByLabelText('Motivo'))
    await usuario.click(await screen.findByTitle('Devolución por ítem'))
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    expect(await screen.findByText(/Selecciona al menos un ítem/)).toBeTruthy()
    await usuario.click(screen.getByText('Nota de débito'))
    expect(screen.getByTitle('Intereses por mora')).toBeTruthy()
    expect(screen.queryByRole('spinbutton', { name: 'Cantidad a devolver de Mantenimiento' })).toBeNull()
    await usuario.click(screen.getByLabelText('Motivo'))
    await usuario.click(await screen.findByTitle(etiqueta))
    await usuario.type(screen.getByLabelText('Monto de débito'), '20')
    await usuario.click(screen.getByRole('button', { name: 'Emitir nota' }))
    await vi.waitFor(() => expect(cerrar).toHaveBeenCalledOnce())
    expect(llamadas).toHaveLength(1)
    expect(JSON.parse(llamadas[0].cuerpo as string)).toEqual({ tipoNota: 'NotaDebito', serie: 'FD01', codigoMotivo, montoDebito: 20, debitoGravado: true })
  })

  it('advierte y deshabilita la devolución parcial (07) si el comprobante tiene descuento global', async () => {
    const usuario = userEvent.setup()
    montar(
      <ModalNotaElectronica
        comprobante={comprobanteFacturacion({ montoDescuentoGlobal: 25, codigoDescuentoSunat: '02' })}
        detalles={[detalleFacturacion()]}
        abierto
        onCerrar={() => undefined}
      />,
    )
    expect(screen.getByText(/descuento global \(SUNAT cód\. 02\)/i)).toBeTruthy()
    await usuario.click(screen.getByLabelText('Motivo'))
    const opcion07 = await screen.findByTitle('Devolución por ítem')
    expect(opcion07.getAttribute('aria-disabled')).toBe('true')
  })
})

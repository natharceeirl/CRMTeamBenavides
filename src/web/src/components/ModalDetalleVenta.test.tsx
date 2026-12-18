// @vitest-environment jsdom
import dayjs from 'dayjs'
import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa as simularApi, montar, usuarioConSesion } from '../test/pantalla'
import { comprobanteFacturacion, configDetraccion, representacionFacturacion, ventaFacturacion } from '../test/facturacion'
import * as descargas from '../utils/descarga'
import * as impresion from '../utils/impresion'
import { ModalDetalleVenta } from './ModalDetalleVenta'

const montarDetalle = () => montar(<ModalDetalleVenta ventaId="venta-1" abierto onCerrar={() => undefined} />)
const rutaDistribucion = 'GET /ventas/venta-1/comprobante/distribucion'
const distribucion = {
  correoCliente: 'cliente@ejemplo.test', tieneXmlFirmado: true,
  tieneCdrIndividual: true, tieneCdrAdministrativo: false,
}
const apiFalsa = (rutas: Parameters<typeof simularApi>[0]) => simularApi({ [rutaDistribucion]: distribucion, ...rutas })

async function abrirDialogoCorreo(usuario: ReturnType<typeof userEvent.setup>) {
  await usuario.click(await screen.findByRole('button', { name: 'Enviar por correo' }))
  const titulo = await screen.findByText('Enviar comprobante por correo')
  const panel = titulo.closest<HTMLElement>('[role="dialog"]')
  expect(panel).not.toBeNull()
  return within(panel!)
}

describe('acciones SUNAT en el detalle de venta', () => {
  it('imprime la representación firmada aunque la venta y la empresa tengan datos editados', async () => {
    const usuario = userEvent.setup()
    const fiscal = representacionFacturacion()
    const datos = ventaFacturacion({
      clienteNombre: 'Cliente editado', numeroOrdenServicio: 'OS-EDITADA', comprobante: comprobanteFacturacion(),
    })
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver'] }),
      'GET /ventas/venta-1': datos, 'GET /configuracion/empresa': { razonSocial: 'Empresa editada' },
      'GET /ventas/venta-1/comprobante/representacion': fiscal,
    })
    const abrir = vi.spyOn(impresion, 'abrirDocumento').mockResolvedValue(undefined)
    montarDetalle()
    await usuario.click(await screen.findByRole('button', { name: 'Ver e imprimir' }))
    const html = await abrir.mock.calls[0][0]()
    expect(llamadas).toContainEqual(expect.objectContaining({ ruta: '/ventas/venta-1/comprobante/representacion' }))
    expect(html).toContain(fiscal.receptor.direccion)
    expect(html).toContain('A1B-234')
    expect(html).toContain('OS-000024')
    expect(html).not.toMatch(/Cliente editado|Empresa editada|OS-EDITADA|Registro interno/)
  })

  it('conserva la vista previa interna mientras el comprobante no tiene XML firmado', async () => {
    const usuario = userEvent.setup()
    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver'] }),
      'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion({ estadoSunat: 'NoEnviado' }) }),
      'GET /configuracion/empresa': {},
      'GET /ventas/venta-1/comprobante/representacion': () => new Response(null, { status: 204 }),
    })
    const abrir = vi.spyOn(impresion, 'abrirDocumento').mockResolvedValue(undefined)
    montarDetalle()
    await usuario.click(await screen.findByRole('button', { name: 'Ver e imprimir' }))
    expect(await abrir.mock.calls[0][0]()).toContain('Registro interno de Team Benavides')
  })

  it('permite a Gerencia descartar un comprobante NoEnviado y volver a registrarlo', async () => {
    const usuario = userEvent.setup()
    const datos = ventaFacturacion({ detalles: [], comprobante: comprobanteFacturacion({ estado: 'Emitido', estadoSunat: 'NoEnviado' }) })
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'ventas.crear', 'ventas.anular'] }),
      'GET /ventas/venta-1': () => datos, 'GET /configuracion/empresa': {},
      'POST /comprobantes/comprobante-1/descartar': () => {
        datos.comprobante = null
        return new Response(null, { status: 204 })
      },
    })
    montarDetalle()
    await usuario.click(await screen.findByRole('button', { name: 'Descartar' }))
    await usuario.click(await screen.findByRole('button', { name: 'Sí, descartar' }))
    expect(await screen.findByRole('button', { name: 'Registrar comprobante' })).toBeTruthy()
    expect(llamadas).toContainEqual(expect.objectContaining({ metodo: 'POST', ruta: '/comprobantes/comprobante-1/descartar' }))
  })

  it('reintenta con permiso de configuración y refresca el estado y las descargas', async () => {
    const usuario = userEvent.setup()
    const datos = ventaFacturacion({ comprobante: comprobanteFacturacion({ estadoSunat: 'NoEnviado' }) })
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'configuracion.editar'] }),
      'GET /ventas/venta-1': () => datos, 'GET /configuracion/empresa': {},
      'POST /comprobantes/comprobante-1/emitir': () => {
        datos.comprobante!.estadoSunat = 'Aceptado'
        return { comprobanteId: 'comprobante-1', estadoSunat: 'Aceptado' }
      },
    })
    montarDetalle()
    const emitir = await screen.findByRole('button', { name: 'Emitir / Reintentar SUNAT' })
    expect(screen.queryByRole('button', { name: 'XML' })).toBeNull()
    await usuario.click(emitir)
    await screen.findByText('Aceptado', { exact: true })
    expect(screen.queryByRole('button', { name: 'Emitir / Reintentar SUNAT' })).toBeNull()
    expect(await screen.findByRole('button', { name: 'CDR' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Emitir nota' })).toBeNull()
    expect(llamadas.filter((llamada) => llamada.ruta === '/ventas/venta-1')).toHaveLength(2)
  })

  it('muestra detracción/cuotas y descarga archivos autenticados, con errores visibles', async () => {
    const usuario = userEvent.setup()
    const descargar = vi.spyOn(descargas, 'descargarArchivo').mockResolvedValue()
    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver'] }),
      'GET /configuracion/empresa': {},
      'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion({
        tieneDetraccion: true, detraccionMonto: 113.28, detraccionPorcentaje: 12, detraccionCuentaBanco: '00123456789',
        condicionPago: 'Credito', cuotas: [{ numero: 1, monto: 830.72, fechaVencimiento: '2027-01-01' }],
      }) }),
    })
    montarDetalle()
    expect(await screen.findByText(/Operación sujeta a detracción · 12% · S\/ 113.28 · cuenta 00123456789/)).toBeTruthy()
    expect(screen.getByText('01/01/2027')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Comunicación de baja' })).toBeNull()
    await usuario.click(await screen.findByRole('button', { name: 'XML' }))
    expect(descargar).toHaveBeenLastCalledWith('/comprobantes/comprobante-1/xml', 'F001-000001.xml')
    descargar.mockRejectedValueOnce(new Error('No hay CDR disponible.'))
    await usuario.click(screen.getByRole('button', { name: 'CDR' }))
    expect(descargar).toHaveBeenLastCalledWith('/comprobantes/comprobante-1/cdr', 'F001-000001.zip')
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'No hay CDR disponible.')
  })

  it('exige motivo de baja, envía el texto y advierte la nota automática al anular', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'ventas.anular'] }),
      'GET /configuracion/empresa': {}, 'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion() }),
      'POST /comprobantes/comprobante-1/baja': () => new Response(null, { status: 204 }),
    })
    montarDetalle()
    await screen.findByRole('button', { name: 'XML' })
    await usuario.click(await screen.findByRole('button', { name: 'Anular comprobante' }))
    expect(await screen.findByText(/Anular emitirá automáticamente una Nota de Crédito \(01\) a SUNAT, repondrá el stock y revertirá los pagos registrados/)).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Cancelar' }))
    await usuario.click(screen.getByRole('button', { name: 'Comunicación de baja' }))
    await usuario.click(screen.getByRole('button', { name: 'Comunicar baja' }))
    expect(await screen.findByText('Ingresa el motivo de la baja.')).toBeTruthy()
    expect(llamadas.filter((llamada) => llamada.metodo === 'POST')).toHaveLength(0)
    await usuario.type(screen.getByLabelText('Motivo'), '   ')
    await usuario.click(screen.getByRole('button', { name: 'Comunicar baja' }))
    expect(await screen.findByText('Ingresa el motivo de la baja.')).toBeTruthy()
    expect(llamadas.filter((llamada) => llamada.metodo === 'POST')).toHaveLength(0)
    await usuario.clear(screen.getByLabelText('Motivo'))
    await usuario.type(screen.getByLabelText('Motivo'), ' Error de emisión ')
    await usuario.click(screen.getByRole('button', { name: 'Comunicar baja' }))
    await vi.waitFor(() => expect(llamadas.filter((llamada) => llamada.metodo === 'POST')).toHaveLength(1))
    await waitFor(() => {
      expect(screen.queryByRole('alert')?.textContent).toBeUndefined()
      expect(screen.queryByRole('button', { name: 'Comunicar baja' })).toBeNull()
    }, { timeout: 3000 })
    expect(JSON.parse(llamadas.find((llamada) => llamada.metodo === 'POST')!.cuerpo as string)).toEqual({ motivo: 'Error de emisión' })
  })

  it.each([
    { tipo: 'Factura', estadoSunat: 'Aceptado', fechaCreacion: dayjs().subtract(8, 'day').toISOString(), nota: true },
    { tipo: 'Boleta', estadoSunat: 'AceptadoConObservaciones', fechaCreacion: dayjs().toISOString(), nota: true },
    { tipo: 'Factura', estadoSunat: null, fechaCreacion: dayjs().toISOString(), nota: false },
  ])('oculta la baja fuera de plazo, en boletas y en comprobantes internos: $tipo / $estadoSunat', async ({ nota, ...comprobante }) => {
    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'ventas.anular', 'configuracion.editar'] }),
      'GET /configuracion/empresa': {},
      'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion(comprobante) }),
    })
    montarDetalle()
    await screen.findByText('Taller Cliente')
    expect(Boolean(screen.queryByRole('button', { name: 'Emitir nota' }))).toBe(nota)
    expect(screen.queryByRole('button', { name: 'Comunicación de baja' })).toBeNull()
    expect(Boolean(screen.queryByText('Estado SUNAT:', { exact: false }))).toBe(Boolean(comprobante.estadoSunat))
    await waitFor(() => expect(Boolean(screen.queryByRole('button', { name: 'XML' }))).toBe(Boolean(comprobante.estadoSunat)))
  })
})

describe('distribución de comprobantes', () => {
  it('muestra el destino editable y los adjuntos antes de enviar con permiso de caja', async () => {
    const usuario = userEvent.setup()
    const rutaEnvio = '/ventas/venta-1/comprobante/enviar-correo'
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['caja.consultar'] }),
      'GET /configuracion/empresa': {},
      'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion() }),
      [`POST ${rutaEnvio}`]: { correoDestino: 'destino@ejemplo.test', adjuntoCdr: true },
    })
    montarDetalle()
    const dialogo = await abrirDialogoCorreo(usuario)
    const correo = dialogo.getByRole('textbox', { name: 'Correo de destino' })
    expect(correo).toHaveProperty('value', distribucion.correoCliente)
    expect(dialogo.getByText(distribucion.correoCliente).parentElement?.textContent).toBe('Se enviará a cliente@ejemplo.test.')
    expect(dialogo.getByText('XML firmado')).toBeTruthy()
    expect(dialogo.getByText(/CDR ZIP individual/)).toBeTruthy()
    await usuario.clear(correo)
    await usuario.type(correo, 'destino@ejemplo.test')
    expect(dialogo.getByText('destino@ejemplo.test').parentElement?.textContent).toBe('Se enviará a destino@ejemplo.test.')
    expect(llamadas.some((llamada) => llamada.ruta === rutaEnvio)).toBe(false)
    await usuario.click(dialogo.getByRole('button', { name: 'Confirmar envío' }))
    expect(await dialogo.findByText('Comprobante enviado a destino@ejemplo.test')).toBeTruthy()
    const solicitud = llamadas.find((llamada) => llamada.ruta === rutaEnvio)
    expect(solicitud?.metodo).toBe('POST')
    expect(JSON.parse(solicitud?.cuerpo as string)).toEqual({ correoDestino: 'destino@ejemplo.test' })
  })

  it.each([false, true])('reserva el CDR de lote para administración (%s) y lo excluye del correo', async (administrador) => {
    const usuario = userEvent.setup()
    apiFalsa({
      ...usuarioConSesion({ permisos: administrador ? ['configuracion.editar'] : ['ventas.ver'] }),
      'GET /configuracion/empresa': {},
      'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion({ tipo: 'Boleta' }) }),
      [rutaDistribucion]: { ...distribucion, tieneCdrIndividual: false, tieneCdrAdministrativo: administrador },
    })
    montarDetalle()
    expect(await screen.findByRole('button', { name: 'XML' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'CDR' })).toBeNull()
    expect(Boolean(screen.queryByRole('button', { name: 'CDR de lote (administración)' }))).toBe(administrador)
    const dialogo = await abrirDialogoCorreo(usuario)
    expect(dialogo.getByText('XML firmado')).toBeTruthy()
    expect(dialogo.queryByText(/CDR/)).toBeNull()
  })
})

describe('registro de comprobante con detracción y crédito', () => {
  it('sugiere detracción para servicios, valida cuotas y conserva errores del backend', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'ventas.crear'] }),
      'GET /configuracion/empresa': {}, 'GET /metodos-pago': [],
      'GET /ventas/venta-1': ventaFacturacion(), 'GET /facturacion/detraccion-config': configDetraccion,
      'POST /ventas/venta-1/comprobante': () => new Response(JSON.stringify({ error: 'El RUC no es válido para SUNAT.' }), { status: 400 }),
    })
    montarDetalle()
    await usuario.click(await screen.findByRole('button', { name: 'Registrar comprobante' }))
    await usuario.click(screen.getByLabelText('Tipo de comprobante'))
    await usuario.click(await screen.findByTitle('Factura'))
    await screen.findByText('00123456789')
    expect(screen.getByTitle('Operación sujeta a detracción')).toBeTruthy()
    expect(screen.getByText('S/ 113.28')).toBeTruthy()
    await usuario.click(screen.getByLabelText('Forma de pago'))
    await usuario.click(await screen.findByTitle('Crédito'))
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    expect(await screen.findByText('Agrega al menos una cuota.')).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Agregar cuota' }))
    await usuario.type(screen.getByLabelText('Monto cuota 1'), '830.72')
    const manana = dayjs().add(1, 'day')
    await usuario.type(screen.getByLabelText('Vencimiento cuota 1'), manana.format('DD/MM/YYYY'))
    await usuario.tab()
    await usuario.click(screen.getByRole('button', { name: 'Guardar comprobante' }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'El RUC no es válido para SUNAT.')
    expect(screen.getByLabelText('Monto cuota 1')).toHaveProperty('value', '830.72')
    expect(screen.getByLabelText('Vencimiento cuota 1')).toHaveProperty('value', manana.format('DD/MM/YYYY'))
    const solicitud = JSON.parse(llamadas.find((llamada) => llamada.metodo === 'POST')!.cuerpo as string)
    expect(solicitud).toMatchObject({ tipo: 'Factura', tieneDetraccion: true, condicionPago: 1, cuotas: [{ numero: 1, monto: 830.72, fechaVencimiento: manana.format('YYYY-MM-DD') }] })
  })

  it('bloquea el registro con detracción si falta la cuenta del emisor', async () => {
    const usuario = userEvent.setup()
    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'ventas.crear'] }),
      'GET /configuracion/empresa': {}, 'GET /metodos-pago': [], 'GET /ventas/venta-1': ventaFacturacion(),
      'GET /facturacion/detraccion-config': { ...configDetraccion, cuentaBanco: null },
    })
    montarDetalle()
    await usuario.click(await screen.findByRole('button', { name: 'Registrar comprobante' }))
    await usuario.click(screen.getByLabelText('Tipo de comprobante'))
    await usuario.click(await screen.findByTitle('Factura'))
    expect(await screen.findByText('Configura la cuenta de detracción del emisor antes de registrar el comprobante.')).toBeTruthy()
    expect((screen.getByRole('button', { name: 'Guardar comprobante' }) as HTMLButtonElement).disabled).toBe(true)
  })
})

describe('descuento global en el detalle de venta', () => {
  it('oculta el botón de descuento a usuarios sin permiso y cuando ya existe comprobante', async () => {
    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'ventas.crear'] }),
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
      'GET /ventas/venta-1': ventaFacturacion(),
    })
    const { unmount } = montarDetalle()
    await screen.findByText('Taller Cliente')
    expect(screen.queryByRole('button', { name: /descuento/i })).toBeNull()
    unmount()

    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'descuentos.aplicar'] }),
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
      'GET /ventas/venta-1': ventaFacturacion({ comprobante: comprobanteFacturacion() }),
    })
    montarDetalle()
    await screen.findByText('Taller Cliente')
    expect(screen.queryByRole('button', { name: /descuento/i })).toBeNull()
  })

  it('permite a Gerencia aplicar descuento mediante PATCH y muestra errores 403 del backend', async () => {
    const usuario = userEvent.setup()
    let rechazar = true
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.ver', 'descuentos.aplicar'] }),
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
      'GET /ventas/venta-1': ventaFacturacion({
        subtotalBruto: 100,
        subtotalGravado: 84.75,
        montoIgv: 15.25,
        total: 100,
        saldo: 100,
      }),
      'PATCH /ventas/venta-1/descuento': () =>
        rechazar
          ? new Response(JSON.stringify({ error: 'No tienes permiso para aplicar descuentos.' }), { status: 403 })
          : ventaFacturacion({
              subtotalBruto: 100,
              subtotalGravadoBruto: 84.75,
              subtotalGravado: 63.56,
              montoIgv: 11.44,
              total: 75,
              saldo: 75,
              tipoDescuento: 'MontoFijo',
              tipoDescuentoId: 1,
              valorDescuento: 25,
              montoDescuento: 25,
              montoDescuentoBase: 21.19,
              montoDescuentoIgv: 3.81,
              codigoDescuentoSunat: '02',
              motivoDescuento: 'Cortesía autorizada',
            }),
    })
    montarDetalle()
    await usuario.click(await screen.findByRole('button', { name: 'Aplicar descuento' }))
    const dialogo = (await screen.findByText('Aplicar descuento global')).closest<HTMLElement>('[role="dialog"]')!
    await usuario.type(within(dialogo).getByLabelText('Monto a descontar (inc. IGV)'), '25')
    await usuario.type(within(dialogo).getByLabelText('Motivo del descuento'), 'Cortesía autorizada')
    await usuario.click(within(dialogo).getByRole('button', { name: 'Guardar descuento' }))
    expect(await within(dialogo).findByRole('alert')).toHaveProperty('textContent', 'No tienes permiso para aplicar descuentos.')
    rechazar = false
    await usuario.click(within(dialogo).getByRole('button', { name: 'Guardar descuento' }))
    await waitFor(() => expect(screen.queryByText('Aplicar descuento global')).toBeNull())
    const patch = llamadas.filter((l) => l.metodo === 'PATCH' && l.ruta === '/ventas/venta-1/descuento')
    expect(patch).toHaveLength(2)
    expect(JSON.parse(patch[1].cuerpo as string)).toEqual({
      tipoDescuento: 1,
      valorDescuento: 25,
      motivoDescuento: 'Cortesía autorizada',
    })
  })
})

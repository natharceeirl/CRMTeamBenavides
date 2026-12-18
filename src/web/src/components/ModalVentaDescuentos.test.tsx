// @vitest-environment jsdom
import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import { ventaFacturacion } from '../test/facturacion'
import { ModalEditarCotizacion } from './ModalEditarCotizacion'
import { ModalVenta } from './ModalVenta'

const productoPrueba = {
  id: 'prod-1',
  codigo: 'YAM-01',
  nombre: 'Aceite Yamalube 1L',
  precioVenta: 100,
  precioListaSoles: 100,
  monedaPrecio: 0,
  precioIncluyeIgv: true,
  stockActual: 10,
  esVehiculo: false,
  activo: true,
}

const clientePrueba = {
  id: 'cli-1',
  nombreCompleto: 'Carlos Mendoza',
  tipoDocumento: 'DNI',
  numeroDocumento: '41234567',
  telefono: '987654321',
  activo: true,
}

describe('descuentos en ModalVenta y ModalEditarCotizacion', () => {
  it('oculta los controles de descuento en ModalVenta cuando el usuario no tiene permiso', async () => {
    apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.crear', 'clientes.ver'] }),
      'GET /productos': [productoPrueba],
      'GET /clientes': [clientePrueba],
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
    })
    montar(<ModalVenta abierto onCerrar={() => undefined} />)
    await screen.findByText('Nueva venta o cotización')
    expect(screen.queryByText('Descuento global')).toBeNull()
  })

  it('envía descuento porcentual con motivo desde ModalVenta cuando el usuario tiene permiso', async () => {
    const usuario = userEvent.setup()
    const onCreada = vi.fn()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.crear', 'clientes.ver', 'descuentos.aplicar'] }),
      'GET /productos': [productoPrueba],
      'GET /clientes': [clientePrueba],
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
      'POST /ventas': ventaFacturacion({ id: 'venta-nueva', total: 90, montoDescuento: 10 }),
    })
    montar(<ModalVenta abierto onCerrar={() => undefined} onCreada={onCreada} />)
    await screen.findByText('Descuento global')

    await usuario.click(screen.getByLabelText('Cliente'))
    await usuario.click(await screen.findByText(/Carlos Mendoza/))

    await usuario.click(screen.getByRole('combobox', { name: '' }))
    await usuario.click(await screen.findByText(/Aceite Yamalube 1L/))

    await usuario.click(screen.getByText('Porcentaje (%)'))
    await usuario.type(screen.getByLabelText('Porcentaje de descuento'), '10')
    await usuario.type(screen.getByLabelText('Motivo del descuento'), 'Promoción taller')
    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))

    await waitFor(() => expect(onCreada).toHaveBeenCalledOnce())
    const post = llamadas.find((l) => l.metodo === 'POST' && l.ruta === '/ventas')
    expect(JSON.parse(post!.cuerpo as string)).toMatchObject({
      esCotizacion: true,
      tipoDescuento: 2,
      valorDescuento: 10,
      motivoDescuento: 'Promoción taller',
    })
  })

  it('en ModalEditarCotizacion omite campos de descuento para usuarios sin permiso y los envía para Gerencia', async () => {
    const usuario = userEvent.setup()
    const cotizacion = ventaFacturacion({
      estadoId: 0,
      estado: 'Cotizacion',
      subtotalBruto: 100,
      subtotalGravadoBruto: 84.75,
      subtotalGravado: 76.27,
      montoIgv: 13.73,
      total: 90,
      tipoDescuentoId: 2,
      tipoDescuento: 'Porcentaje',
      valorDescuento: 10,
      montoDescuento: 10,
      montoDescuentoBase: 8.48,
      montoDescuentoIgv: 1.52,
      motivoDescuento: 'Promo',
      detalles: [
        {
          id: 'd1',
          productoId: 'prod-1',
          productoCodigo: 'YAM-01',
          productoNombre: 'Aceite Yamalube 1L',
          cantidad: 1,
          precioUnitario: 84.75,
          precioUnitarioConIgv: 100,
          subtotal: 84.75,
          tipoItem: 0,
          tipoItemNombre: 'Repuesto',
          servicioId: null,
          costoUnitarioHistorico: 60,
          tipoAfectacionIgv: 0,
          tipoAfectacionIgvNombre: 'Gravado',
          subtotalGravado: 84.75,
          porcentajeIgvAplicado: 18,
          montoIgv: 15.25,
          total: 100,
          unidadesInventarioIds: null,
          series: null,
          valorReferencial: 0,
        },
      ],
    })

    const { llamadas: sinPermiso } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.crear'] }),
      'GET /productos': [productoPrueba],
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
      'PUT /ventas/venta-1': cotizacion,
    })
    const { unmount } = montar(<ModalEditarCotizacion venta={cotizacion} onCerrar={() => undefined} />)
    await screen.findByText(/se conservará y recalculará automáticamente/)
    expect(screen.queryByText('Descuento global')).toBeNull()
    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))
    await waitFor(() => expect(sinPermiso.some((l) => l.metodo === 'PUT')).toBe(true))
    const bodySinPermiso = JSON.parse(sinPermiso.find((l) => l.metodo === 'PUT')!.cuerpo as string)
    expect(bodySinPermiso).not.toHaveProperty('tipoDescuento')
    unmount()

    const { llamadas: conPermiso } = apiFalsa({
      ...usuarioConSesion({ permisos: ['ventas.crear', 'descuentos.aplicar'] }),
      'GET /productos': [productoPrueba],
      'GET /configuracion/empresa': { porcentajeIgv: 18 },
      'PUT /ventas/venta-1': { ...cotizacion, tipoDescuentoId: 0, montoDescuento: 0, total: 100 },
    })
    montar(<ModalEditarCotizacion venta={cotizacion} onCerrar={() => undefined} />)
    await screen.findByText('Descuento global')
    await usuario.click(screen.getByText('Sin descuento'))
    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))
    await waitFor(() => expect(conPermiso.some((l) => l.metodo === 'PUT')).toBe(true))
    const bodyConPermiso = JSON.parse(conPermiso.find((l) => l.metodo === 'PUT')!.cuerpo as string)
    expect(bodyConPermiso).toMatchObject({ tipoDescuento: 0, valorDescuento: null, motivoDescuento: null })
  })
})

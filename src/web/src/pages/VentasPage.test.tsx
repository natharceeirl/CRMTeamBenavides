// @vitest-environment jsdom
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import { rutaVentas } from '../api/ventas'
import { VentasPage } from './VentasPage'

const venta = {
  id: 'a1b2c3d4-0000-0000-0000-000000000000',
  clienteId: 'k1',
  clienteNombre: 'Rosa Mamani',
  ordenServicioId: 'o1',
  numeroOrdenServicio: 'OS-000902',
  estado: 'Confirmada',
  estadoId: 1,
  fecha: '2026-11-04T15:00:00Z',
  total: 35,
  cantidadItems: 1,
  activo: true,
  saldo: 0,
  estadoPago: 'Pagado',
  estadoComprobante: 'Pendiente',
  estadoAprobacionGerenciaId: 0,
}

describe('filtros del registro de ventas', () => {
  it('la ruta lleva cada filtro, con las fechas como días', () => {
    expect(
      rutaVentas({ busqueda: 'OS-000902', comprobante: 'Pendiente', fechaDesde: '2026-11-01', fechaHasta: '2026-11-04' }),
    ).toBe('/ventas?fechaDesde=2026-11-01&fechaHasta=2026-11-04&comprobante=Pendiente&busqueda=OS-000902')
    expect(rutaVentas()).toBe('/ventas')
  })

  it('busca y filtra por comprobante, y el Excel exporta lo mismo', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ roles: ['Vendedor'], permisos: ['ventas.ver', 'clientes.ver'] }),
      'GET /ventas': () => [venta],
      'GET /ventas/pendientes-comprobante': () => [],
      'GET /clientes': () => [{ id: 'k1', nombreCompleto: 'Rosa Mamani' }],
      'GET /ventas/exportar-excel': () => new Response(new Blob(['xlsx']), { status: 200 }),
    })
    URL.createObjectURL ??= () => 'blob:prueba'
    URL.revokeObjectURL ??= () => undefined
    montar(<VentasPage />)

    // La orden que liquidó la venta se ve en la lista: así se encuentra lo que se buscó.
    expect(await screen.findByText('OS-000902')).toBeTruthy()

    await usuario.type(screen.getByRole('searchbox', { name: 'Buscar venta' }), '902{Enter}')
    await usuario.click(screen.getByRole('combobox', { name: 'Filtrar por comprobante' }))
    await usuario.click(await screen.findByTitle('Sin comprobante'))

    const consultas = () =>
      llamadas.filter((llamada) => llamada.ruta === '/ventas').map((llamada) => llamada.url.searchParams)
    await vi.waitFor(() =>
      expect(consultas().some((p) => p.get('busqueda') === '902' && p.get('comprobante') === 'Pendiente')).toBe(true),
    )

    await usuario.click(screen.getByRole('button', { name: 'Exportar a Excel' }))
    await vi.waitFor(() => expect(llamadas.some((llamada) => llamada.ruta === '/ventas/exportar-excel')).toBe(true))
    const excel = llamadas.find((llamada) => llamada.ruta === '/ventas/exportar-excel')!.url.searchParams
    expect(excel.get('busqueda')).toBe('902')
    expect(excel.get('comprobante')).toBe('Pendiente')
  })
})

describe('emisión por lote de ventas sin comprobante', () => {
  it('registra secuencialmente, informa errores y omite precios bloqueados', async () => {
    const usuario = userEvent.setup()
    const filas = [venta, ...[2, 3, 4].map((n) => ({ ...venta, id: `venta-${n}`, clienteNombre: `Cliente ${n}`, estadoAprobacionGerenciaId: n === 3 ? 1 : n === 4 ? 3 : 0 }))]
    let terminarPrimera!: () => void
    const espera = new Promise<void>((listo) => { terminarPrimera = listo })
    const emitidas = new Set<string>()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ roles: ['Vendedor'], permisos: ['ventas.ver', 'ventas.crear'] }),
      'GET /ventas': [],
      'GET /ventas/pendientes-comprobante': () => filas.filter((fila) => !emitidas.has(fila.id)),
      'POST /ventas/:id/comprobante': async ({ ruta }) => {
        if (ruta.includes(venta.id)) {
          await espera
          emitidas.add(venta.id)
          return { id: 'comprobante-1' }
        }
        return new Response(JSON.stringify({ error: 'El cliente requiere RUC.' }), { status: 400 })
      },
    })
    montar(<VentasPage />)
    await usuario.click(await screen.findByRole('tab', { name: 'Sin comprobante (4)' }))
    const emitir = screen.getByRole('button', { name: 'Emitir comprobante' })
    expect((emitir as HTMLButtonElement).disabled).toBe(true)
    const tabla = screen.getByRole('tabpanel', { name: 'Sin comprobante (4)' })
    await usuario.click(within(tabla).getAllByRole('checkbox')[0])
    await usuario.click(emitir)
    expect(screen.getByText(/facturas con detracción o crédito deben emitirse individualmente/)).toBeTruthy()
    await usuario.click(screen.getByLabelText('Tipo de comprobante del lote'))
    await usuario.click(await screen.findByTitle('Factura'))
    await usuario.click(screen.getByRole('button', { name: 'Emitir comprobantes' }))
    const pedidos = () => llamadas.filter((llamada) => llamada.metodo === 'POST')
    await vi.waitFor(() => expect(pedidos()).toHaveLength(1))
    expect(JSON.parse(pedidos()[0].cuerpo as string)).toEqual({ tipo: 'Factura', condicionPago: 0, tieneDetraccion: false })
    terminarPrimera()
    expect(await screen.findByText('1 emitidos · 1 fallidos · 2 omitidos')).toBeTruthy()
    expect(screen.getByText(/Fallida: El cliente requiere RUC/)).toBeTruthy()
    expect(screen.getAllByText(/Omitida: Precio pendiente o rechazado/)).toHaveLength(2)
    expect(pedidos()).toHaveLength(2)
    expect(llamadas.filter((llamada) => llamada.ruta === '/ventas/pendientes-comprobante').length).toBeGreaterThan(1)
  })

  it('no permite seleccionar ni emitir sin ventas.crear', async () => {
    const usuario = userEvent.setup()
    apiFalsa({
      ...usuarioConSesion({ roles: ['Vendedor'], permisos: ['ventas.ver'] }),
      'GET /ventas': [], 'GET /ventas/pendientes-comprobante': [venta],
    })
    montar(<VentasPage />)
    await usuario.click(await screen.findByRole('tab', { name: 'Sin comprobante (1)' }))
    expect(screen.queryByRole('checkbox')).toBeNull()
    expect((screen.getByRole('button', { name: 'Emitir comprobante' }) as HTMLButtonElement).disabled).toBe(true)
  })
})

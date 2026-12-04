// @vitest-environment jsdom
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import { OrdenesPage } from './OrdenesPage'

const crearOrden = (id: string, numeroOrden: string | null, fechaIngreso: string) => ({
  id,
  vehiculoId: `v-${id}`,
  vehiculoPlaca: `PL-${id}`,
  vehiculoMarca: 'Yamaha',
  vehiculoModelo: 'FZ 2.0',
  clienteId: `c-${id}`,
  clienteNombre: `Cliente ${id}`,
  tecnicoAsignadoId: null,
  tecnicoNombre: null,
  estado: 'Abierta',
  estadoId: 0,
  fechaApertura: fechaIngreso,
  fechaCierre: null,
  diagnostico: null,
  observaciones: null,
  activo: true,
  numeroOrden,
  fechaIngreso,
  fechaEstimadaEntrega: null,
  subtotalGravado: 0,
  subtotalExonerado: 0,
  subtotalInafecto: 0,
  montoIgv: 0,
  total: 0,
  estadoPresupuestoClienteId: 0,
  estadoPresupuestoCliente: 'Pendiente',
  estadoAprobacionGerenciaId: 0,
  estadoAprobacionGerencia: 'NoAplica',
  totalPagado: 0,
  saldo: 0,
  estadoPago: 'Pendiente',
  subtotalGratuito: 0,
  reportarAYamaha: false,
})

const ordenesEjemplo = [
  crearOrden('1', '10', '2026-11-10T15:00:00Z'),
  crearOrden('2', '2', '2026-11-11T15:00:00Z'),
  crearOrden('3', '100', '2026-11-09T15:00:00Z'),
  crearOrden('4', 'OS-000002', '2026-11-08T15:00:00Z'),
  crearOrden('5', 'OS-000010', '2026-11-07T15:00:00Z'),
]

const textosPrimeraColumna = () => {
  const filas = screen.getAllByRole('row').slice(1)
  return filas.map((fila) => within(fila).getAllByRole('cell')[0].textContent?.trim())
}

describe('listado y ordenamiento de órdenes de servicio', () => {
  it('organiza las órdenes por número en orden natural y permite alternar ascendente/descendente', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ roles: ['Recepcion'], permisos: ['ordenes.ver_todas', 'ordenes.crear'] }),
      'GET /ordenes-servicio': () => ordenesEjemplo,
    })

    montar(<OrdenesPage />)

    expect(await screen.findByText('OS-000010')).toBeTruthy()
    // Por defecto ordena por número de orden descendente (orden natural)
    expect(textosPrimeraColumna()).toEqual(['OS-000010', 'OS-000002', '100', '10', '2'])

    const primeraLlamada = llamadas.find((l) => l.ruta === '/ordenes-servicio')
    expect(primeraLlamada?.url.searchParams.get('ordenarPor')).toBe('numeroOrden')
    expect(primeraLlamada?.url.searchParams.get('direccion')).toBe('desc')

    // Clic en el encabezado «Orden» cambia a ascendente
    await usuario.click(screen.getByRole('columnheader', { name: /Orden/ }))

    expect(textosPrimeraColumna()).toEqual(['2', '10', '100', 'OS-000002', 'OS-000010'])
    const llamadaAsc = llamadas.filter((l) => l.ruta === '/ordenes-servicio').at(-1)
    expect(llamadaAsc?.url.searchParams.get('ordenarPor')).toBe('numeroOrden')
    expect(llamadaAsc?.url.searchParams.get('direccion')).toBe('asc')

    // Nuevo clic vuelve a descendente
    await usuario.click(screen.getByRole('columnheader', { name: /Orden/ }))
    expect(textosPrimeraColumna()).toEqual(['OS-000010', 'OS-000002', '100', '10', '2'])
  }, 15_000)
})

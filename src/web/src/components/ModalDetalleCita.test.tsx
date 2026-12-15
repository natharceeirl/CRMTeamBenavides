// @vitest-environment jsdom
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import dayjs from 'dayjs'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import { ModalDetalleCita } from './ModalDetalleCita'

const mananaIso = dayjs().add(1, 'day').hour(10).minute(0).second(0).millisecond(0).toISOString()

const citaBase = {
  id: 'cit-1',
  numeroCita: 'CIT-000010',
  clienteId: 'k-jose',
  clienteNombre: 'José Pérez López',
  clienteTelefono: '987654321',
  clienteDocumento: '74829103',
  vehiculoId: null,
  vehiculoPlaca: null,
  vehiculoMarca: null,
  vehiculoModelo: null,
  fechaHoraProgramada: mananaIso,
  duracionMinutos: 60,
  motivo: 'Revisión de frenos',
  observaciones: 'Trae casco',
  estado: 'Pendiente',
  estadoId: 0,
  ordenServicioId: null,
  ordenServicioNumero: null,
  activo: true,
  historial: [],
}

const clientesFixture = [
  {
    id: 'k-jose',
    nombreCompleto: 'José Pérez López',
    tipoDocumento: 'DNI',
    numeroDocumento: '74829103',
    documentoIdentidad: '74829103',
  },
  {
    id: 'k-homonimo',
    nombreCompleto: 'José Pérez Quispe',
    tipoDocumento: 'DNI',
    numeroDocumento: '41205589',
    documentoIdentidad: '41205589',
  },
]

const recepcion = () =>
  usuarioConSesion({
    roles: ['Recepcion'],
    permisos: ['clientes.ver', 'unidades.ver', 'citas.ver', 'citas.editar'],
  })

describe('ModalDetalleCita — edición y búsqueda por DNI', () => {
  it('al editar una cita conserva el cliente original sin duplicar clientes', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...recepcion(),
      'GET /citas/cit-1': () => citaBase,
      'GET /clientes': () => clientesFixture,
      'GET /vehiculos': () => [],
      'PUT /citas/cit-1': () => ({ ...citaBase, motivo: 'Revisión de frenos y luces' }),
    })

    montar(<ModalDetalleCita citaId="cit-1" onCerrar={vi.fn()} />)

    // Muestra el DNI del cliente en el detalle
    expect(await screen.findByText('74829103')).toBeTruthy()

    await usuario.click(screen.getByRole('button', { name: 'Editar' }))
    const dialogoEditar = screen.getAllByRole('dialog').at(-1)!
    const campoMotivo = within(dialogoEditar).getByLabelText('Motivo')
    await usuario.clear(campoMotivo)
    await usuario.type(campoMotivo, 'Revisión de frenos y luces')
    await usuario.click(within(dialogoEditar).getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() => expect(llamadas.some((l) => l.metodo === 'PUT' && l.ruta === '/citas/cit-1')).toBe(true))
    expect(llamadas.some((l) => l.metodo === 'POST' && l.ruta === '/clientes')).toBe(false)

    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PUT' && l.ruta === '/citas/cit-1')?.cuerpo))
    expect(cuerpo).toMatchObject({ clienteId: 'k-jose', motivo: 'Revisión de frenos y luces' })
  }, 15_000)

  it('al editar una cita permite reasignar el cliente buscándolo por DNI', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...recepcion(),
      'GET /citas/cit-1': () => citaBase,
      'GET /clientes': (pedido) => {
        const q = (pedido.url.searchParams.get('busqueda') ?? '').trim().toLowerCase()
        if (!q) return clientesFixture
        return clientesFixture.filter(
          (c) => c.numeroDocumento.includes(q) || c.nombreCompleto.toLowerCase().includes(q),
        )
      },
      'GET /vehiculos': () => [],
      'PUT /citas/cit-1': () => ({ ...citaBase, clienteId: 'k-homonimo', clienteNombre: 'José Pérez Quispe' }),
    })

    montar(<ModalDetalleCita citaId="cit-1" onCerrar={vi.fn()} />)

    await usuario.click(await screen.findByRole('button', { name: 'Editar' }))
    const dialogoEditar = screen.getAllByRole('dialog').at(-1)!
    const selectorCliente = within(dialogoEditar).getByRole('combobox', { name: 'Cliente' })
    await usuario.click(selectorCliente)
    await usuario.type(selectorCliente, '41205589')

    const opcion = await screen.findByTitle('José Pérez Quispe · DNI 41205589')
    await usuario.click(opcion)

    await usuario.click(within(dialogoEditar).getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() => expect(llamadas.some((l) => l.metodo === 'PUT' && l.ruta === '/citas/cit-1')).toBe(true))
    expect(llamadas.some((l) => l.metodo === 'POST' && l.ruta === '/clientes')).toBe(false)

    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PUT' && l.ruta === '/citas/cit-1')?.cuerpo))
    expect(cuerpo).toMatchObject({ clienteId: 'k-homonimo' })
  }, 15_000)
})

// @vitest-environment jsdom
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import dayjs from 'dayjs'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import { NuevaOrdenPage } from './NuevaOrdenPage'

describe('NuevaOrdenPage — número libre y fecha/hora de ingreso', () => {
  it('envía el número manual de OS y la fecha/hora histórica de ingreso al crear la orden', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ roles: ['Recepcion'], permisos: ['ordenes.crear', 'ordenes.ver_todas'] }),
      'GET /vehiculos': () => [
        {
          id: 'v1',
          clienteId: 'c1',
          clienteNombre: 'María López',
          placa: 'ABC-987',
          marca: 'Yamaha',
          modelo: 'MT-03',
          tipoUnidad: 0,
          tipoUnidadNombre: 'Motocicleta',
          tipoMedidor: 0,
          tipoMedidorNombre: 'Kilometraje',
          kilometraje: 1200,
          lecturaMedidorActual: 1200,
          activo: true,
        },
      ],
      'GET /ordenes-servicio': () => [],
      'GET /vehiculos/:id/historial': () => [],
      'POST /ordenes-servicio': () => ({ id: 'o-nueva', numeroOrden: '2026-885' }),
    })

    montar(<NuevaOrdenPage />, { ruta: '/ordenes/nueva', patron: '/ordenes/nueva' })

    // Elegir la unidad registrada (esperar que carguen los vehículos)
    await vi.waitFor(() => expect(llamadas.some((l) => l.ruta === '/vehiculos')).toBe(true))
    const selectorUnidad = screen.getByLabelText('Unidad')
    await usuario.click(selectorUnidad)
    const opciones = await screen.findAllByText(/Yamaha MT-03/)
    await usuario.click(opciones.at(-1)!)

    // Ingresar número de OS manual
    await usuario.type(screen.getByLabelText('Número de orden (OS)'), '2026-885')

    // Ingresar fecha y hora histórica de ingreso
    const campoIngreso = screen.getByLabelText('Fecha y hora de ingreso')
    await usuario.clear(campoIngreso)
    await usuario.type(campoIngreso, '15/10/2025 09:20{Enter}')

    await usuario.click(screen.getByRole('button', { name: 'Abrir orden' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'POST' && l.ruta === '/ordenes-servicio')).toBe(true),
    )

    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'POST' && l.ruta === '/ordenes-servicio')?.cuerpo))
    expect(cuerpo.numeroOrden).toBe('2026-885')
    expect(cuerpo.fechaIngreso).toBe(dayjs('2025-10-15 09:20').toISOString())
    expect(cuerpo.vehiculoId).toBe('v1')
  }, 15_000)
})

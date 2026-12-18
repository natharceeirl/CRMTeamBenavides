// @vitest-environment jsdom
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import dayjs from 'dayjs'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar } from '../test/pantalla'
import type { OrdenServicioDetalleResponse } from '../api/tipos'
import { ModalEditarOrden } from './ModalEditarOrden'

const ordenDetalleBase: OrdenServicioDetalleResponse = {
  id: 'o1',
  vehiculoId: 'v1',
  vehiculoPlaca: 'ABC-123',
  vehiculoMarca: 'Yamaha',
  vehiculoModelo: 'FZ 2.0',
  vehiculoAnio: 2024,
  vehiculoKilometraje: 5000,
  vehiculoColor: 'Azul',
  clienteId: 'c1',
  clienteNombre: 'Juan Pérez',
  clienteTelefono: '999999999',
  clienteDocumentoIdentidad: '12345678',
  tecnicoAsignadoId: null,
  tecnicoNombre: null,
  estado: 'Abierta',
  estadoId: 0,
  fechaCreacion: '2026-11-20T15:00:00Z',
  fechaApertura: '2026-11-20T15:00:00Z',
  fechaCierre: null,
  diagnostico: null,
  observaciones: 'Obs inicial',
  activo: true,
  detalles: [],
  total: 0,
  numeroOrden: '1040',
  fechaIngreso: '2026-11-18T14:30:00Z',
  fechaEstimadaEntrega: null,
  fechaSalida: null,
  motivoFalla: 'Falla de arranque',
  solucion: null,
  tipoAtencion: 'MantenimientoPreventivo',
  tipoAtencionId: 0,
  modalidadAtencion: 'EnTaller',
  modalidadAtencionId: 0,
  tipoFalla: null,
  tipoFallaId: null,
  kilometrajeIngreso: 5000,
  horasUsoIngreso: null,
  lecturaMedidorIngreso: 5000,
  subtotalGravado: 0,
  subtotalExonerado: 0,
  subtotalInafecto: 0,
  montoIgv: 0,
  estadoPresupuestoClienteId: 0,
  estadoPresupuestoCliente: 'Pendiente',
  fechaRespuestaCliente: null,
  observacionesPresupuestoCliente: null,
  estadoAprobacionGerenciaId: 0,
  estadoAprobacionGerencia: 'NoAplica',
  fechaAprobacionGerencia: null,
  usuarioAprobacionGerenciaId: null,
  usuarioAprobacionGerenciaNombre: null,
  observacionesAprobacionGerencia: null,
  tipoUnidad: 'Motocicleta',
  numeroSerieVIN: null,
  numeroMotor: null,
  historial: [],
  ventaId: null,
  comprobanteSerieNumero: null,
  tipoMedidor: 'Km',
  totalPagado: 0,
  saldo: 0,
  estadoPago: 'Pendiente',
  pagos: [],
  fechaEnvioPresupuesto: null,
  tiposAtencionIds: [0],
  subtotalGratuito: 0,
  reportarAYamaha: false,
  montoDescuentoVenta: 0,
  montoDescuentoBaseVenta: 0,
  montoDescuentoIgvVenta: 0,
  montoIgvVenta: null,
  totalVenta: null,
}

describe('ModalEditarOrden', () => {
  it('envía el nuevo número de OS y fecha/hora de ingreso al editarlos', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      'GET /ordenes-servicio': () => [],
      'PUT /ordenes-servicio/o1': () => ({ ...ordenDetalleBase, numeroOrden: '1045-B' }),
    })

    montar(<ModalEditarOrden abierto orden={ordenDetalleBase} onCerrar={vi.fn()} />)

    const campoNumero = screen.getByLabelText('Número de orden (OS)') as HTMLInputElement
    expect(campoNumero.value).toBe('1040')
    await usuario.clear(campoNumero)
    await usuario.type(campoNumero, '1045-B')

    const campoIngreso = screen.getByLabelText('Fecha y hora de ingreso') as HTMLInputElement
    const nuevaFechaTexto = '10/11/2026 08:15'
    await usuario.clear(campoIngreso)
    await usuario.type(campoIngreso, `${nuevaFechaTexto}{Enter}`)

    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() => expect(llamadas.some((l) => l.metodo === 'PUT' && l.ruta === '/ordenes-servicio/o1')).toBe(true))
    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PUT')?.cuerpo))
    expect(cuerpo.numeroOrden).toBe('1045-B')
    const esperadoIso = dayjs('2026-11-10 08:15').toISOString()
    expect(cuerpo.fechaIngreso).toBe(esperadoIso)
  }, 15_000)

  it('al editar solo observaciones no sobrescribe número ni fecha de ingreso', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      'GET /ordenes-servicio': () => [],
      'PUT /ordenes-servicio/o1': () => ordenDetalleBase,
    })

    montar(<ModalEditarOrden abierto orden={ordenDetalleBase} onCerrar={vi.fn()} />)

    const campoObs = screen.getByLabelText('Observaciones de recepción')
    await usuario.clear(campoObs)
    await usuario.type(campoObs, 'Solo cambié observaciones')
    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() => expect(llamadas.some((l) => l.metodo === 'PUT' && l.ruta === '/ordenes-servicio/o1')).toBe(true))
    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PUT')?.cuerpo))
    expect(cuerpo.numeroOrden).toBeNull()
    expect(cuerpo.fechaIngreso).toBeNull()
    expect(cuerpo.observaciones).toBe('Solo cambié observaciones')
  })

  it('en modo soloIdentificacion (orden entregada o cancelada) solo muestra número y fecha y llama a PATCH /identificacion', async () => {
    const usuario = userEvent.setup()
    const ordenEntregada: OrdenServicioDetalleResponse = {
      ...ordenDetalleBase,
      estado: 'Entregada',
      estadoId: 5,
      fechaSalida: '2026-11-22T18:00:00Z',
      fechaCierre: '2026-11-22T18:00:00Z',
    }
    const { llamadas } = apiFalsa({
      'PATCH /ordenes-servicio/o1/identificacion': () => ({ ...ordenEntregada, numeroOrden: '1099-C' }),
    })

    montar(<ModalEditarOrden abierto orden={ordenEntregada} soloIdentificacion onCerrar={vi.fn()} />)

    // Solo permite corregir número y fecha/hora de ingreso; los demás campos NO se muestran
    expect(screen.queryByLabelText('Observaciones de recepción')).toBeNull()
    expect(screen.queryByLabelText('Falla o pedido del cliente')).toBeNull()
    expect(screen.queryByLabelText('Tipo de atención')).toBeNull()

    const campoNumero = screen.getByLabelText('Número de orden (OS)') as HTMLInputElement
    await usuario.clear(campoNumero)
    await usuario.type(campoNumero, '1099-C')

    const campoIngreso = screen.getByLabelText('Fecha y hora de ingreso') as HTMLInputElement
    await usuario.clear(campoIngreso)
    await usuario.type(campoIngreso, '19/11/2026 10:15{Enter}')

    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'PATCH' && l.ruta === '/ordenes-servicio/o1/identificacion')).toBe(true),
    )
    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PATCH')?.cuerpo))
    expect(cuerpo).toEqual({
      numeroOrden: '1099-C',
      fechaIngreso: dayjs('2026-11-19 10:15').toISOString(),
    })
    // Nunca invoca PUT general para órdenes cerradas
    expect(llamadas.some((l) => l.metodo === 'PUT')).toBe(false)
  }, 15_000)

  it('en orden entregada permite corregir fecha real de entrega y fecha de cierre mostrando registro inmutable', async () => {
    const usuario = userEvent.setup()
    const ordenEntregada: OrdenServicioDetalleResponse = {
      ...ordenDetalleBase,
      estado: 'Entregada',
      estadoId: 5,
      fechaCreacion: '2026-11-23T15:00:00Z',
      fechaIngreso: '2026-11-18T14:30:00Z',
      fechaSalida: '2026-11-22T18:00:00Z',
      fechaCierre: '2026-11-23T15:05:00Z',
    }
    const { llamadas } = apiFalsa({
      'PATCH /ordenes-servicio/o1/identificacion': () => ordenEntregada,
    })

    montar(<ModalEditarOrden abierto orden={ordenEntregada} soloIdentificacion onCerrar={vi.fn()} />)

    expect(screen.getByText(/Registro en sistema:/)).toBeTruthy()
    const campoSalida = screen.getByLabelText('Fecha y hora real de entrega') as HTMLInputElement
    await usuario.clear(campoSalida)
    await usuario.type(campoSalida, '21/11/2026 16:30{Enter}')

    const campoCierre = screen.getByLabelText('Fecha y hora de cierre') as HTMLInputElement
    await usuario.clear(campoCierre)
    await usuario.type(campoCierre, '21/11/2026 17:00{Enter}')

    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'PATCH' && l.ruta === '/ordenes-servicio/o1/identificacion')).toBe(true),
    )
    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PATCH')?.cuerpo))
    expect(cuerpo).toEqual({
      numeroOrden: null,
      fechaIngreso: null,
      fechaSalida: dayjs('2026-11-21 16:30').toISOString(),
      fechaCierre: dayjs('2026-11-21 17:00').toISOString(),
    })
    expect(llamadas.some((l) => l.metodo === 'PUT')).toBe(false)
  }, 15_000)

  it('en orden cancelada permite corregir fecha de cancelación/cierre y no muestra fecha real de entrega', async () => {
    const usuario = userEvent.setup()
    const ordenCancelada: OrdenServicioDetalleResponse = {
      ...ordenDetalleBase,
      estado: 'Cancelada',
      estadoId: 6,
      fechaCreacion: '2026-11-23T15:00:00Z',
      fechaIngreso: '2026-11-18T14:30:00Z',
      fechaSalida: null,
      fechaCierre: '2026-11-22T18:00:00Z',
    }
    const { llamadas } = apiFalsa({
      'PATCH /ordenes-servicio/o1/identificacion': () => ordenCancelada,
    })

    montar(<ModalEditarOrden abierto orden={ordenCancelada} soloIdentificacion onCerrar={vi.fn()} />)

    expect(screen.queryByLabelText('Fecha y hora real de entrega')).toBeNull()
    const campoCierre = screen.getByLabelText('Fecha y hora de cancelación / cierre') as HTMLInputElement
    await usuario.clear(campoCierre)
    await usuario.type(campoCierre, '20/11/2026 11:00{Enter}')

    await usuario.click(screen.getByRole('button', { name: 'Guardar' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'PATCH' && l.ruta === '/ordenes-servicio/o1/identificacion')).toBe(true),
    )
    const cuerpo = JSON.parse(String(llamadas.find((l) => l.metodo === 'PATCH')?.cuerpo))
    expect(cuerpo).toEqual({
      numeroOrden: null,
      fechaIngreso: null,
      fechaCierre: dayjs('2026-11-20 11:00').toISOString(),
    })
    expect(llamadas.some((l) => l.metodo === 'PUT')).toBe(false)
  }, 15_000)
})

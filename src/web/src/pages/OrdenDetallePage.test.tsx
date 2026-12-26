// @vitest-environment jsdom
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import dayjs from 'dayjs'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import type { OrdenServicioDetalleResponse } from '../api/tipos'
import { OrdenDetallePage } from './OrdenDetallePage'

const ordenListaBase: OrdenServicioDetalleResponse = {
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
  clienteDocumentoIdentidad: '74829103',
  tecnicoAsignadoId: null,
  tecnicoNombre: null,
  estado: 'Lista',
  estadoId: 4,
  fechaCreacion: '2026-12-15T15:00:00Z',
  fechaApertura: '2026-12-15T15:00:00Z',
  fechaCierre: null,
  diagnostico: 'Servicio realizado',
  observaciones: null,
  activo: true,
  detalles: [],
  total: 120,
  numeroOrden: 'OS-001050',
  fechaIngreso: '2026-12-14T14:00:00Z',
  fechaEstimadaEntrega: null,
  fechaSalida: null,
  motivoFalla: 'Mantenimiento',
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
  subtotalGravado: 101.69,
  subtotalExonerado: 0,
  subtotalInafecto: 0,
  montoIgv: 18.31,
  estadoPresupuestoClienteId: 1,
  estadoPresupuestoCliente: 'Aprobado',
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
  saldo: 120,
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

describe('OrdenDetallePage — fecha real de entrega y cierre', () => {
  it('al pasar a Entregada permite ingresar una fecha real de entrega histórica', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({
        roles: ['Recepcion'],
        permisos: ['ordenes.ver', 'ordenes.cambiar_estado', 'ordenes.editar_identificacion'],
      }),
      'GET /ordenes-servicio/o1': () => ordenListaBase,
      'PUT /ordenes-servicio/o1/estado': () => ({
        ...ordenListaBase,
        estado: 'Entregada',
        estadoId: 5,
        fechaSalida: dayjs('2026-12-14 17:30').toISOString(),
        fechaCierre: '2026-12-15T16:00:00Z',
      }),
    })

    montar(<OrdenDetallePage />, { ruta: '/ordenes/o1', patron: '/ordenes/:id' })

    await usuario.click(await screen.findByRole('button', { name: 'Pasar a Entregada' }))

    const campoEntrega = (await screen.findByLabelText('Fecha y hora real de entrega')) as HTMLInputElement
    await usuario.clear(campoEntrega)
    await usuario.type(campoEntrega, '14/12/2026 17:30{Enter}')

    await usuario.click(screen.getByRole('button', { name: 'Confirmar' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'PUT' && l.ruta === '/ordenes-servicio/o1/estado')).toBe(true),
    )
    const cuerpo = JSON.parse(String(llamadas.find((l) => l.ruta === '/ordenes-servicio/o1/estado')?.cuerpo))
    expect(cuerpo).toEqual({
      nuevoEstado: 5,
      observaciones: null,
      fechaSalida: dayjs('2026-12-14 17:30').toISOString(),
    })
  }, 15_000)

  it('en orden entregada muestra fechas diferenciadas y respeta el permiso de corrección', async () => {
    const entregada: OrdenServicioDetalleResponse = {
      ...ordenListaBase,
      estado: 'Entregada',
      estadoId: 5,
      fechaSalida: '2026-12-14T22:30:00Z',
      fechaCierre: '2026-12-15T16:00:00Z',
    }
    apiFalsa({
      ...usuarioConSesion({
        roles: ['Gerencia'],
        permisos: ['ordenes.ver', 'ordenes.editar_identificacion'],
      }),
      'GET /ordenes-servicio/o1': () => entregada,
    })

    montar(<OrdenDetallePage />, { ruta: '/ordenes/o1', patron: '/ordenes/:id' })

    expect(await screen.findByText('Registro en sistema')).toBeTruthy()
    expect(screen.getByText('Entrega real')).toBeTruthy()
    expect(screen.getByText('Cierre en sistema')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Corregir n.° / fechas' })).toBeTruthy()
  })

  it('oculta el botón de corrección en orden entregada cuando el rol no tiene permiso', async () => {
    const entregada: OrdenServicioDetalleResponse = {
      ...ordenListaBase,
      estado: 'Entregada',
      estadoId: 5,
      fechaSalida: '2026-12-14T22:30:00Z',
      fechaCierre: '2026-12-15T16:00:00Z',
    }
    apiFalsa({
      ...usuarioConSesion({
        roles: ['Tecnico'],
        permisos: ['ordenes.ver'],
      }),
      'GET /ordenes-servicio/o1': () => entregada,
    })

    montar(<OrdenDetallePage />, { ruta: '/ordenes/o1', patron: '/ordenes/:id' })

    expect(await screen.findByText('Entrega real')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Corregir n.° / fechas' })).toBeNull()
  })

  it('muestra el descuento global de la venta liquidada y saldo S/ 0.00 en Cobro', async () => {
    const liquidada: OrdenServicioDetalleResponse = {
      ...ordenListaBase,
      total: 100,
      subtotalGravado: 84.75,
      montoIgv: 15.25,
      ventaId: 'v-100',
      totalPagado: 80,
      saldo: 0,
      estadoPago: 'Pagado',
      montoDescuentoVenta: 20,
      montoDescuentoBaseVenta: 16.95,
      montoDescuentoIgvVenta: 3.05,
      montoIgvVenta: 12.2,
      totalVenta: 80,
    }
    apiFalsa({
      ...usuarioConSesion({
        roles: ['Gerencia/Admin'],
        permisos: ['ordenes.ver', 'ventas.ver'],
      }),
      'GET /ordenes-servicio/o1': () => liquidada,
      'GET /ordenes-servicio/o1/borradores': () => [],
    })

    montar(<OrdenDetallePage />, { ruta: '/ordenes/o1', patron: '/ordenes/:id' })

    expect(await screen.findByText('Subtotal bruto')).toBeTruthy()
    expect(screen.getByText('− S/ 20.00')).toBeTruthy()
    expect(screen.getByText('Base S/ 16.95 · IGV S/ 3.05')).toBeTruthy()
    expect(screen.getByText('S/ 0.00')).toBeTruthy()
    // Aparece tanto la etiqueta «Pagado» como el estado «Pagado» del comprobante de cobro.
    expect(screen.getAllByText('Pagado').length).toBeGreaterThanOrEqual(2)
  })
})

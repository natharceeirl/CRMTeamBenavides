// @vitest-environment jsdom
import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import type {
  DashboardResumenResponse,
  RentabilidadReporteResponse,
  VentaReporteResponse,
} from '../api/tipos'
import { ReportesPage } from './ReportesPage'

const resumenBase: DashboardResumenResponse = {
  fechaDesde: null,
  fechaHasta: null,
  ordenesServicio: {
    abierta: 0,
    diagnostico: 0,
    aprobada: 0,
    enProceso: 0,
    lista: 0,
    entregada: 1,
    cancelada: 0,
    total: 1,
  },
  ventas: {
    confirmadas: 2,
    cotizaciones: 0,
    anuladas: 0,
    montoConfirmadas: 175,
    ticketPromedio: 87.5,
  },
  inventario: {
    productosConStockBajo: 0,
    productosSinStock: 0,
    valorEstimadoInventario: 0,
  },
  crmActivos: {
    clientesActivos: 2,
    vehiculosActivos: 1,
  },
}

const ventasReporte: VentaReporteResponse[] = [
  {
    id: '11111111-1111-1111-1111-111111111111',
    clienteId: 'c1',
    clienteNombre: 'Cliente Con Descuento',
    ordenServicioId: null,
    estado: 'Confirmada',
    estadoId: 1,
    fecha: '2026-12-17T18:00:00Z',
    total: 75,
    subtotalBruto: 100,
    montoDescuento: 25,
    tipoDescuento: 'MontoFijo',
    motivoDescuento: 'Ajuste comercial',
  },
  {
    id: '22222222-2222-2222-2222-222222222222',
    clienteId: 'c2',
    clienteNombre: 'Cliente Sin Descuento',
    ordenServicioId: null,
    estado: 'Confirmada',
    estadoId: 1,
    fecha: '2026-12-17T19:00:00Z',
    total: 100,
    subtotalBruto: 100,
    montoDescuento: 0,
    tipoDescuento: 'Ninguno',
    motivoDescuento: null,
  },
]

const rentabilidad: RentabilidadReporteResponse = {
  fechaDesde: '2026-12-11',
  fechaHasta: '2026-12-17',
  resumen: {
    ingresosTotalesSinIgv: 148.31,
    costoTotalHistorico: 100,
    utilidadBrutaTotal: 48.31,
    margenPorcentualGlobal: 32.57,
    descuentosTotalesSinIgv: 21.19,
  },
  desglosePorTipo: [],
  detalleOperaciones: [],
  rankingRepuestos: [],
}

describe('ReportesPage — descuentos globales', () => {
  it('muestra subtotal, descuento y total en Ventas del periodo y Descuentos sin IGV en Rentabilidad', async () => {
    const usuario = userEvent.setup()
    apiFalsa({
      ...usuarioConSesion({
        roles: ['Gerencia/Admin'],
        permisos: ['reportes.ver_operativos', 'reportes.ver_financieros'],
      }),
      'GET /dashboard/resumen': resumenBase,
      'GET /reportes/ordenes-servicio': [],
      'GET /reportes/ventas': ventasReporte,
      'GET /reportes/stock-bajo': [],
      'GET /reportes/rentabilidad': rentabilidad,
      'GET /productos': [],
    })

    montar(<ReportesPage />, { ruta: '/reportes' })

    expect(await screen.findByText('Cliente Con Descuento')).toBeTruthy()
    expect(screen.getByText('Subtotal')).toBeTruthy()
    expect(screen.getByText('Descuento')).toBeTruthy()
    expect(screen.getByText('− S/ 25.00')).toBeTruthy()
    expect(screen.getByText('S/ 75.00')).toBeTruthy()
    expect(screen.getAllByText('S/ 100.00').length).toBeGreaterThanOrEqual(2)

    await usuario.click(screen.getByRole('tab', { name: 'Rentabilidad' }))
    expect(await screen.findByText('Descuentos sin IGV')).toBeTruthy()
    expect(screen.getByText('S/ 21.19')).toBeTruthy()
  })
})

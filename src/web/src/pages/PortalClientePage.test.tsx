// @vitest-environment jsdom
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { PortalComprobante } from '../api/portal'
import { representacionFacturacion } from '../test/facturacion'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import * as descargas from '../utils/descarga'
import * as impresion from '../utils/impresion'
import { PortalClientePage } from './PortalClientePage'

const factura: PortalComprobante = {
  id: 'factura-propia', ventaId: 'venta-1', ordenServicioId: null, numeroOrden: null,
  tipo: 'Factura', serie: 'F003', numero: '000432', fecha: '2026-12-01T10:00:00Z',
  subtotalGravado: 100, subtotalExonerado: 0, subtotalInafecto: 0, porcentajeIgv: 18, montoIgv: 18, total: 118,
  estado: 'Emitido', metodoPagoPrincipal: null, observaciones: null, subtotalGratuito: 0,
  tieneXmlFirmado: true, tieneCdrIndividual: true, tieneRepresentacionFiscal: true,
}

describe('comprobantes en el portal del cliente', () => {
  it('muestra las descargas individuales y la impresión fiscal según los archivos disponibles', async () => {
    const usuario = userEvent.setup()
    const fiscal = representacionFacturacion()
    const descargar = vi.spyOn(descargas, 'descargarArchivo').mockResolvedValue(undefined)
    const abrir = vi.spyOn(impresion, 'abrirDocumento').mockResolvedValue(undefined)
    apiFalsa({
      ...usuarioConSesion({ roles: ['Cliente'], permisos: ['portal.acceso'] }),
      'GET /portal/resumen': { clienteId: 'cliente-1', clienteNombre: 'Cliente de prueba', cantidadUnidades: 0,
        cantidadOrdenesActivas: 0, cantidadPresupuestosPendientes: 0, saldoPendienteTotal: 0 },
      'GET /ordenes-servicio': [], 'GET /vehiculos': [], 'GET /citas': [], 'GET /pedidos-lima': [],
      'GET /portal/comprobantes': [
        factura,
        { ...factura, id: 'boleta-propia', tipo: 'Boleta', serie: 'B003', numero: '000241', tieneCdrIndividual: false },
        { ...factura, id: 'orden-interna', tipo: 'NotaVenta', serie: 'NV01', numero: '000001',
          tieneXmlFirmado: false, tieneCdrIndividual: false, tieneRepresentacionFiscal: false },
      ],
      'GET /portal/comprobantes/factura-propia/representacion': fiscal,
    })
    montar(<PortalClientePage />)
    await usuario.click(screen.getByRole('tab', { name: 'Comprobantes' }))

    const filaFactura = within(await screen.findByRole('row', { name: /Factura F003-000432/ }))
    await usuario.click(filaFactura.getByRole('button', { name: 'XML' }))
    expect(descargar).toHaveBeenLastCalledWith('/portal/comprobantes/factura-propia/xml', 'F003-000432.xml')
    await usuario.click(filaFactura.getByRole('button', { name: 'CDR' }))
    expect(descargar).toHaveBeenLastCalledWith('/portal/comprobantes/factura-propia/cdr', 'R-F003-000432.zip')
    await usuario.click(filaFactura.getByRole('button', { name: 'Ver e imprimir' }))
    expect(await abrir.mock.calls[0][0]()).toContain(fiscal.receptor.direccion)

    const filaBoleta = within(screen.getByRole('row', { name: /Boleta B003-000241/ }))
    await usuario.click(filaBoleta.getByRole('button', { name: 'XML' }))
    expect(descargar).toHaveBeenLastCalledWith('/portal/comprobantes/boleta-propia/xml', 'B003-000241.xml')
    expect(filaBoleta.queryByRole('button', { name: /CDR/ })).toBeNull()
    const filaInterna = within(screen.getByRole('row', { name: /NV01-000001/ }))
    expect(filaInterna.queryByRole('button')).toBeNull()
  })
})

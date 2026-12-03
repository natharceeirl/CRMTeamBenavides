// @vitest-environment jsdom
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { ComprobantePendienteSunat, PendientesSunatResponse } from '../api/facturacion'
import { apiFalsa, montar } from '../test/pantalla'
import * as descargas from '../utils/descarga'
import { FacturacionPage } from './FacturacionPage'

const comprobante = (estadoSunat: string, numero = '000001'): ComprobantePendienteSunat => ({
  id: `comprobante-${numero}`,
  ventaId: 'venta-1',
  tipo: 'Factura',
  serie: 'F001',
  numero,
  fechaCreacion: '2026-12-03T15:00:00Z',
  total: 118,
  estadoSunat,
  codigoRespuesta: null,
  descripcionRespuesta: null,
  resumen: null,
  estadoCola: 'Pendiente',
  intentos: 0,
  proximoIntentoUtc: null,
  ultimoError: null,
})

const filaDocumento = (numero: string) => within(screen.getByText(`F001-${numero}`, { exact: false }).closest('tr')!)

describe('monitor de facturación electrónica', () => {
  it('ofrece emisión y descargas según el estado y muestra el seguimiento del lote', async () => {
    const estados = [
      'NoEnviado', 'Firmado', 'EnColaEnvio', 'Rechazado', 'Aceptado',
      'AceptadoConObservaciones', 'TicketPendiente', 'BajaSolicitada', 'DadoDeBaja',
    ]
    const datos: PendientesSunatResponse = {
      comprobantes: estados.map((estado, i) => comprobante(estado, String(i + 1).padStart(6, '0'))),
      resumenes: [{
        id: 'resumen-1',
        identificador: 'RC-20261203-001',
        fechaReferencia: '2026-12-03',
        lineas: 2,
        estado: 'TicketPendiente',
        ticket: 'ticket-sunat-1',
        codigoRespuesta: '98',
        descripcionRespuesta: 'En proceso',
        estadoCola: 'Pendiente',
        ultimoError: 'SUNAT no respondió a tiempo',
      }],
    }
    datos.comprobantes[3] = {
      ...datos.comprobantes[3],
      codigoRespuesta: '2335',
      descripcionRespuesta: 'Documento rechazado',
      resumen: 'RA-20261203-001',
      intentos: 3,
      ultimoError: 'Revisar el documento',
    }
    apiFalsa({ 'GET /facturacion/pendientes': datos })
    montar(<FacturacionPage />)

    expect(await screen.findByRole('heading', { name: 'Facturación electrónica' })).toBeTruthy()
    await screen.findByText('ticket-sunat-1')
    expect(screen.getByText('03/12/2026')).toBeTruthy()
    expect(screen.getByText('98: En proceso')).toBeTruthy()
    expect(screen.getByText('SUNAT no respondió a tiempo')).toBeTruthy()
    const rechazado = filaDocumento('000004')
    expect(rechazado.getByText('2335: Documento rechazado')).toBeTruthy()
    expect(rechazado.getByText('Revisar el documento')).toBeTruthy()
    expect(rechazado.getByText('RA-20261203-001')).toBeTruthy()
    expect(rechazado.getByText(/3 intentos/)).toBeTruthy()

    estados.forEach((estado, i) => {
      const fila = filaDocumento(String(i + 1).padStart(6, '0'))
      expect(Boolean(fila.queryByRole('button', { name: 'Emitir / Reintentar' }))).toBe(i < 4)
      expect(Boolean(fila.queryByRole('button', { name: 'XML' }))).toBe(estado !== 'NoEnviado')
      expect(Boolean(fila.queryByRole('button', { name: 'CDR' }))).toBe(i >= 3 && i <= 5)
    })
    const lote = within(screen.getByText('RC-20261203-001').closest('tr')!)
    expect(lote.queryByRole('button')).toBeNull()
  })

  it('envía el comprobante, indica qué fila está cargando y refresca los pendientes', async () => {
    const usuario = userEvent.setup()
    let emitido = false
    let terminar!: () => void
    const espera = new Promise<void>((listo) => { terminar = listo })
    const { llamadas } = apiFalsa({
      'GET /facturacion/pendientes': () => ({
        comprobantes: [comprobante(emitido ? 'Aceptado' : 'Firmado'), comprobante('Firmado', '000002')],
        resumenes: [],
      }),
      'POST /comprobantes/comprobante-000001/emitir': async () => {
        await espera
        emitido = true
        return { comprobanteId: 'comprobante-000001', estadoSunat: 'Aceptado', observaciones: [] }
      },
    })
    montar(<FacturacionPage />)
    await screen.findByText('F001-000001', { exact: false })
    await usuario.click(filaDocumento('000001').getByRole('button', { name: 'Emitir / Reintentar' }))

    expect(filaDocumento('000001').getByRole('button', { name: /Emitir \/ Reintentar/ }).className).toContain('ant-btn-loading')
    expect((filaDocumento('000002').getByRole('button', { name: 'Emitir / Reintentar' }) as HTMLButtonElement).disabled).toBe(true)
    terminar()

    await screen.findByText('Aceptado')
    expect(llamadas.filter((llamada) => llamada.ruta === '/facturacion/pendientes')).toHaveLength(2)
    expect(filaDocumento('000001').queryByRole('button', { name: 'Emitir / Reintentar' })).toBeNull()
    expect(filaDocumento('000001').getByRole('button', { name: 'CDR' })).toBeTruthy()
  })

  it('descarga XML y CDR con su nombre y muestra los errores de descarga', async () => {
    const usuario = userEvent.setup()
    const descargar = vi.spyOn(descargas, 'descargarArchivo').mockResolvedValue()
    apiFalsa({ 'GET /facturacion/pendientes': { comprobantes: [comprobante('Aceptado')], resumenes: [] } })
    montar(<FacturacionPage />)

    await usuario.click(await screen.findByRole('button', { name: 'XML' }))
    expect(descargar).toHaveBeenLastCalledWith('/comprobantes/comprobante-000001/xml', 'F001-000001.xml')
    descargar.mockRejectedValueOnce(new Error('No se pudo descargar el CDR.'))
    await usuario.click(screen.getByRole('button', { name: 'CDR' }))
    expect(descargar).toHaveBeenLastCalledWith('/comprobantes/comprobante-000001/cdr', 'F001-000001.zip')
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'No se pudo descargar el CDR.')
  })

  it('muestra los mensajes de listas vacías', async () => {
    apiFalsa({ 'GET /facturacion/pendientes': { comprobantes: [], resumenes: [] } })
    montar(<FacturacionPage />)
    expect(await screen.findByText('No hay comprobantes pendientes de SUNAT')).toBeTruthy()
    expect(screen.getByText('No hay resúmenes ni lotes pendientes')).toBeTruthy()
  })

  it('muestra los errores de emisión y permite reintentar', async () => {
    const usuario = userEvent.setup()
    apiFalsa({
      'GET /facturacion/pendientes': { comprobantes: [comprobante('Firmado')], resumenes: [] },
      'POST /comprobantes/comprobante-000001/emitir': () =>
        new Response(JSON.stringify({ error: 'La firma no está configurada.' }), { status: 400 }),
    })
    montar(<FacturacionPage />)
    await usuario.click(await screen.findByRole('button', { name: 'Emitir / Reintentar' }))
    expect(await screen.findByRole('alert')).toHaveProperty('textContent', 'La firma no está configurada.')
    expect((screen.getByRole('button', { name: 'Emitir / Reintentar' }) as HTMLButtonElement).disabled).toBe(false)
  })
})

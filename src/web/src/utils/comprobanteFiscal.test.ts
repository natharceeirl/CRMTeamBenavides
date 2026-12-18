import { describe, expect, it } from 'vitest'
import { representacionFacturacion } from '../test/facturacion'
import { contenidoQrSunat, htmlComprobanteFiscal } from './comprobanteFiscal'

describe('representación fiscal del comprobante firmado', () => {
  it('genera el QR local con los campos SUNAT y muestra el valor resumen, cuotas y detracción', async () => {
    const documento = representacionFacturacion()
    expect(contenidoQrSunat(documento)).toBe('20455687765|01|F003|20|180.00|1180.00|2026-12-03|6|20100066603|')
    const html = await htmlComprobanteFiscal(documento)
    for (const texto of [
      'Factura electrónica', 'F003-20', 'Local original', 'Dirección original', 'OS-000024', 'A1B-234',
      'Servicio firmado', 'Operaciones gravadas', 'MIL CIENTO OCHENTA CON 00/100 SOLES',
      'Cronograma de cuotas', '15/12/2026', 'Código de bien/servicio 019 · 10 %', '00101221911',
      'Valor resumen', documento.digestValue, 'data:image/png;base64,', '@page { size: A4',
    ]) {
      expect(html).toContain(texto)
    }
  })

  it('imprime una boleta al contado sin cronograma, detracción ni placa si el XML no los contiene', async () => {
    const base = representacionFacturacion()
    const html = await htmlComprobanteFiscal({
      ...base, tipoDocumento: '03', serie: 'B003', numeroOrdenServicio: null, formaPago: 'Contado',
      netoPendiente: null, detraccion: null, cuotas: [], lineas: base.lineas.map((linea) => ({ ...linea, placa: null })),
    })
    expect(html).toContain('Boleta de venta electrónica')
    expect(html).toContain('Contado')
    expect(html).not.toContain('Cronograma de cuotas')
    expect(html).not.toContain('Cuenta del Banco de la Nación')
    expect(html).not.toContain('Placa')
    expect(html).not.toContain('Descuento global')
  })

  it('incluye subtotal gravado bruto y descuento global código 02 cuando viene del XML firmado', async () => {
    const base = representacionFacturacion()
    const html = await htmlComprobanteFiscal({
      ...base,
      gravadas: 900,
      igv: '162.00',
      total: '1062.00',
      importeEnLetras: 'MIL SESENTA Y DOS CON 00/100 SOLES',
      descuentoGlobal: {
        codigo: '02',
        baseBruta: 1000,
        factor: 0.1,
        montoBase: 100,
        montoIgv: 18,
        montoConIgv: 118,
      },
    })
    expect(html).toContain('Subtotal gravado bruto')
    expect(html).toContain('S/ 1,000.00')
    expect(html).toContain('Descuento global (cód. 02)')
    expect(html).toContain('− S/ 100.00')
    expect(html).toContain('− S/ 118.00')
    expect(html).toContain('S/ 900.00')
    expect(html).toContain('S/ 162.00')
    expect(html).toContain('S/ 1,062.00')
  })
})

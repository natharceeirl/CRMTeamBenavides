import { toDataURL } from 'qrcode'
import type { RepresentacionFiscalResponse } from '../api/tipos'
import { documentoImprimible, lineaTotal } from './documento'
import { importe, soles } from './formato'
import { escaparHtml } from './impresion'

const estilosFiscales = `
  @page { size: A4; margin: 14mm; }
  .cuadro-fiscal { border: 2px solid currentColor; padding: 10px 16px; text-align: center; min-width: 220px; }
  .cuadro-fiscal h2 { font-size: 16px; text-align: center; }
  .fiscal-qr { margin-top: 20px; break-inside: avoid; }
  .fiscal-qr img { display: block; width: 34mm; height: 34mm; }
  .fiscal-qr code { overflow-wrap: anywhere; }
  .fiscal-totales { break-inside: avoid; }
  thead { display: table-header-group; }
`

export function contenidoQrSunat(doc: RepresentacionFiscalResponse): string {
  return [
    doc.emisor.numeroDocumento, doc.tipoDocumento, doc.serie, doc.numero,
    doc.igv, doc.total, doc.fechaEmision, doc.receptor.tipoDocumento, doc.receptor.numeroDocumento, '',
  ].join('|')
}

const fechaImpresa = (fecha: string) => {
  const [anio, mes, dia] = fecha.split('-')
  return `${dia}/${mes}/${anio}`
}

const tiposDocumento: Record<string, string> = { '1': 'DNI', '4': 'Carné de extranjería', '6': 'RUC', '7': 'Pasaporte' }

export async function htmlComprobanteFiscal(doc: RepresentacionFiscalResponse): Promise<string> {
  const { emisor, receptor, detraccion, descuentoGlobal } = doc
  const tipo = doc.tipoDocumento === '03' ? 'Boleta de venta electrónica' : 'Factura electrónica'
  const numeracion = `${doc.serie}-${doc.numero}`
  const qr = await toDataURL(contenidoQrSunat(doc), { errorCorrectionLevel: 'Q', scale: 8, margin: 4 })
  const moneda = (valor: string | number) => doc.moneda === 'PEN'
    ? soles(Number(valor))
    : `${doc.moneda} ${importe(Number(valor))}`
  const identificacion = receptor.numeroDocumento === '-' ? '' :
    `${tiposDocumento[receptor.tipoDocumento] ?? 'Documento'} ${receptor.numeroDocumento}`
  const placas = [...new Set(doc.lineas.flatMap((linea) => linea.placa ? [linea.placa] : []))]
  const credito = doc.formaPago === 'Credito'

  return documentoImprimible(`${tipo} ${numeracion}`, `
  ${doc.estadoDocumento ? `<div class="anulado">${escaparHtml(doc.estadoDocumento)}</div>` : ''}
  <div class="cabecera">
    <div><h1>${escaparHtml(emisor.razonSocial)}</h1><div>${escaparHtml(emisor.direccion)}</div></div>
    <div class="cuadro-fiscal">
      <div>RUC ${escaparHtml(emisor.numeroDocumento)}</div>
      <h2>${tipo}</h2>
      <strong>${escaparHtml(numeracion)}</strong>
    </div>
  </div>

  <section class="bloque">
    <div>
      <div class="etiqueta">Cliente</div>
      <div>${escaparHtml(receptor.razonSocial)}</div>
      <div>${escaparHtml(identificacion)}</div>
      ${receptor.direccion ? `<div>${escaparHtml(receptor.direccion)}</div>` : ''}
    </div>
    <div>
      <div><strong>Fecha de emisión</strong> ${escaparHtml(fechaImpresa(doc.fechaEmision))}</div>
      <div><strong>Forma de pago</strong> ${credito ? 'Crédito' : 'Contado'}</div>
      ${doc.numeroOrdenServicio ? `<div><strong>N.° de orden de servicio</strong> ${escaparHtml(doc.numeroOrdenServicio)}</div>` : ''}
      ${placas.length ? `<div><strong>Placa</strong> ${escaparHtml(placas.join(', '))}</div>` : ''}
    </div>
  </section>

  <table>
    <thead><tr><th>Descripción</th><th class="num">Cantidad</th><th>Unidad</th><th class="num">Valor unitario</th><th class="num">IGV</th><th class="num">Importe</th></tr></thead>
    <tbody>
      ${doc.lineas.map((linea) => `<tr>
        <td>${escaparHtml(linea.descripcion)}
          ${linea.placa ? `<div class="sec">Placa ${escaparHtml(linea.placa)}</div>` : ''}
          ${linea.esGratuita ? '<div class="sec">Operación gratuita</div>' : ''}
        </td>
        <td class="num">${escaparHtml(linea.cantidad)}</td>
        <td>${escaparHtml(linea.unidad)}</td>
        <td class="num">${escaparHtml(moneda(linea.precioUnitario))}</td>
        <td class="num">${escaparHtml(moneda(linea.igv))}</td>
        <td class="num">${escaparHtml(moneda(linea.importe))}</td>
      </tr>`).join('')}
    </tbody>
  </table>
  <div class="totales fiscal-totales">
    ${descuentoGlobal && descuentoGlobal.montoBase > 0 ? lineaTotal('Subtotal gravado bruto', moneda(descuentoGlobal.baseBruta)) : ''}
    ${descuentoGlobal && descuentoGlobal.montoBase > 0 ? lineaTotal(`Descuento global (cód. ${descuentoGlobal.codigo})`, `− ${moneda(descuentoGlobal.montoBase)}`) : ''}
    ${descuentoGlobal && descuentoGlobal.montoBase > 0 ? lineaTotal('Desc. con IGV (ref.)', `− ${moneda(descuentoGlobal.montoConIgv)}`, 'sec') : ''}
    ${lineaTotal('Operaciones gravadas', moneda(doc.gravadas))}
    ${lineaTotal('Operaciones exoneradas', moneda(doc.exoneradas))}
    ${lineaTotal('Operaciones inafectas', moneda(doc.inafectas))}
    ${doc.gratuitas > 0 ? lineaTotal('Valor referencial de op. gratuitas', moneda(doc.gratuitas)) : ''}
    ${lineaTotal('IGV', moneda(doc.igv))}
    ${lineaTotal('Total', moneda(doc.total), 'total')}
  </div>
  <p><strong>Importe en letras</strong> ${escaparHtml(doc.importeEnLetras)}</p>

  ${credito ? `<section class="seccion">
    <h3>Cronograma de cuotas</h3>
    ${doc.netoPendiente === null ? '' : `<p>Neto pendiente de pago ${escaparHtml(moneda(doc.netoPendiente))}</p>`}
    <table><thead><tr><th>N.° de cuota</th><th>Vencimiento</th><th class="num">Importe</th></tr></thead>
    <tbody>${doc.cuotas.map((cuota) => `<tr><td>${escaparHtml(cuota.numero)}</td>
      <td>${escaparHtml(fechaImpresa(cuota.vencimiento))}</td><td class="num">${escaparHtml(moneda(cuota.importe))}</td></tr>`).join('')}</tbody></table>
  </section>` : ''}
  ${detraccion ? `<section class="seccion">
    <h3>Operación sujeta al Sistema de Pago de Obligaciones Tributarias con el Gobierno Central</h3>
    <div>Código de bien/servicio ${escaparHtml(detraccion.codigo)} · ${escaparHtml(detraccion.tasa)} % · ${escaparHtml(moneda(detraccion.importe))}</div>
    <div>Cuenta del Banco de la Nación ${escaparHtml(detraccion.cuenta)}</div>
  </section>` : ''}
  <div class="fiscal-qr">
    <img src="${escaparHtml(qr)}" alt="Código QR SUNAT">
    <div><strong>Valor resumen</strong> <code>${escaparHtml(doc.digestValue)}</code></div>
    <p>Representación impresa de la ${tipo.toLowerCase()}.</p>
  </div>
  `, estilosFiscales)
}

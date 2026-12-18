import { Table, Tag, type TableProps } from 'antd'
import type { PagoResponse } from '../api/tipos'
import { fechaHora, importe, soles } from '../utils/formato'
import { EstadoPagoTag } from './EstadoPagoTag'

type Props = {
  subtotalBruto?: number
  montoDescuento?: number
  montoDescuentoBase?: number
  montoDescuentoIgv?: number
  montoIgv?: number
  total: number
  ajusteNotas?: number
  totalPagado: number
  saldo: number
  estadoPago: string | null | undefined
  pagos: PagoResponse[]
}

const columnas: TableProps<PagoResponse>['columns'] = [
  { title: 'Fecha', dataIndex: 'fecha', className: 'num', render: (fecha: string) => fechaHora(fecha) },
  {
    title: 'Método',
    key: 'metodo',
    render: (_, pago) => (
      <>
        <div>{pago.metodoPagoNombre}</div>
        {(pago.referencia || pago.usuarioNombre) && (
          <div className="texto-secundario">
            {[pago.referencia, pago.usuarioNombre].filter(Boolean).join(' · ')}
          </div>
        )}
      </>
    ),
  },
  {
    title: '',
    key: 'tipo',
    render: (_, pago) => (pago.esAnticipo ? <Tag style={{ marginInlineEnd: 0 }}>Adelanto</Tag> : null),
  },
  { title: 'Monto', dataIndex: 'monto', align: 'right', className: 'num', render: (monto: number) => importe(monto) },
]

/** Total, lo pagado, el saldo y los pagos de una venta u orden. */
export function ResumenCobro({
  subtotalBruto,
  montoDescuento = 0,
  montoDescuentoBase,
  montoDescuentoIgv,
  montoIgv,
  total,
  ajusteNotas = 0,
  totalPagado,
  saldo,
  estadoPago,
  pagos,
}: Readonly<Props>) {
  const tieneDescuento = typeof montoDescuento === 'number' && montoDescuento > 0
  return (
    <>
      <div className="totales">
        {tieneDescuento && (
          <>
            <div>
              <div className="etiqueta">Subtotal bruto</div>
              <div className="valor">{soles(subtotalBruto ?? total + montoDescuento)}</div>
            </div>
            <div>
              <div className="etiqueta">Descuento</div>
              <div className="valor">− {soles(montoDescuento)}</div>
              {montoDescuentoBase != null && montoDescuentoIgv != null && (
                <div className="texto-secundario" style={{ fontSize: 12 }}>
                  Base {soles(montoDescuentoBase)} · IGV {soles(montoDescuentoIgv)}
                </div>
              )}
            </div>
            {montoIgv != null && (
              <div>
                <div className="etiqueta">IGV</div>
                <div className="valor">{soles(montoIgv)}</div>
              </div>
            )}
          </>
        )}
        <div>
          <div className="etiqueta">Total</div>
          <div className="valor">{soles(total)}</div>
        </div>
        {typeof ajusteNotas === 'number' && ajusteNotas !== 0 && (
          <div>
            <div className="etiqueta">Notas (NC/ND)</div>
            <div className="valor">{ajusteNotas > 0 ? '+ ' : '− '}{soles(Math.abs(ajusteNotas))}</div>
          </div>
        )}
        <div>
          <div className="etiqueta">Pagado</div>
          <div className="valor">{soles(totalPagado)}</div>
        </div>
        <div>
          <div className="etiqueta">Saldo</div>
          <div className="valor total">{soles(saldo)}</div>
        </div>
        <div>
          <div className="etiqueta">Estado</div>
          <div className="valor">
            <EstadoPagoTag estado={estadoPago} />
          </div>
        </div>
      </div>
      {pagos.length > 0 && (
        <Table
          rowKey="id"
          size="small"
          columns={columnas}
          dataSource={pagos}
          pagination={false}
          style={{ marginTop: 16 }}
        />
      )}
    </>
  )
}

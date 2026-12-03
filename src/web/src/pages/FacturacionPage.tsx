import { useState } from 'react'
import { Button, Space, Table, Tooltip, type TableProps } from 'antd'
import { BarraSuperior } from '../components/BarraSuperior'
import { AvisoError } from '../components/AvisoError'
import { EstadoSunatTag } from '../components/EstadoSunatTag'
import {
  rutaDescargaCdr,
  rutaDescargaXml,
  useEmitirComprobante,
  usePendientesSunat,
  type ComprobantePendienteSunat,
  type ResumenPendienteSunat,
} from '../api/facturacion'
import { descargarArchivo } from '../utils/descarga'
import { fechaDia, fechaHora, soles } from '../utils/formato'
import { estadosConCdr, estadosConEmision } from '../utils/facturacion'

type Respuesta = Pick<ComprobantePendienteSunat, 'codigoRespuesta' | 'descripcionRespuesta' | 'ultimoError'>

function RespuestaSunat({ codigoRespuesta, descripcionRespuesta, ultimoError }: Readonly<Respuesta>) {
  const respuesta = [codigoRespuesta, descripcionRespuesta].filter(Boolean).join(': ')
  if (!respuesta && !ultimoError) return '—'

  return (
    <Tooltip title={[respuesta, ultimoError].filter(Boolean).join(' · ')}>
      <div>
        {respuesta || '—'}
        {ultimoError && <div className="texto-secundario">{ultimoError}</div>}
      </div>
    </Tooltip>
  )
}

const columnasResumenes: TableProps<ResumenPendienteSunat>['columns'] = [
  { title: 'Identificador', dataIndex: 'identificador', className: 'num' },
  { title: 'Fecha', dataIndex: 'fechaReferencia', className: 'num', render: (fecha: string) => fechaDia(fecha) },
  { title: 'Líneas', dataIndex: 'lineas', align: 'right', className: 'num' },
  { title: 'Estado', dataIndex: 'estado', render: (estado: string) => <EstadoSunatTag estado={estado} /> },
  { title: 'Ticket', dataIndex: 'ticket', render: (ticket: string | null) => ticket ?? '—' },
  { title: 'Respuesta', key: 'respuesta', render: (_, resumen) => <RespuestaSunat {...resumen} /> },
]

export function FacturacionPage() {
  const pendientes = usePendientesSunat()
  const emitir = useEmitirComprobante()
  const [errorDescarga, setErrorDescarga] = useState<unknown>(null)

  const descargar = (comprobante: ComprobantePendienteSunat, formato: 'xml' | 'cdr') => {
    setErrorDescarga(null)
    const ruta = formato === 'xml' ? rutaDescargaXml(comprobante.id) : rutaDescargaCdr(comprobante.id)
    const extension = formato === 'xml' ? 'xml' : 'zip'
    descargarArchivo(ruta, `${comprobante.serie}-${comprobante.numero}.${extension}`).catch(setErrorDescarga)
  }

  const columnas: TableProps<ComprobantePendienteSunat>['columns'] = [
    {
      title: 'Documento',
      key: 'documento',
      render: (_, comprobante) => (
        <>
          <strong>{comprobante.tipo}</strong> {comprobante.serie ?? '—'}-{comprobante.numero ?? '—'}
        </>
      ),
    },
    { title: 'Fecha', dataIndex: 'fechaCreacion', className: 'num', render: (fecha: string) => fechaHora(fecha) },
    { title: 'Total', dataIndex: 'total', align: 'right', className: 'num', render: (total: number) => soles(total) },
    { title: 'Estado SUNAT', dataIndex: 'estadoSunat', render: (estado: string) => <EstadoSunatTag estado={estado} /> },
    { title: 'Respuesta', key: 'respuesta', render: (_, comprobante) => <RespuestaSunat {...comprobante} /> },
    {
      title: 'Cola',
      key: 'cola',
      render: (_, comprobante) => (
        <>
          {comprobante.estadoCola ?? '—'}
          {comprobante.intentos != null && ` · ${comprobante.intentos} intentos`}
        </>
      ),
    },
    { title: 'Resumen', dataIndex: 'resumen', className: 'num', render: (resumen: string | null) => resumen ?? '—' },
    {
      title: 'Acciones',
      key: 'acciones',
      align: 'right',
      render: (_, comprobante) => (
        <Space size="small">
          {estadosConEmision.includes(comprobante.estadoSunat) && (
            <Button
              loading={emitir.isPending && emitir.variables === comprobante.id}
              disabled={emitir.isPending && emitir.variables !== comprobante.id}
              onClick={() => emitir.mutate(comprobante.id)}
            >
              Emitir / Reintentar
            </Button>
          )}
          {comprobante.estadoSunat !== 'NoEnviado' && (
            <Button type="link" onClick={() => descargar(comprobante, 'xml')}>XML</Button>
          )}
          {estadosConCdr.includes(comprobante.estadoSunat) && (
            <Button type="link" onClick={() => descargar(comprobante, 'cdr')}>CDR</Button>
          )}
        </Space>
      ),
    },
  ]

  return (
    <>
      <BarraSuperior titulo="Facturación electrónica" />
      <div className="pagina">
        <section>
          <AvisoError error={pendientes.error ?? emitir.error ?? errorDescarga} />
          <h2>Comprobantes pendientes</h2>
          <Table
            rowKey="id"
            columns={columnas}
            dataSource={pendientes.data?.comprobantes ?? []}
            pagination={false}
            loading={pendientes.isPending}
            scroll={{ x: 1300 }}
            locale={{ emptyText: 'No hay comprobantes pendientes de SUNAT' }}
          />
        </section>
        <section>
          <h2>Resúmenes y lotes (RC/RA)</h2>
          <Table
            rowKey="id"
            columns={columnasResumenes}
            dataSource={pendientes.data?.resumenes ?? []}
            pagination={false}
            loading={pendientes.isPending}
            scroll={{ x: 900 }}
            locale={{ emptyText: 'No hay resúmenes ni lotes pendientes' }}
          />
        </section>
      </div>
    </>
  )
}

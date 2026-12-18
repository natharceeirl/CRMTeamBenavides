import { Form, Input, InputNumber, Modal, Segmented, Select, Switch, Table, type TableProps } from 'antd'
import { useEmitirNota } from '../api/facturacion'
import type { ComprobanteResponse, DetalleVentaResponse } from '../api/tipos'
import { motivosCredito, motivosDebito, solicitudNota, type CamposNota } from '../utils/facturacion'
import { AvisoError } from './AvisoError'

type Props = {
  comprobante: ComprobanteResponse
  detalles: DetalleVentaResponse[]
  abierto: boolean
  onCerrar: () => void
}

export function ModalNotaElectronica({ comprobante, detalles, abierto, onCerrar }: Readonly<Props>) {
  const [formulario] = Form.useForm<CamposNota>()
  const emitir = useEmitirNota()
  const tipoNota = Form.useWatch('tipoNota', formulario) ?? 'NotaCredito'
  const codigoMotivo = Form.useWatch('codigoMotivo', formulario) ?? '01'
  const credito = tipoNota === 'NotaCredito'
  const tieneDescuentoGlobal = comprobante.montoDescuentoGlobal > 0
  const opcionesCredito = tieneDescuentoGlobal
    ? motivosCredito.map((motivo) => (motivo.value === '07' ? { ...motivo, disabled: true } : motivo))
    : motivosCredito
  const inicialSerie = comprobante.tipo.trim().toLowerCase() === 'boleta' ? 'B' : 'F'
  const serieAfectada = comprobante.serie?.trim().toUpperCase() ?? ''
  const sufijoSerie = serieAfectada.startsWith(inicialSerie) && /^\d{3}$/.test(serieAfectada.slice(1))
    ? serieAfectada.slice(-2)
    : '01'
  const serieSugerida = (tipo: CamposNota['tipoNota']) =>
    `${inicialSerie}${tipo === 'NotaCredito' ? 'C' : 'D'}${sufijoSerie}`
  const cerrar = () => {
    formulario.resetFields()
    emitir.reset()
    onCerrar()
  }
  const enviar = (campos: CamposNota) => {
    emitir.mutate({ id: comprobante.id, datos: solicitudNota(campos) }, { onSuccess: cerrar })
  }
  const columnas: TableProps<DetalleVentaResponse & { indice: number }>['columns'] = [
    { title: 'Concepto', dataIndex: 'productoNombre' },
    { title: 'Cantidad original', dataIndex: 'cantidad' },
    {
      title: 'Cantidad a devolver', key: 'devolucion', render: (_, detalle) => (
        <>
          <Form.Item name={[detalle.indice, 'detalleVentaId']} hidden><Input /></Form.Item>
          <Form.Item name={[detalle.indice, 'cantidad']} getValueFromEvent={(valor) => valor ?? 0}
            rules={[{ required: true, type: 'number', min: 0, max: detalle.cantidad,
              message: 'La cantidad debe estar entre cero y la cantidad original.' }]} style={{ marginBottom: 0 }}>
            <InputNumber aria-label={`Cantidad a devolver de ${detalle.productoNombre}`} min={0} max={detalle.cantidad} />
          </Form.Item>
        </>
      ),
    },
  ]

  return (
    <Modal title={`Emitir nota · ${comprobante.serie}-${comprobante.numero}`} open={abierto}
      onCancel={cerrar} onOk={() => formulario.submit()} okText="Emitir nota" cancelText="Cancelar"
      confirmLoading={emitir.isPending} cancelButtonProps={{ disabled: emitir.isPending }}
      closable={!emitir.isPending} keyboard={!emitir.isPending} mask={{ closable: !emitir.isPending }} width={720} destroyOnHidden>
      <AvisoError error={emitir.error} />
      <Form<CamposNota> form={formulario} layout="vertical" requiredMark={false} onFinish={enviar} disabled={emitir.isPending}
        initialValues={{
          tipoNota: 'NotaCredito', serie: serieSugerida('NotaCredito'), codigoMotivo: '01',
          descripcion: '', montoDebito: null, debitoGravado: true,
          items: detalles.map((detalle) => ({ detalleVentaId: detalle.id, cantidad: 0 })),
        }}>
        <Form.Item label="Tipo de nota" name="tipoNota">
          <Segmented<CamposNota['tipoNota']>
            options={[{ value: 'NotaCredito', label: 'Nota de crédito' }, { value: 'NotaDebito', label: 'Nota de débito' }]}
            onChange={(tipo) => formulario.setFields([
              { name: 'serie', value: serieSugerida(tipo), errors: [] },
              { name: 'codigoMotivo', value: '01', errors: [] },
              { name: 'items', errors: [] },
              { name: 'montoDebito', errors: [] },
            ])} />
        </Form.Item>
        <Form.Item label="Serie" name="serie" rules={[{
          required: true,
          transform: (valor: string | undefined) => valor?.trim().toUpperCase(),
          pattern: new RegExp(`^${inicialSerie}[A-Z0-9]{3}$`),
          message: `Ingresa una serie de 4 caracteres alfanuméricos que empiece con ${inicialSerie}.`,
        }]}>
          <Input />
        </Form.Item>
        <Form.Item label="Motivo" name="codigoMotivo" rules={[{
          validator: async (_, valor: string) => {
            if (!(credito ? motivosCredito : motivosDebito).some((motivo) => motivo.value === valor)) {
              throw new Error('Elige un motivo válido.')
            }
          },
        }]}>
          <Select options={credito ? opcionesCredito : motivosDebito} />
        </Form.Item>
        {credito && tieneDescuentoGlobal && (
          <p className="aviso-precio" style={{ marginTop: -4 }}>
            Este comprobante tiene un descuento global (SUNAT cód. 02). Solo se permiten notas de crédito totales (01,
            02 o 06); la devolución parcial por ítem (07) no está habilitada.
          </p>
        )}
        {credito ? (
          <>
            {codigoMotivo === '07' && (
              <Form.List name="items" rules={[{
                validator: async (_, items: CamposNota['items']) => {
                  if (!items?.some((item) => item.cantidad > 0)) {
                    throw new Error('Selecciona al menos un ítem con cantidad a devolver mayor a cero.')
                  }
                },
              }]}>
                {(_, __, { errors }) => (
                  <Form.Item validateStatus={errors.length ? 'error' : undefined} help={errors.length ? <Form.ErrorList errors={errors} /> : undefined}>
                    <Table rowKey="id" columns={columnas} dataSource={detalles.map((detalle, indice) => ({ ...detalle, indice }))} pagination={false} />
                  </Form.Item>
                )}
              </Form.List>
            )}
            <Form.Item label="Descripción (opcional)" name="descripcion"><Input.TextArea rows={2} /></Form.Item>
          </>
        ) : (
          <>
            <Form.Item label="Monto de débito" name="montoDebito"
              rules={[{ required: true, type: 'number', min: Number.MIN_VALUE, message: 'Ingresa un monto mayor a cero.' }]}>
              <InputNumber min={0.01} precision={2} prefix="S/" />
            </Form.Item>
            <Form.Item label="¿Gravado con IGV?" name="debitoGravado" valuePropName="checked">
              <Switch />
            </Form.Item>
          </>
        )}
      </Form>
    </Modal>
  )
}

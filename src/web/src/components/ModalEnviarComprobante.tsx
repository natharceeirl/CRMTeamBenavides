import { Alert, Button, Form, Input, Modal } from 'antd'
import { useEnviarComprobantePorCorreo } from '../api/facturacion'
import { AvisoError } from './AvisoError'

type Props = {
  ventaId: string
  correoCliente: string | null
  tieneCdrIndividual: boolean
  onCerrar: () => void
}

export function ModalEnviarComprobante({ ventaId, correoCliente, tieneCdrIndividual, onCerrar }: Readonly<Props>) {
  const [formulario] = Form.useForm<{ correoDestino: string }>()
  const envio = useEnviarComprobantePorCorreo(ventaId)
  const correo = Form.useWatch('correoDestino', formulario) ?? correoCliente ?? ''

  return (
    <Modal title="Enviar comprobante por correo" open onCancel={onCerrar}
      onOk={() => formulario.submit()} okText="Confirmar envío" cancelText="Cancelar"
      confirmLoading={envio.isPending} cancelButtonProps={{ disabled: envio.isPending }}
      closable={!envio.isPending} keyboard={!envio.isPending} mask={{ closable: false }}
      footer={envio.data ? <Button onClick={onCerrar}>Cerrar</Button> : undefined}>
      {envio.data ? (
        <Alert type="success" showIcon
          title={`Comprobante enviado a ${envio.data.correoDestino}`}
          description={envio.data.adjuntoCdr ? 'Se adjuntaron el XML firmado y el CDR ZIP individual.' : 'Se adjuntó el XML firmado.'} />
      ) : (
        <>
          <AvisoError error={envio.error} />
          <Form form={formulario} layout="vertical" initialValues={{ correoDestino: correoCliente ?? '' }}
            onFinish={({ correoDestino }) => envio.mutate(correoDestino.trim())} disabled={envio.isPending}>
            <Form.Item label="Correo de destino" name="correoDestino" rules={[{
              required: true, type: 'email', transform: (valor?: string) => valor?.trim(),
              max: 254, message: 'Ingresa una dirección de correo electrónico válida.',
            }]}>
              <Input type="email" autoComplete="email" autoFocus />
            </Form.Item>
            <p>Se enviará a <strong>{correo.trim() || 'la dirección que ingreses'}</strong>.</p>
            <p>Adjuntos del comprobante</p>
            <ul>
              <li>XML firmado</li>
              {tieneCdrIndividual && <li>CDR ZIP individual, si el archivo está disponible</li>}
            </ul>
          </Form>
        </>
      )}
    </Modal>
  )
}

import { Alert, Button, DatePicker, Form, Input, InputNumber, Select, Space } from 'antd'
import dayjs, { type Dayjs } from 'dayjs'
import { useEffect } from 'react'
import { useDetraccionConfig } from '../api/facturacion'
import { useMetodosPago } from '../api/pagos'
import type { RegistrarComprobanteRequest, VentaDetalleResponse } from '../api/tipos'
import { errorCuotas, errorSerieTipo, montoDetraccion, solicitudComprobante, sugiereDetraccion, type CamposComprobante } from '../utils/facturacion'
import { soles } from '../utils/formato'
import { AvisoError } from './AvisoError'

type Props = {
  venta: VentaDetalleResponse
  guardando: boolean
  error: unknown
  onRegistrar: (datos: RegistrarComprobanteRequest) => Promise<void>
  onCancelar: () => void
}

export function FormularioComprobante({ venta, guardando, error, onRegistrar, onCancelar }: Readonly<Props>) {
  const [formulario] = Form.useForm<CamposComprobante>()
  const tipo = Form.useWatch('tipo', formulario) ?? 'Boleta'
  const tieneDetraccion = Form.useWatch('tieneDetraccion', { form: formulario, preserve: true }) ?? sugiereDetraccion(venta.detalles)
  const condicionPago = Form.useWatch('condicionPago', formulario) ?? 0
  const codigoElegido = Form.useWatch('detraccionCodigoBienServicio', { form: formulario, preserve: true })
  const detraccion = tipo === 'Factura' && tieneDetraccion
  const configuracion = useDetraccionConfig(detraccion)
  const codigoPorDefecto = configuracion.data?.codigoBienServicio
  const codigos = configuracion.data?.codigosHabilitados ?? []
  const buscarBien = (codigo?: string) => codigos.find((bien) => bien.codigo === codigo)
  const bienElegido = detraccion ? buscarBien(codigoElegido ?? codigoPorDefecto) : undefined
  const metodos = useMetodosPago()
  const monto = bienElegido ? montoDetraccion(venta.total, bienElegido.porcentaje) : 0
  const neto = Math.round((venta.total - monto) * 100) / 100
  const sinCuenta = detraccion && !configuracion.data?.cuentaBanco?.trim()
  const avisoCuenta = 'Configura la cuenta de detracción del emisor antes de registrar el comprobante.'
  const avisoCodigo = 'Elige un código de detracción del catálogo disponible.'

  useEffect(() => {
    if (detraccion && codigoPorDefecto && !codigoElegido) {
      formulario.setFieldValue('detraccionCodigoBienServicio', codigoPorDefecto)
    }
  }, [codigoElegido, codigoPorDefecto, detraccion, formulario])

  const enviar = async (campos: CamposComprobante) => {
    // Se comprueba de nuevo el neto con la configuración vigente antes de registrar.
    const aplicaDetraccion = campos.tipo === 'Factura' && campos.tieneDetraccion
    const bien = aplicaDetraccion ? buscarBien(campos.detraccionCodigoBienServicio) : undefined
    const errorCuenta = aplicaDetraccion && !configuracion.data?.cuentaBanco?.trim()
    const errorCodigo = aplicaDetraccion && !bien
    const montoElegido = bien ? montoDetraccion(venta.total, bien.porcentaje) : 0
    const errorCredito = campos.condicionPago === 1 ? errorCuotas(campos.cuotas, venta.total - montoElegido) : undefined
    const errorSerie = errorSerieTipo(campos.tipo, campos.serie)
    if (errorCuenta || errorCodigo || errorCredito || errorSerie) {
      formulario.setFields([
        { name: 'tieneDetraccion', errors: errorCuenta ? [avisoCuenta] : [] },
        { name: 'detraccionCodigoBienServicio', errors: errorCodigo ? [avisoCodigo] : [] },
        { name: 'cuotas', errors: errorCredito ? [errorCredito] : [] },
        { name: 'serie', errors: errorSerie ? [errorSerie] : [] },
      ])
      return
    }
    try {
      await onRegistrar(solicitudComprobante(campos))
    } catch {
      // El error de la mutación se muestra en AvisoError y conserva el formulario.
    }
  }

  return (
    <Form<CamposComprobante> form={formulario} layout="vertical" requiredMark={false} onFinish={enviar}
      initialValues={{
        tipo: 'Boleta', serie: '', numero: '', metodoPagoPrincipal: null, observaciones: '',
        tieneDetraccion: sugiereDetraccion(venta.detalles), condicionPago: 0, cuotas: [],
      }}>
      <AvisoError error={error ?? (detraccion ? configuracion.error : null)} />
      <p className="texto-secundario">
        Sin comprobante (Nota interna) conserva la venta sin documento. Una Boleta / Factura electrónica con serie F/B se envía a SUNAT; una serie de otro talonario queda como registro interno.
      </p>
      <div className="formulario-grid">
        <Form.Item label="Tipo de comprobante" name="tipo">
          <Select options={[{ value: 'Boleta', label: 'Boleta' }, { value: 'Factura', label: 'Factura' }]} />
        </Form.Item>
        <Form.Item label="Método de pago principal" name="metodoPagoPrincipal" getValueFromEvent={(valor) => valor ?? null}>
          <Select allowClear loading={metodos.isPending} placeholder="El del pago más grande"
            options={(metodos.data ?? []).map((metodo) => ({ value: metodo.nombre, label: metodo.nombre }))} />
        </Form.Item>
        <Form.Item label="Serie" name="serie" rules={[{ max: 10, message: 'La serie debe tener como máximo 10 caracteres.' }]}>
          <Input placeholder="Ej. B001" maxLength={10} />
        </Form.Item>
        <Form.Item label="Número" name="numero" rules={[{ max: 20, message: 'El número debe tener como máximo 20 caracteres.' }]}>
          <Input placeholder="Ej. 000124" maxLength={20} />
        </Form.Item>
        {tipo === 'Factura' && (
          <Form.Item label="Tipo de operación" name="tieneDetraccion" className="ancho-completo"
            rules={[{
              validator: async (_, valor: boolean) => {
                if (valor && !configuracion.data?.cuentaBanco?.trim()) throw new Error(avisoCuenta)
              },
            }]}>
            <Select options={[{ value: false, label: 'Venta interna' }, { value: true, label: 'Operación sujeta a detracción' }]} />
          </Form.Item>
        )}
        {detraccion && (
          <div className="ancho-completo">
            {sinCuenta && !configuracion.isPending && <Alert type="warning" showIcon title={avisoCuenta} />}
            <Form.Item label="Código de bien/servicio (detracción)" name="detraccionCodigoBienServicio" className="ancho-completo"
              rules={[{ required: true, message: avisoCodigo }]}>
              <Select loading={configuracion.isFetching}
                options={codigos.map((bien) => ({ value: bien.codigo, label: `${bien.codigo} · ${bien.descripcion}` }))} />
            </Form.Item>
            <table className="tabla-simple"><tbody>
              <tr><td>Cuenta de detracción</td><td>{configuracion.data?.cuentaBanco ?? 'Sin configurar'}</td></tr>
              <tr><td>Medio de pago</td><td>{configuracion.data?.medioPagoCodigo ?? '—'}</td></tr>
              <tr><td>Porcentaje</td><td>{bienElegido ? `${bienElegido.porcentaje}%` : '—'}</td></tr>
              <tr><td>Detracción</td><td>{bienElegido ? soles(monto) : '—'}</td></tr>
            </tbody></table>
          </div>
        )}
        <Form.Item label="Forma de pago" name="condicionPago">
          <Select options={[{ value: 0, label: 'Contado' }, { value: 1, label: 'Crédito' }]} />
        </Form.Item>
        {condicionPago === 1 && (
          <div className="ancho-completo">
            <p>Monto neto pendiente: <strong>{detraccion && !bienElegido ? '—' : soles(neto)}</strong></p>
            <Form.List name="cuotas" rules={[{
              validator: async (_, cuotas: CamposComprobante['cuotas']) => {
                const mensaje = errorCuotas(cuotas, neto)
                if (mensaje) throw new Error(mensaje)
              },
            }]}>
              {(campos, { add, remove }, { errors }) => (
                <>
                  {campos.map((campo) => (
                    <Space key={campo.key} align="start" wrap>
                      <Form.Item label={`Monto cuota ${campo.name + 1}`} name={[campo.name, 'monto']}
                        rules={[{ required: true, type: 'number', min: Number.MIN_VALUE, message: 'Ingresa un monto mayor a cero.' }]}>
                        <InputNumber min={0.01} precision={2} prefix="S/" />
                      </Form.Item>
                      <Form.Item label={`Vencimiento cuota ${campo.name + 1}`} name={[campo.name, 'fechaVencimiento']}
                        rules={[{
                          validator: async (_, fecha: Dayjs | null | undefined) => {
                            if (!fecha?.isValid() || !fecha.isAfter(dayjs(), 'day')) {
                              throw new Error('El vencimiento debe ser posterior a hoy.')
                            }
                          },
                        }]}>
                        <DatePicker format="DD/MM/YYYY" disabledDate={(fecha) => !fecha.isAfter(dayjs(), 'day')} />
                      </Form.Item>
                      <Button onClick={() => remove(campo.name)} aria-label={`Quitar cuota ${campo.name + 1}`}>Quitar</Button>
                    </Space>
                  ))}
                  <Form.Item validateStatus={errors.length ? 'error' : undefined} help={errors.length ? <Form.ErrorList errors={errors} /> : undefined}>
                    <Button onClick={() => add({ monto: null, fechaVencimiento: null })}>Agregar cuota</Button>
                  </Form.Item>
                </>
              )}
            </Form.List>
          </div>
        )}
        <Form.Item label="Observaciones" name="observaciones" className="ancho-completo"
          rules={[{ max: 500, message: 'Las observaciones deben tener como máximo 500 caracteres.' }]}>
          <Input.TextArea rows={2} maxLength={500} />
        </Form.Item>
      </div>
      <Space>
        <Button type="primary" htmlType="submit" loading={guardando} disabled={detraccion && (sinCuenta || !bienElegido || configuracion.isFetching)}>Guardar comprobante</Button>
        <Button onClick={onCancelar} disabled={guardando}>Cancelar</Button>
      </Space>
    </Form>
  )
}

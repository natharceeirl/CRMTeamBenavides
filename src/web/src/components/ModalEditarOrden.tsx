import dayjs, { type Dayjs } from 'dayjs'
import { DatePicker, Form, Input, InputNumber, Modal, Select } from 'antd'
import {
  LONGITUD_MAXIMA_NUMERO_ORDEN,
  MODALIDADES_ATENCION,
  TIPOS_ATENCION,
  reglaTiposAtencion,
  tiposAtencionDe,
  TIPOS_FALLA,
  fechaIngresoOrden,
  motivoEntregaInvalida,
  motivoIngresoInvalido,
  useActualizarIdentificacionOrden,
  useActualizarOrden,
  useOrdenes,
} from '../api/ordenes'
import type { ModalidadAtencion, OrdenServicioDetalleResponse, TipoAtencion, TipoFalla } from '../api/tipos'
import { ordenMidePorHoras, textoLectura, ultimaLecturaRegistrada } from '../utils/unidades'
import { AvisoError } from './AvisoError'

type Props = {
  abierto: boolean
  orden: OrdenServicioDetalleResponse
  /** En órdenes Entregadas o Canceladas solo se permite corregir número de OS y fecha/hora de ingreso. */
  soloIdentificacion?: boolean
  onCerrar: () => void
}

type Campos = {
  numeroOrden?: string
  fechaIngreso?: Dayjs | null
  tiposAtencion?: TipoAtencion[]
  modalidadAtencion?: ModalidadAtencion
  tipoFalla?: TipoFalla
  motivoFalla?: string
  observaciones?: string
  fechaEstimadaEntrega?: Dayjs | null
  lecturaIngreso?: number | null
}

/**
 * Datos de recepción y seguimiento de la orden. La API solo cambia lo que se
 * manda: un campo en null queda como estaba. En modo `soloIdentificacion`
 * (órdenes entregadas o canceladas) únicamente permite corregir número de OS
 * y fecha/hora de ingreso mediante el endpoint acotado PATCH /identificacion.
 */
export function ModalEditarOrden({ abierto, orden, soloIdentificacion = false, onCerrar }: Readonly<Props>) {
  const [formulario] = Form.useForm<Campos>()
  const actualizar = useActualizarOrden()
  const actualizarIdentificacion = useActualizarIdentificacionOrden()

  const enHoras = ordenMidePorHoras(orden)
  const ingreso = dayjs(fechaIngresoOrden(orden))
  const fechaIngresoForm = Form.useWatch('fechaIngreso', formulario)
  const ingresoEfectivo = fechaIngresoForm ?? ingreso

  // La lectura de esta orden no puede ser menor que la de las órdenes que la
  // unidad tuvo antes. La lectura actual de la unidad no cuenta: pudo
  // registrarse después de esta orden.
  const ordenesDeLaUnidad = useOrdenes({ vehiculoId: orden.vehiculoId }, abierto && !soloIdentificacion)
  const anteriores = (ordenesDeLaUnidad.data ?? []).filter(
    (otra) => otra.id !== orden.id && dayjs(fechaIngresoOrden(otra)).isBefore(ingresoEfectivo),
  )
  const lecturaAnterior = ultimaLecturaRegistrada(enHoras, null, anteriores)

  const cerrar = () => {
    actualizar.reset()
    actualizarIdentificacion.reset()
    onCerrar()
  }

  const enviar = async (campos: Campos) => {
    const numeroRecortado = campos.numeroOrden?.trim() ?? ''
    const cambiaNumero = Boolean(numeroRecortado) && numeroRecortado !== (orden.numeroOrden ?? '')
    const cambiaFechaIngreso = campos.fechaIngreso != null && !campos.fechaIngreso.isSame(ingreso, 'minute')

    if (soloIdentificacion) {
      if (!cambiaNumero && !cambiaFechaIngreso) {
        cerrar()
        return
      }
      await actualizarIdentificacion.mutateAsync({
        id: orden.id,
        datos: {
          numeroOrden: cambiaNumero ? numeroRecortado : null,
          fechaIngreso: cambiaFechaIngreso ? campos.fechaIngreso!.toISOString() : null,
        },
      })
      cerrar()
      return
    }

    await actualizar.mutateAsync({
      id: orden.id,
      datos: {
        numeroOrden: cambiaNumero ? numeroRecortado : null,
        fechaIngreso: cambiaFechaIngreso ? campos.fechaIngreso!.toISOString() : null,
        tipoAtencion: campos.tiposAtencion?.[0],
        tiposAtencion: campos.tiposAtencion,
        modalidadAtencion: campos.modalidadAtencion,
        tipoFalla: campos.tipoFalla ?? null,
        motivoFalla: campos.motivoFalla?.trim() ?? '',
        observaciones: campos.observaciones?.trim() ?? '',
        fechaEstimadaEntrega: campos.fechaEstimadaEntrega?.toISOString() ?? null,
        kilometrajeIngreso: !enHoras && campos.lecturaIngreso != null ? Math.round(campos.lecturaIngreso) : null,
        horasUsoIngreso: enHoras ? (campos.lecturaIngreso ?? null) : null,
      },
    })
    cerrar()
  }

  return (
    <Modal
      title={soloIdentificacion ? 'Corregir número y fecha de ingreso' : 'Editar datos de la orden'}
      open={abierto}
      onCancel={cerrar}
      onOk={() => formulario.submit()}
      okText="Guardar"
      cancelText="Cancelar"
      confirmLoading={actualizar.isPending || actualizarIdentificacion.isPending}
      width={soloIdentificacion ? 520 : 640}
      destroyOnHidden
    >
      <AvisoError error={actualizar.error ?? actualizarIdentificacion.error} />
      {soloIdentificacion && (
        <p className="texto-secundario" style={{ marginTop: 0, marginBottom: 16 }}>
          En órdenes entregadas o canceladas solo se permite corregir el número de OS y la fecha y hora de ingreso.
          El cambio queda registrado en auditoría.
        </p>
      )}
      <Form<Campos>
        form={formulario}
        layout="vertical"
        requiredMark={false}
        onFinish={enviar}
        initialValues={{
          numeroOrden: orden.numeroOrden ?? '',
          fechaIngreso: ingreso,
          tiposAtencion: tiposAtencionDe(orden) as TipoAtencion[],
          modalidadAtencion: orden.modalidadAtencionId ?? 0,
          tipoFalla: orden.tipoFallaId ?? undefined,
          motivoFalla: orden.motivoFalla ?? '',
          observaciones: orden.observaciones ?? '',
          fechaEstimadaEntrega: orden.fechaEstimadaEntrega ? dayjs(orden.fechaEstimadaEntrega) : null,
          lecturaIngreso: (enHoras ? orden.horasUsoIngreso : orden.kilometrajeIngreso) ?? null,
        }}
      >
        <div className="formulario-grid">
          <Form.Item
            label="Número de orden (OS)"
            name="numeroOrden"
            rules={[{ required: true, whitespace: true, message: 'Ingresa el número de orden' }]}
          >
            <Input maxLength={LONGITUD_MAXIMA_NUMERO_ORDEN} placeholder="Ej. 1045, OS-000125 o OT-2026-01" />
          </Form.Item>
          <Form.Item
            label="Fecha y hora de ingreso"
            name="fechaIngreso"
            rules={[
              { required: true, message: 'Elige la fecha y hora de ingreso' },
              {
                validator: async (_, valor: Dayjs | null | undefined) => {
                  const motivo = motivoIngresoInvalido(valor, {
                    fechaSalida: orden.fechaSalida,
                    fechaCierre: orden.fechaCierre,
                  })
                  if (motivo) throw new Error(motivo)
                },
              },
            ]}
          >
            <DatePicker
              showTime={{ format: 'HH:mm' }}
              format="DD/MM/YYYY HH:mm"
              disabledDate={(dia) => dia.isAfter(dayjs(), 'day')}
              style={{ width: '100%' }}
            />
          </Form.Item>
          {!soloIdentificacion && (
            <>
              <Form.Item label="Tipo de atención" name="tiposAtencion" rules={[reglaTiposAtencion]}>
                <Select mode="multiple" options={TIPOS_ATENCION} placeholder="Elige el tipo de atención" />
              </Form.Item>
              <Form.Item label="Modalidad" name="modalidadAtencion">
                <Select options={MODALIDADES_ATENCION} />
              </Form.Item>
              <Form.Item label="Tipo de falla" name="tipoFalla">
                <Select allowClear placeholder="Sin clasificar" options={TIPOS_FALLA} />
              </Form.Item>
              <Form.Item
                label="Entrega estimada"
                name="fechaEstimadaEntrega"
                dependencies={['fechaIngreso']}
                rules={[
                  {
                    validator: async (_, entrega: Dayjs | null | undefined) => {
                      const motivo = motivoEntregaInvalida(entrega, ingresoEfectivo)
                      if (motivo) throw new Error(motivo)
                    },
                  },
                ]}
              >
                <DatePicker
                  showTime={{ format: 'HH:mm' }}
                  format="DD/MM/YYYY HH:mm"
                  disabledDate={(dia) => dia.isBefore(ingresoEfectivo, 'day')}
                  style={{ width: '100%' }}
                />
              </Form.Item>
              <Form.Item
                label={enHoras ? 'Horas de uso al ingresar' : 'Kilometraje al ingresar'}
                name="lecturaIngreso"
                extra={
                  lecturaAnterior == null ? undefined : `Orden anterior: ${textoLectura(lecturaAnterior, enHoras)}`
                }
                rules={[
                  {
                    validator: async (_, lectura: number | null | undefined) => {
                      if (lectura != null && lecturaAnterior != null && lectura < lecturaAnterior) {
                        throw new Error(
                          `No puede ser menor que la de la orden anterior (${textoLectura(lecturaAnterior, enHoras)}).`,
                        )
                      }
                    },
                  },
                ]}
              >
                <InputNumber min={0} precision={enHoras ? 1 : 0} style={{ width: '100%' }} />
              </Form.Item>
              <Form.Item label="Falla o pedido del cliente" name="motivoFalla" className="ancho-completo">
                <Input.TextArea rows={3} />
              </Form.Item>
              <Form.Item label="Observaciones de recepción" name="observaciones" className="ancho-completo">
                <Input.TextArea rows={2} />
              </Form.Item>
            </>
          )}
        </div>
      </Form>
    </Modal>
  )
}

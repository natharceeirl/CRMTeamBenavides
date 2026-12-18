import { Form, Input, InputNumber, Radio, type FormInstance } from 'antd'
import type { TipoDescuento } from '../api/tipos'
import { TIPO_DESCUENTO } from '../api/ventas'
import { colores } from '../theme/tokens'
import type { VistaPreviaDescuento } from '../utils/descuentos'
import { soles } from '../utils/formato'

export type CamposDescuento = {
  tipoDescuento?: TipoDescuento
  valorDescuento?: number | null
  motivoDescuento?: string | null
}

type Props = {
  formulario: FormInstance
  vistaPrevia: VistaPreviaDescuento
  deshabilitado?: boolean
  /** Muestra la tabla completa de subtotal bruto, descuento, base, IGV y total neto. */
  mostrarDesglose?: boolean
}

const opcionesTipo: { value: TipoDescuento; label: string }[] = [
  { value: TIPO_DESCUENTO.ninguno, label: 'Sin descuento' },
  { value: TIPO_DESCUENTO.montoFijo, label: 'Monto fijo (S/)' },
  { value: TIPO_DESCUENTO.porcentaje, label: 'Porcentaje (%)' },
]

/**
 * Bloque reutilizable para configurar el descuento global (SUNAT catálogo 53, código 02).
 * Debe renderizarse solo para usuarios con el permiso `descuentos.aplicar`.
 */
export function CamposDescuentoGlobal({
  formulario,
  vistaPrevia,
  deshabilitado = false,
  mostrarDesglose = true,
}: Readonly<Props>) {
  const tipo = (Form.useWatch('tipoDescuento', formulario) as TipoDescuento | undefined) ?? TIPO_DESCUENTO.ninguno
  const activo = tipo !== TIPO_DESCUENTO.ninguno
  const esPorcentaje = tipo === TIPO_DESCUENTO.porcentaje

  const excluidos = [
    vistaPrevia.subtotalExonerado > 0 ? `exonerado ${soles(vistaPrevia.subtotalExonerado)}` : null,
    vistaPrevia.subtotalInafecto > 0 ? `inafecto ${soles(vistaPrevia.subtotalInafecto)}` : null,
    vistaPrevia.subtotalGratuito > 0 ? `gratuito ${soles(vistaPrevia.subtotalGratuito)}` : null,
  ].filter(Boolean)

  return (
    <div
      style={{
        marginTop: 16,
        padding: 16,
        background: colores.neutro100,
        border: `1px solid ${colores.neutro300}`,
      }}
    >
      <Form.Item
        label="Descuento global"
        name="tipoDescuento"
        style={{ marginBottom: activo ? 12 : 0 }}
      >
        <Radio.Group
          options={opcionesTipo}
          optionType="button"
          disabled={deshabilitado}
          onChange={(evento) => {
            const nuevo = evento.target.value as TipoDescuento
            if (nuevo === TIPO_DESCUENTO.ninguno) {
              formulario.setFields([
                { name: 'valorDescuento', value: null, errors: [] },
                { name: 'motivoDescuento', value: '', errors: [] },
              ])
            } else {
              formulario.setFields([{ name: 'valorDescuento', value: null, errors: [] }])
            }
          }}
        />
      </Form.Item>

      {activo && (
        <>
          <div style={{ display: 'grid', gridTemplateColumns: 'minmax(180px, 240px) 1fr', gap: 12 }}>
            <Form.Item
              label={esPorcentaje ? 'Porcentaje de descuento' : 'Monto a descontar (inc. IGV)'}
              name="valorDescuento"
              rules={[
                { required: true, type: 'number', min: 0.01, message: 'Ingresa un valor mayor a 0.' },
                {
                  validator: async () => {
                    if (vistaPrevia.error) {
                      throw new Error(vistaPrevia.error)
                    }
                  },
                },
              ]}
              style={{ marginBottom: 8 }}
            >
              <InputNumber
                min={0.01}
                max={esPorcentaje ? 99.99 : undefined}
                precision={2}
                step={esPorcentaje ? 1 : 5}
                prefix={esPorcentaje ? undefined : 'S/'}
                suffix={esPorcentaje ? '%' : undefined}
                placeholder={esPorcentaje ? 'Ej. 10' : 'Ej. 25.00'}
                style={{ width: '100%' }}
                disabled={deshabilitado}
              />
            </Form.Item>

            <Form.Item
              label="Motivo del descuento"
              name="motivoDescuento"
              rules={[
                { required: true, whitespace: true, message: 'Debes registrar el motivo del descuento.' },
                { max: 500, message: 'El motivo no puede superar los 500 caracteres.' },
              ]}
              style={{ marginBottom: 8 }}
            >
              <Input
                maxLength={500}
                placeholder="Ej. Cortesía por cliente frecuente o redondeo autorizado"
                disabled={deshabilitado}
              />
            </Form.Item>
          </div>

          <p className="texto-secundario" style={{ margin: '0 0 8px' }}>
            {esPorcentaje
              ? 'El porcentaje se calcula sobre la parte gravada (con IGV) y afecta la base imponible y el IGV (SUNAT cód. 02).'
              : 'El monto fijo incluye IGV: reduce exactamente ese importe del total y se descompone entre base imponible e IGV (SUNAT cód. 02).'}
          </p>

          {vistaPrevia.esMixta && (
            <p className="aviso-precio" style={{ marginTop: 8, marginBottom: 8 }}>
              Venta mixta: el descuento aplica únicamente sobre los ítems gravados ({soles(vistaPrevia.totalGravadoBruto)}).
              Los conceptos no gravados ({excluidos.join(', ')}) no se modifican.
            </p>
          )}

          {vistaPrevia.error && (
            <p className="aviso-precio" role="status" style={{ marginTop: 8, marginBottom: 8 }}>
              {vistaPrevia.error}
            </p>
          )}

          {mostrarDesglose && vistaPrevia.tieneDescuento && (
            <table className="tabla-simple" style={{ marginTop: 12, fontSize: 14 }}>
              <tbody>
                <tr>
                  <td>Subtotal bruto</td>
                  <td>{soles(vistaPrevia.subtotalBruto)}</td>
                </tr>
                <tr>
                  <td>Descuento global</td>
                  <td>− {soles(vistaPrevia.montoDescuento)}</td>
                </tr>
                <tr>
                  <td className="texto-secundario">Base del descuento (sin IGV)</td>
                  <td className="texto-secundario">− {soles(vistaPrevia.montoDescuentoBase)}</td>
                </tr>
                <tr>
                  <td className="texto-secundario">IGV descontado</td>
                  <td className="texto-secundario">− {soles(vistaPrevia.montoDescuentoIgv)}</td>
                </tr>
                <tr>
                  <td>Op. gravadas netas</td>
                  <td>{soles(vistaPrevia.baseNeta)}</td>
                </tr>
                <tr>
                  <td>IGV neto</td>
                  <td>{soles(vistaPrevia.igvNeto)}</td>
                </tr>
                <tr>
                  <td><strong>Total neto estimado</strong></td>
                  <td><strong>{soles(vistaPrevia.totalNeto)}</strong></td>
                </tr>
              </tbody>
            </table>
          )}
        </>
      )}
    </div>
  )
}

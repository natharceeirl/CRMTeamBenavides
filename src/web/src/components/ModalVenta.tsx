import { useState } from 'react'
import { Button, Form, InputNumber, Modal, Radio, Select, Space } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { esMoto, useProductos } from '../api/inventario'
import { useConfiguracionEmpresa } from '../api/configuracion'
import { TIPO_DESCUENTO, useCrearVenta } from '../api/ventas'
import type { TipoDescuento, VentaDetalleResponse } from '../api/tipos'
import { AvisoError } from './AvisoError'
import { CampoCliente } from './CampoCliente'
import { CamposDescuentoGlobal, type CamposDescuento } from './CamposDescuentoGlobal'
import { SelectorMotos } from './SelectorMotos'
import { precioDistintoAlDeLista } from './AvisoPrecioGerencia'
import { ModalAltaRapidaRepuesto } from './ModalesAltaRapida'
import { useSesion } from '../auth/sesion'
import { PERMISOS } from '../auth/acceso'
import { calcularVistaPreviaDescuento, descomponerLineaGravada } from '../utils/descuentos'
import { soles } from '../utils/formato'
import { precioListaSoles, textoPrecioLista } from '../utils/precios'

type Props = {
  abierto: boolean
  onCerrar: () => void
  /** Recibe la venta creada, para abrirla y cobrarla. */
  onCreada?: (venta: VentaDetalleResponse) => void
}

type Linea = {
  productoId?: string
  cantidad?: number
  precioUnitario?: number | null
  /** Si el producto es una moto: la moto exacta de cada unidad, por su serie. */
  unidadesInventarioIds?: string[]
}

type Campos = CamposDescuento & {
  clienteId: string
  esCotizacion: boolean
  detalles: Linea[]
}

export function ModalVenta({ abierto, onCerrar, onCreada }: Readonly<Props>) {
  const [formulario] = Form.useForm<Campos>()
  const productos = useProductos()
  const empresa = useConfiguracionEmpresa()
  const crear = useCrearVenta()
  const { tienePermiso } = useSesion()
  const puedeRegistrarRepuesto = tienePermiso(PERMISOS.inventarioCrear)
  const puedeAplicarDescuentos = tienePermiso(PERMISOS.descuentosAplicar)
  const [altaRepuesto, setAltaRepuesto] = useState(false)

  const lineas = Form.useWatch('detalles', formulario) ?? []
  const tipoDescuento = (Form.useWatch('tipoDescuento', formulario) as TipoDescuento | undefined) ?? TIPO_DESCUENTO.ninguno
  const valorDescuento = Form.useWatch('valorDescuento', formulario) as number | null | undefined
  const productoDe = (productoId?: string) => (productos.data ?? []).find((item) => item.id === productoId)
  // En soles y con IGV si el repuesto lo incluye: así se escribe el precio de la línea.
  const precioDeLista = (productoId?: string) => precioListaSoles(productoDe(productoId)) ?? undefined
  const porcentajeIgv = empresa.data?.porcentajeIgv ?? 18

  // Solo informativo: el precio de verdad, el IGV y el descuento final los calcula el backend.
  const brutos = lineas.reduce(
    (acc, linea) => {
      const producto = productoDe(linea?.productoId)
      const precio = linea?.precioUnitario ?? precioDeLista(linea?.productoId) ?? 0
      const parte = descomponerLineaGravada(precio, linea?.cantidad ?? 0, Boolean(producto?.precioIncluyeIgv), porcentajeIgv)
      return { base: acc.base + parte.base, igv: acc.igv + parte.igv }
    },
    { base: 0, igv: 0 },
  )
  const vistaPrevia = calcularVistaPreviaDescuento({
    baseGravadaBruta: brutos.base,
    igvBruto: brutos.igv,
    subtotalExonerado: 0,
    subtotalInafecto: 0,
    subtotalGratuito: 0,
    porcentajeIgv,
    tipo: puedeAplicarDescuentos ? tipoDescuento : TIPO_DESCUENTO.ninguno,
    valor: valorDescuento,
  })
  const lineasFueraDeLista = lineas.filter((linea) =>
    precioDistintoAlDeLista(linea?.precioUnitario, precioDeLista(linea?.productoId)),
  ).length

  const cerrar = () => {
    crear.reset()
    onCerrar()
  }

  const enviar = (campos: Campos) => {
    const tipo = puedeAplicarDescuentos ? (campos.tipoDescuento ?? TIPO_DESCUENTO.ninguno) : TIPO_DESCUENTO.ninguno
    const conDescuento = tipo !== TIPO_DESCUENTO.ninguno
    crear.mutate(
      {
        clienteId: campos.clienteId,
        ordenServicioId: null,
        esCotizacion: campos.esCotizacion,
        detalles: campos.detalles.map((linea) => {
          const motos = esMoto(productoDe(linea.productoId)) ? (linea.unidadesInventarioIds ?? []) : []
          return {
            productoId: linea.productoId!,
            // Una moto se vende por serie: la cantidad es la de motos elegidas.
            cantidad: motos.length > 0 ? motos.length : (linea.cantidad ?? 1),
            // Sin precio, o con el de lista, el backend usa el de lista y no pide aprobación.
            precioUnitario: linea.precioUnitario ?? null,
            unidadesInventarioIds: motos.length > 0 ? motos : null,
          }
        }),
        ...(conDescuento
          ? {
              tipoDescuento: tipo,
              valorDescuento: campos.valorDescuento ?? null,
              motivoDescuento: campos.motivoDescuento?.trim() || null,
            }
          : {}),
      },
      {
        onSuccess: (venta) => {
          cerrar()
          onCreada?.(venta)
        },
      },
    )
  }

  return (
    <Modal
      title="Nueva venta o cotización"
      open={abierto}
      onCancel={cerrar}
      onOk={() => formulario.submit()}
      okText="Guardar"
      cancelText="Cancelar"
      confirmLoading={crear.isPending}
      width={720}
      destroyOnHidden
    >
      <AvisoError error={crear.error} />
      <Form<Campos>
        form={formulario}
        layout="vertical"
        requiredMark={false}
        onFinish={enviar}
        initialValues={{ esCotizacion: true, detalles: [{}], tipoDescuento: TIPO_DESCUENTO.ninguno }}
      >
        <CampoCliente />

        <Form.Item label="Tipo" name="esCotizacion">
          <Radio.Group
            options={[
              { value: true, label: 'Cotización' },
              { value: false, label: 'Venta directa' },
            ]}
            optionType="button"
          />
        </Form.Item>
        <p className="texto-secundario">
          La cotización no toca el stock. La venta directa lo descuenta al guardarse, igual que al confirmar una
          cotización.
        </p>

        <Form.List name="detalles">
          {(campos, { add, remove }) => (
            <>
              {campos.map((campo) => (
                <Space key={campo.key} align="baseline" className="linea-detalle" style={{ display: 'flex', marginBottom: 8 }}>
                  <Form.Item
                    name={[campo.name, 'productoId']}
                    rules={[{ required: true, message: 'Elige el producto' }]}
                    style={{ width: 360, marginBottom: 0 }}
                  >
                    <Select
                      showSearch={{ optionFilterProp: 'label' }}
                      loading={productos.isPending}
                      placeholder="Producto"
                      onChange={(productoId: string) => {
                        formulario.setFieldValue(['detalles', campo.name, 'precioUnitario'], precioDeLista(productoId))
                        formulario.setFieldValue(['detalles', campo.name, 'unidadesInventarioIds'], [])
                      }}
                      options={(productos.data ?? []).map((producto) => ({
                        value: producto.id,
                        label: `${producto.codigo} · ${producto.nombre} · ${textoPrecioLista(producto)} · stock ${producto.stockActual}`,
                      }))}
                    />
                  </Form.Item>
                  {esMoto(productoDe(lineas[campo.name]?.productoId)) && (
                    <Form.Item
                      name={[campo.name, 'unidadesInventarioIds']}
                      rules={[{ required: true, type: 'array', min: 1, message: 'Elige la moto por su serie' }]}
                      style={{ marginBottom: 0 }}
                    >
                      <SelectorMotos
                        productoId={lineas[campo.name]?.productoId}
                        onChange={(ids) => formulario.setFieldValue(['detalles', campo.name, 'cantidad'], Math.max(ids.length, 1))}
                      />
                    </Form.Item>
                  )}
                  <Form.Item
                    name={[campo.name, 'cantidad']}
                    initialValue={1}
                    rules={[{ required: true, message: 'Cantidad' }]}
                    hidden={esMoto(productoDe(lineas[campo.name]?.productoId))}
                    style={{ marginBottom: 0 }}
                  >
                    <InputNumber min={1} placeholder="Cant." />
                  </Form.Item>
                  <Form.Item name={[campo.name, 'precioUnitario']} style={{ marginBottom: 0 }}>
                    <InputNumber min={0} step={0.5} placeholder="Precio" prefix="S/" style={{ width: 130 }} />
                  </Form.Item>
                  {campos.length > 1 && (
                    <Button type="text" icon={<DeleteOutlined />} onClick={() => remove(campo.name)} />
                  )}
                </Space>
              ))}
              <Button type="dashed" onClick={() => add()} icon={<PlusOutlined />} block>
                Agregar producto
              </Button>
              {puedeRegistrarRepuesto && (
                <Button type="link" size="small" style={{ paddingInline: 0, marginTop: 4 }} onClick={() => setAltaRepuesto(true)}>
                  ¿No está en el catálogo? Registrar repuesto
                </Button>
              )}
            </>
          )}
        </Form.List>

        {lineasFueraDeLista > 0 && (
          <p className="aviso-precio" style={{ marginTop: 16 }}>
            {lineasFueraDeLista === 1 ? 'Una línea tiene' : `${lineasFueraDeLista} líneas tienen`} un precio distinto al
            de lista: la venta queda pendiente hasta que Gerencia lo apruebe.
          </p>
        )}

        {puedeAplicarDescuentos && (
          <CamposDescuentoGlobal formulario={formulario} vistaPrevia={vistaPrevia} deshabilitado={crear.isPending} />
        )}

        <div className="totales" style={{ marginTop: 16 }}>
          {puedeAplicarDescuentos && vistaPrevia.tieneDescuento ? (
            <>
              <div>
                <div className="etiqueta">Subtotal bruto</div>
                <div className="valor">{soles(vistaPrevia.subtotalBruto)}</div>
              </div>
              <div>
                <div className="etiqueta">Descuento</div>
                <div className="valor">− {soles(vistaPrevia.montoDescuento)}</div>
              </div>
              <div>
                <div className="etiqueta">Total estimado, con IGV</div>
                <div className="valor total">{soles(vistaPrevia.totalNeto)}</div>
              </div>
            </>
          ) : (
            <div>
              <div className="etiqueta">Total estimado, con IGV</div>
              <div className="valor total">{soles(vistaPrevia.subtotalBruto)}</div>
            </div>
          )}
        </div>
      </Form>

      <ModalAltaRapidaRepuesto
        abierto={altaRepuesto}
        onCerrar={() => setAltaRepuesto(false)}
        onRegistrado={(repuesto) => {
          setAltaRepuesto(false)
          // Ocupa la primera línea vacía o agrega una nueva con el repuesto registrado.
          const actuales: Linea[] = formulario.getFieldValue('detalles') ?? []
          const vacia = actuales.findIndex((linea) => !linea?.productoId)
          const nueva = { productoId: repuesto.id, cantidad: 1, precioUnitario: precioListaSoles(repuesto) ?? undefined }
          formulario.setFieldValue(
            'detalles',
            vacia === -1 ? [...actuales, nueva] : actuales.map((linea, indice) => (indice === vacia ? nueva : linea)),
          )
        }}
      />
    </Modal>
  )
}

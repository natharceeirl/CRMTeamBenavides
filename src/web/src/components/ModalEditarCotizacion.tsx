import { Form, InputNumber, Modal, Table, type TableProps } from 'antd'
import { useConfiguracionEmpresa } from '../api/configuracion'
import { useProductos } from '../api/inventario'
import { ESTADO_VENTA, TIPO_DESCUENTO, useActualizarVenta } from '../api/ventas'
import { GERENCIA } from '../api/ordenes'
import {
  esAfectacionGratuita,
  TIPO_AFECTACION_IGV,
  type DetalleVentaResponse,
  type TipoDescuento,
  type VentaDetalleResponse,
} from '../api/tipos'
import { PERMISOS } from '../auth/acceso'
import { useSesion } from '../auth/sesion'
import { AvisoError } from './AvisoError'
import { CamposDescuentoGlobal, type CamposDescuento } from './CamposDescuentoGlobal'
import { precioDistintoAlDeLista } from './AvisoPrecioGerencia'
import { calcularVistaPreviaDescuento, descomponerLineaGravada, redondear2 } from '../utils/descuentos'
import { soles } from '../utils/formato'
import { precioDeLinea, precioListaSoles } from '../utils/precios'

type Linea = {
  detalleId: string
  productoId: string
  cantidad: number
  precioUnitario: number
  /** Las motos elegidas de la línea: se conservan, la cantidad es la de motos. */
  unidadesInventarioIds?: string[] | null
}
type Campos = CamposDescuento & {
  lineas: Linea[]
}

/**
 * Se editan las ventas de mostrador (todas sus líneas son productos) sin pagos ni
 * comprobante: una cotización, o una venta confirmada cuyo precio sigue esperando
 * a Gerencia o fue rechazado.
 */
export const esVentaEditable = (venta: VentaDetalleResponse) => {
  const lineasDeMostrador = venta.detalles.length > 0 && venta.detalles.every((detalle) => detalle.productoId)
  const sinCobroNiComprobante = (venta.pagos ?? []).length === 0 && !venta.comprobante
  const aprobacion = venta.estadoAprobacionGerenciaId ?? GERENCIA.noAplica
  const confirmadaPorCorregir =
    venta.estadoId === ESTADO_VENTA.confirmada &&
    (aprobacion === GERENCIA.pendiente || aprobacion === GERENCIA.rechazado)
  return (
    lineasDeMostrador && sinCobroNiComprobante && (venta.estadoId === ESTADO_VENTA.cotizacion || confirmadaPorCorregir)
  )
}

/**
 * Corrige cantidades y precios de una cotización o de una venta confirmada con el
 * precio por corregir. El backend reemplaza todas las líneas, así que se envían
 * todas, cambien o no; en una venta confirmada también ajusta el stock.
 */
export function ModalEditarCotizacion({
  venta,
  onCerrar,
}: Readonly<{ venta: VentaDetalleResponse; onCerrar: () => void }>) {
  const [formulario] = Form.useForm<Campos>()
  const productos = useProductos()
  const empresa = useConfiguracionEmpresa()
  const actualizar = useActualizarVenta()
  const { tienePermiso } = useSesion()
  const puedeAplicarDescuentos = tienePermiso(PERMISOS.descuentosAplicar)
  const lineas = Form.useWatch('lineas', formulario) ?? []
  const tipoDescuento = (Form.useWatch('tipoDescuento', formulario) as TipoDescuento | undefined) ?? TIPO_DESCUENTO.ninguno
  const valorDescuento = Form.useWatch('valorDescuento', formulario) as number | null | undefined
  const porcentajeIgv = venta.porcentajeIgvDescuento ?? empresa.data?.porcentajeIgv ?? 18

  const productoDe = (productoId: string) => (productos.data ?? []).find((producto) => producto.id === productoId)
  // En soles y con IGV si el repuesto lo incluye: así se escribe el precio de la línea.
  const precioDeLista = (productoId: string) => precioListaSoles(productoDe(productoId)) ?? undefined
  const fueraDeLista = lineas.filter((linea) =>
    precioDistintoAlDeLista(linea?.precioUnitario, precioDeLista(linea?.productoId)),
  ).length

  const brutos = venta.detalles.reduce(
    (acc, detalle, indice) => {
      const editada = lineas[indice]
      const cantidad = editada?.cantidad ?? detalle.cantidad
      const precio = editada?.precioUnitario ?? precioDeLinea(detalle)
      const afectacion = detalle.tipoAfectacionIgv
      if (esAfectacionGratuita(afectacion)) {
        return { ...acc, gratuito: acc.gratuito + redondear2(detalle.valorReferencial) }
      }
      if (afectacion === TIPO_AFECTACION_IGV.exonerado) {
        return { ...acc, exonerado: acc.exonerado + redondear2(precio * cantidad) }
      }
      if (afectacion === TIPO_AFECTACION_IGV.inafecto) {
        return { ...acc, inafecto: acc.inafecto + redondear2(precio * cantidad) }
      }
      const incluyeIgv = productoDe(detalle.productoId ?? '')?.precioIncluyeIgv ?? detalle.precioUnitarioConIgv != null
      const parte = descomponerLineaGravada(precio, cantidad, incluyeIgv, detalle.porcentajeIgvAplicado || porcentajeIgv)
      return { ...acc, base: acc.base + parte.base, igv: acc.igv + parte.igv }
    },
    { base: 0, igv: 0, exonerado: 0, inafecto: 0, gratuito: 0 },
  )
  const vistaPrevia = calcularVistaPreviaDescuento({
    baseGravadaBruta: brutos.base,
    igvBruto: brutos.igv,
    subtotalExonerado: brutos.exonerado,
    subtotalInafecto: brutos.inafecto,
    subtotalGratuito: brutos.gratuito,
    porcentajeIgv,
    tipo: puedeAplicarDescuentos ? tipoDescuento : TIPO_DESCUENTO.ninguno,
    valor: valorDescuento,
  })

  const cerrar = () => {
    actualizar.reset()
    onCerrar()
  }

  const enviar = (campos: Campos) => {
    const camposDescuento = puedeAplicarDescuentos
      ? (() => {
          const tipo = campos.tipoDescuento ?? TIPO_DESCUENTO.ninguno
          return tipo === TIPO_DESCUENTO.ninguno
            ? { tipoDescuento: TIPO_DESCUENTO.ninguno, valorDescuento: null, motivoDescuento: null }
            : {
                tipoDescuento: tipo,
                valorDescuento: campos.valorDescuento ?? null,
                motivoDescuento: campos.motivoDescuento?.trim() || null,
              }
        })()
      : {}

    actualizar.mutate(
      {
        id: venta.id,
        datos: {
          detalles: campos.lineas.map((linea) => ({
            productoId: linea.productoId,
            cantidad: linea.cantidad,
            precioUnitario: linea.precioUnitario,
            unidadesInventarioIds: linea.unidadesInventarioIds ?? null,
          })),
          observaciones: null,
          ...camposDescuento,
        },
      },
      { onSuccess: cerrar },
    )
  }

  const columnas: TableProps<DetalleVentaResponse & { indice: number }>['columns'] = [
    {
      title: 'Producto',
      key: 'producto',
      render: (_, detalle) => {
        const deLista = detalle.productoId ? precioDeLista(detalle.productoId) : undefined
        return (
          <>
            <div>{detalle.productoNombre}</div>
            {deLista != null && <div className="texto-secundario">De lista: {soles(deLista)}</div>}
          </>
        )
      },
    },
    {
      title: 'Cant.',
      key: 'cantidad',
      width: 110,
      render: (_, detalle) => (
        <Form.Item
          name={['lineas', detalle.indice, 'cantidad']}
          rules={[{ required: true, message: 'Cantidad' }]}
          style={{ marginBottom: 0 }}
        >
          <InputNumber
            min={1}
            precision={0}
            style={{ width: '100%' }}
            // La cantidad de una moto es la de series elegidas: se cambia eligiendo otras motos.
            disabled={(detalle.unidadesInventarioIds?.length ?? 0) > 0}
          />
        </Form.Item>
      ),
    },
    {
      title: 'P. unit.',
      key: 'precio',
      width: 160,
      render: (_, detalle) => (
        <Form.Item
          name={['lineas', detalle.indice, 'precioUnitario']}
          rules={[{ required: true, message: 'Precio' }]}
          style={{ marginBottom: 0 }}
        >
          <InputNumber min={0} step={0.5} prefix="S/" style={{ width: '100%' }} />
        </Form.Item>
      ),
    },
  ]

  const confirmada = venta.estadoId === ESTADO_VENTA.confirmada
  const operacion = confirmada ? 'venta' : 'cotización'

  return (
    <Modal
      title={confirmada ? 'Corregir la venta' : 'Editar cotización'}
      open
      onCancel={cerrar}
      onOk={() => formulario.submit()}
      okText="Guardar"
      cancelText="Cancelar"
      confirmLoading={actualizar.isPending}
      width={720}
      destroyOnHidden
    >
      <AvisoError error={actualizar.error} />
      <Form<Campos>
        form={formulario}
        layout="vertical"
        requiredMark={false}
        onFinish={enviar}
        initialValues={{
          lineas: venta.detalles.map((detalle) => ({
            detalleId: detalle.id,
            productoId: detalle.productoId ?? '',
            cantidad: detalle.cantidad,
            unidadesInventarioIds: detalle.unidadesInventarioIds,
            // Se edita en los términos en que se cobró: con IGV si la línea lo incluye.
            precioUnitario: precioDeLinea(detalle),
          })),
          tipoDescuento: (venta.tipoDescuentoId as TipoDescuento) ?? TIPO_DESCUENTO.ninguno,
          valorDescuento: venta.valorDescuento ?? null,
          motivoDescuento: venta.motivoDescuento ?? '',
        }}
      >
        <Table
          rowKey="id"
          columns={columnas}
          dataSource={venta.detalles.map((detalle, indice) => ({ ...detalle, indice }))}
          pagination={false}
        />
        {puedeAplicarDescuentos && (
          <CamposDescuentoGlobal formulario={formulario} vistaPrevia={vistaPrevia} deshabilitado={actualizar.isPending} />
        )}
      </Form>
      {!puedeAplicarDescuentos && venta.montoDescuento > 0 && (
        <p className="texto-secundario" style={{ marginTop: 16 }}>
          Esta {operacion} tiene un descuento global de {soles(venta.montoDescuento)} aplicado por Gerencia; al guardar
          se conservará y recalculará automáticamente.
        </p>
      )}
      {confirmada && (
        <p className="texto-secundario" style={{ marginTop: 16 }}>
          La venta ya descontó el stock: si cambias una cantidad, el stock se ajusta a la diferencia.
        </p>
      )}
      {fueraDeLista > 0 && (
        <p className="aviso-precio" style={{ marginTop: 16 }}>
          {fueraDeLista === 1 ? 'Una línea tiene' : `${fueraDeLista} líneas tienen`} un precio distinto al de lista: la{' '}
          {operacion} queda pendiente hasta que Gerencia lo apruebe. Con todos los precios de lista, queda libre.
        </p>
      )}
    </Modal>
  )
}

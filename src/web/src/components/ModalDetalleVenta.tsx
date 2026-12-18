import { Button, Form, Input, Modal, Popconfirm, Space, Table, Tag, Tooltip, type TableProps } from 'antd'
import { useState } from 'react'
import { useSesion } from '../auth/sesion'
import { PERMISOS } from '../auth/acceso'
import {
  ESTADO_VENTA,
  nombresEstadoVenta,
  puedeAnularComprobante,
  puedeEditarDescuento,
  puedeRegistrarComprobante,
  TIPO_DESCUENTO,
  useAnularComprobante,
  useActualizarDeclaracionVenta,
  useAplicarDescuentoVenta,
  useRegistrarComprobante,
  useVenta,
} from '../api/ventas'
import { tieneSaldo, useRegistrarPagoVenta } from '../api/pagos'
import { obtenerRepresentacionFiscal, rutaDescargaCdr, rutaDescargaXml, useComunicarBaja, useDescartarComprobante, useDistribucionComprobante, useEmitirComprobante } from '../api/facturacion'
import { GERENCIA, nombresGerencia } from '../api/ordenes'
import { useConfiguracionEmpresa } from '../api/configuracion'
import {
  esAfectacionGratuita,
  etiquetaAfectacion,
  nombresTipoItem,
  TIPO_AFECTACION_IGV,
  type DetalleVentaResponse,
  type RegistrarComprobanteRequest,
  type TipoDescuento,
  type VentaDetalleResponse,
} from '../api/tipos'
import { AvisoError } from './AvisoError'
import { CamposDescuentoGlobal, type CamposDescuento } from './CamposDescuentoGlobal'
import { EtiquetaEstado, type TonoEstado } from './EtiquetaEstado'
import { ModalEditarCotizacion, esVentaEditable } from './ModalEditarCotizacion'
import { ModalRegistrarPago } from './ModalRegistrarPago'
import { ModalNotaElectronica } from './ModalNotaElectronica'
import { ModalEnviarComprobante } from './ModalEnviarComprobante'
import { FormularioComprobante } from './FormularioComprobante'
import { EstadoSunatTag } from './EstadoSunatTag'
import { ResumenCobro } from './ResumenCobro'
import { colores } from '../theme/tokens'
import { brutosDesdeVenta, calcularVistaPreviaDescuento, etiquetaTipoDescuento } from '../utils/descuentos'
import { fechaDia, fechaHora, importe, referenciaOrden, soles } from '../utils/formato'
import { descargarArchivo } from '../utils/descarga'
import { dentroPlazoBaja, estadosAceptados, estadosConEmision } from '../utils/facturacion'
import { htmlComprobante } from '../utils/comprobante'
import { htmlComprobanteFiscal } from '../utils/comprobanteFiscal'
import { abrirDocumento } from '../utils/impresion'

type Props = {
  abierto: boolean
  ventaId?: string | null
  onCerrar: () => void
}

const esLineaExcluidaDeDescuento = (afectacion: number | null | undefined) =>
  afectacion === TIPO_AFECTACION_IGV.exonerado ||
  afectacion === TIPO_AFECTACION_IGV.inafecto ||
  esAfectacionGratuita(afectacion)

const columnasDeDetalles = (esMixtaConDescuento: boolean): TableProps<DetalleVentaResponse>['columns'] => [
  {
    title: 'Concepto',
    key: 'concepto',
    render: (_, detalle) => {
      const tipo = nombresTipoItem[detalle.tipoItem ?? 0] ?? detalle.tipoItemNombre
      const excluida = esLineaExcluidaDeDescuento(detalle.tipoAfectacionIgv)
      return (
        <>
          <div>{detalle.productoNombre}</div>
          <div className="texto-secundario">
            {[
              tipo,
              detalle.productoCodigo,
              etiquetaAfectacion(detalle.tipoAfectacionIgv),
              detalle.valorReferencial > 0 ? `vale ${soles(detalle.valorReferencial)}` : null,
            ]
              .filter(Boolean)
              .join(' · ')}
          </div>
          {esMixtaConDescuento && (
            <Tag
              style={{
                marginTop: 4,
                marginInlineEnd: 0,
                background: excluida ? 'transparent' : colores.acento100,
                color: excluida ? colores.textoSecundario : colores.acento700,
                borderColor: excluida ? colores.neutro300 : colores.acento200,
              }}
            >
              {excluida ? 'No afecto a descuento' : 'Afecto a descuento'}
            </Tag>
          )}
          {detalle.series && detalle.series.length > 0 && (
            <div className="texto-secundario">Serie {detalle.series.join(', ')}</div>
          )}
        </>
      )
    },
  },
  { title: 'Cant.', dataIndex: 'cantidad', align: 'right', className: 'num' },
  {
    title: 'P. unit.',
    dataIndex: 'precioUnitario',
    align: 'right',
    className: 'num',
    render: (precio: number) => importe(precio),
  },
  {
    title: 'IGV',
    dataIndex: 'montoIgv',
    align: 'right',
    className: 'num',
    render: (igv: number | undefined) => importe(igv ?? 0),
  },
  {
    title: 'Total',
    key: 'total',
    align: 'right',
    className: 'num',
    render: (_, detalle) => importe(detalle.total ?? detalle.subtotal),
  },
]

const tonoGerencia: Record<number, TonoEstado> = {
  [GERENCIA.pendiente]: 'alerta',
  [GERENCIA.aprobado]: 'hecho',
  [GERENCIA.rechazado]: 'suave',
}

function ModalDescuentoVenta({
  venta,
  porcentajeIgv,
  onCerrar,
}: Readonly<{ venta: VentaDetalleResponse; porcentajeIgv: number; onCerrar: () => void }>) {
  const [formulario] = Form.useForm<CamposDescuento>()
  const aplicar = useAplicarDescuentoVenta()
  const tipo = (Form.useWatch('tipoDescuento', formulario) as TipoDescuento | undefined) ?? TIPO_DESCUENTO.ninguno
  const valor = Form.useWatch('valorDescuento', formulario) as number | null | undefined
  const vistaPrevia = calcularVistaPreviaDescuento({ ...brutosDesdeVenta(venta, porcentajeIgv), tipo, valor })
  const editando = venta.montoDescuento > 0
  const retirando = editando && tipo === TIPO_DESCUENTO.ninguno

  const cerrar = () => {
    aplicar.reset()
    onCerrar()
  }

  const enviar = (campos: CamposDescuento) => {
    const elegido = campos.tipoDescuento ?? TIPO_DESCUENTO.ninguno
    aplicar.mutate(
      {
        id: venta.id,
        datos:
          elegido === TIPO_DESCUENTO.ninguno
            ? { tipoDescuento: TIPO_DESCUENTO.ninguno, valorDescuento: null, motivoDescuento: null }
            : {
                tipoDescuento: elegido,
                valorDescuento: campos.valorDescuento ?? null,
                motivoDescuento: campos.motivoDescuento?.trim() || null,
              },
      },
      { onSuccess: cerrar },
    )
  }

  return (
    <Modal
      title={editando ? 'Editar descuento global' : 'Aplicar descuento global'}
      open
      onCancel={cerrar}
      onOk={() => formulario.submit()}
      okText={retirando ? 'Retirar descuento' : 'Guardar descuento'}
      cancelText="Cancelar"
      confirmLoading={aplicar.isPending}
      width={680}
      destroyOnHidden
    >
      <AvisoError error={aplicar.error} />
      <Form<CamposDescuento>
        form={formulario}
        layout="vertical"
        requiredMark={false}
        onFinish={enviar}
        initialValues={{
          tipoDescuento: editando
            ? ((venta.tipoDescuentoId as TipoDescuento) ?? TIPO_DESCUENTO.montoFijo)
            : TIPO_DESCUENTO.montoFijo,
          valorDescuento: editando ? (venta.valorDescuento ?? null) : null,
          motivoDescuento: editando ? (venta.motivoDescuento ?? '') : '',
        }}
      >
        <CamposDescuentoGlobal formulario={formulario} vistaPrevia={vistaPrevia} deshabilitado={aplicar.isPending} />
      </Form>
      {venta.totalPagado > 0 && (
        <p className="texto-secundario" style={{ marginTop: 12 }}>
          Pagos registrados: {soles(venta.totalPagado)}. El total neto no puede quedar por debajo de lo ya pagado.
        </p>
      )}
    </Modal>
  )
}

export function ModalDetalleVenta({ abierto, ventaId, onCerrar }: Readonly<Props>) {
  const { tienePermiso } = useSesion()
  const puedeRegistrar = tienePermiso(PERMISOS.ventasCrear)
  const puedeAnular = tienePermiso(PERMISOS.ventasAnular)
  const puedeDeclarar = tienePermiso(PERMISOS.ventasDeclarar)
  const puedeAplicarDescuentos = tienePermiso(PERMISOS.descuentosAplicar)
  const puedeEmitir = tienePermiso(PERMISOS.configuracionEditar)
  const puedeDistribuir = puedeEmitir || tienePermiso(PERMISOS.ventasVer) || tienePermiso(PERMISOS.cajaConsultar)
  const [mostrarForm, setMostrarForm] = useState(false)
  const [modalPago, setModalPago] = useState(false)
  const [editandoCotizacion, setEditandoCotizacion] = useState(false)
  const [modalDescuento, setModalDescuento] = useState(false)
  const [modalNota, setModalNota] = useState(false)
  const [modalBaja, setModalBaja] = useState(false)
  const [modalCorreo, setModalCorreo] = useState(false)
  const [errorImpresion, setErrorImpresion] = useState<unknown>(null)
  const [errorDescarga, setErrorDescarga] = useState<unknown>(null)
  const [formularioBaja] = Form.useForm<{ motivo: string }>()
  const venta = useVenta(abierto ? (ventaId ?? undefined) : undefined)
  const empresa = useConfiguracionEmpresa()
  const registrar = useRegistrarComprobante()
  const emitir = useEmitirComprobante()
  const baja = useComunicarBaja()
  const anular = useAnularComprobante()
  const descartar = useDescartarComprobante()
  const pagar = useRegistrarPagoVenta()
  const actualizarDeclaracion = useActualizarDeclaracionVenta()
  const datos = venta.data
  const estadoDistribucion = datos?.comprobante?.estadoSunat
  const distribucion = useDistribucionComprobante(abierto && puedeDistribuir && estadoDistribucion && estadoDistribucion !== 'NoEnviado'
    ? datos?.id : undefined)
  const numeroOrden = datos?.numeroOrdenServicio ?? null

  const handleCerrar = () => {
    setMostrarForm(false)
    setEditandoCotizacion(false)
    setModalDescuento(false)
    setModalNota(false)
    setModalBaja(false)
    setModalCorreo(false)
    setErrorImpresion(null)
    setErrorDescarga(null)
    if (modalBaja) formularioBaja.resetFields()
    registrar.reset()
    emitir.reset()
    baja.reset()
    anular.reset()
    descartar.reset()
    pagar.reset()
    onCerrar()
  }

  const handleRegistrar = async (valores: RegistrarComprobanteRequest) => {
    if (!ventaId) return
    await registrar.mutateAsync({
      ventaId,
      datos: valores,
    })
    setMostrarForm(false)
  }

  const descargar = (formato: 'xml' | 'cdr', esAdministrativo = false) => {
    const comprobante = datos?.comprobante
    if (!comprobante) return
    setErrorDescarga(null)
    const ruta = formato === 'xml' ? rutaDescargaXml(comprobante.id) : rutaDescargaCdr(comprobante.id)
    const nombre = `${esAdministrativo ? 'CDR-lote-' : ''}${comprobante.serie}-${comprobante.numero}.${formato === 'xml' ? 'xml' : 'zip'}`
    descargarArchivo(ruta, nombre).catch(setErrorDescarga)
  }

  const cerrarBaja = () => {
    setModalBaja(false)
    formularioBaja.resetFields()
    baja.reset()
  }
  const enviarBaja = ({ motivo }: { motivo: string }) => {
    if (!datos?.comprobante) return
    baja.mutate({ id: datos.comprobante.id, motivo: motivo.trim() }, { onSuccess: cerrarBaja })
  }

  const handleAnular = async () => {
    if (!ventaId) return
    await anular.mutateAsync(ventaId)
  }

  const handleImprimir = () => {
    if (!datos) return
    setErrorImpresion(null)
    abrirDocumento(async () => {
      const fiscal = await obtenerRepresentacionFiscal(datos.id)
      return fiscal ? htmlComprobanteFiscal(fiscal) : htmlComprobante(datos, empresa.data, numeroOrden)
    }).catch(setErrorImpresion)
  }

  const confirmada = datos?.estadoId === ESTADO_VENTA.confirmada
  const puedeCobrar = Boolean(datos) && confirmada && puedeRegistrar && tieneSaldo(datos!)
  const aprobacion = datos?.estadoAprobacionGerenciaId ?? GERENCIA.noAplica
  // Con un precio pendiente o rechazado, el backend no deja confirmar ni registrar el comprobante.
  const bloqueadaPorPrecio = aprobacion === GERENCIA.pendiente || aprobacion === GERENCIA.rechazado
  const puedeEditarCotizacion = Boolean(datos) && puedeRegistrar && esVentaEditable(datos!)
  const puedeGestionarDescuento =
    Boolean(datos) && puedeAplicarDescuentos && puedeEditarDescuento(datos!.estadoId, Boolean(datos!.comprobante))
  const tieneDescuento = Boolean(datos && datos.montoDescuento > 0)
  const esMixta = Boolean(
    datos && (datos.subtotalExonerado > 0 || datos.subtotalInafecto > 0 || datos.subtotalGratuito > 0),
  )
  const columnas = columnasDeDetalles(tieneDescuento && esMixta)
  const estadoSunat = datos?.comprobante?.estadoSunat
  const aceptadoSunat = estadosAceptados.includes(estadoSunat ?? '')

  return (
    <Modal
      title={ventaId ? `Venta ${referenciaOrden(ventaId)}` : 'Venta'}
      open={abierto}
      onCancel={handleCerrar}
      onOk={handleCerrar}
      okText="Cerrar"
      cancelButtonProps={{ style: { display: 'none' } }}
      width={820}
      destroyOnHidden
    >
      <AvisoError error={venta.error ?? anular.error ?? descartar.error ?? emitir.error ?? errorImpresion ?? errorDescarga ?? distribucion.error} />
      {datos && (
        <>
          <table className="tabla-simple">
            <tbody>
              <tr>
                <td>Cliente</td>
                <td>{datos.clienteNombre}</td>
              </tr>
              <tr>
                <td>Documento</td>
                <td>{datos.clienteDocumento ?? '—'}</td>
              </tr>
              <tr>
                <td>Teléfono</td>
                <td>{datos.clienteTelefono ?? '—'}</td>
              </tr>
              <tr>
                <td>Fecha</td>
                <td>{fechaHora(datos.fecha)}</td>
              </tr>
              <tr>
                <td>Estado</td>
                <td>{nombresEstadoVenta[datos.estadoId] ?? datos.estado}</td>
              </tr>
              {aprobacion !== GERENCIA.noAplica && (
                <tr>
                  <td>Precio</td>
                  <td>
                    <EtiquetaEstado tono={tonoGerencia[aprobacion] ?? 'neutro'}>
                      {aprobacion === GERENCIA.pendiente
                        ? 'Esperando a Gerencia'
                        : `${nombresGerencia[aprobacion]} por Gerencia`}
                    </EtiquetaEstado>
                  </td>
                </tr>
              )}
              <tr>
                <td>Orden de servicio</td>
                <td>{datos.ordenServicioId ? (numeroOrden ?? referenciaOrden(datos.ordenServicioId)) : '—'}</td>
              </tr>
              {tieneDescuento && (
                <tr>
                  <td>Descuento global</td>
                  <td>
                    <Space wrap style={{ justifyContent: 'flex-end' }}>
                      <strong>− {soles(datos.montoDescuento)}</strong>
                      {etiquetaTipoDescuento(datos.tipoDescuentoId, datos.valorDescuento) && (
                        <Tag style={{ marginInlineEnd: 0 }}>
                          {etiquetaTipoDescuento(datos.tipoDescuentoId, datos.valorDescuento)}
                        </Tag>
                      )}
                      {datos.codigoDescuentoSunat && (
                        <Tag style={{ marginInlineEnd: 0 }}>SUNAT cód. {datos.codigoDescuentoSunat}</Tag>
                      )}
                    </Space>
                    <div className="texto-secundario">
                      Base − {soles(datos.montoDescuentoBase)} · IGV − {soles(datos.montoDescuentoIgv)}
                    </div>
                    {datos.motivoDescuento && <div className="texto-secundario">Motivo: {datos.motivoDescuento}</div>}
                    {(datos.descuentoAplicadoPorNombre || datos.fechaDescuento) && (
                      <div className="texto-secundario">
                        {[
                          datos.descuentoAplicadoPorNombre ? `Por ${datos.descuentoAplicadoPorNombre}` : null,
                          datos.fechaDescuento ? fechaHora(datos.fechaDescuento) : null,
                        ]
                          .filter(Boolean)
                          .join(' · ')}
                      </div>
                    )}
                  </td>
                </tr>
              )}
              <tr>
                <td>Declaración</td>
                <td>
                  <Space>
                    <Tag color={datos.declarada ? 'green' : 'default'}>
                      {datos.declarada ? 'Declarada' : 'No declarada'}
                    </Tag>
                    {puedeDeclarar && (
                      <Popconfirm
                        title={datos.declarada ? 'Cambiar a no declarada' : 'Marcar como declarada'}
                        description={
                          datos.declarada
                            ? '¿Deseas marcar esta venta como no declarada?'
                            : '¿Deseas marcar esta venta como declarada?'
                        }
                        okText="Confirmar"
                        cancelText="Cancelar"
                        onConfirm={() =>
                          actualizarDeclaracion.mutate({ id: datos.id, declarada: !datos.declarada })
                        }
                      >
                        <Button size="small" type="link">
                          {datos.declarada ? 'Cambiar a no declarada' : 'Marcar como declarada'}
                        </Button>
                      </Popconfirm>
                    )}
                  </Space>
                </td>
              </tr>
            </tbody>
          </table>

          <Table
            rowKey="id"
            columns={columnas}
            dataSource={datos.detalles}
            pagination={false}
            loading={venta.isPending}
            style={{ marginTop: 16 }}
          />
          {(puedeEditarCotizacion || puedeGestionarDescuento) && (
            <div style={{ marginTop: 12, display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
              {puedeEditarCotizacion && (
                <Button onClick={() => setEditandoCotizacion(true)}>Editar cantidades y precios</Button>
              )}
              {puedeGestionarDescuento && (
                <Button onClick={() => setModalDescuento(true)}>
                  {tieneDescuento ? 'Editar descuento' : 'Aplicar descuento'}
                </Button>
              )}
              {puedeEditarCotizacion && aprobacion === GERENCIA.rechazado && (
                <span className="texto-secundario">
                  Gerencia rechazó el precio: corrígelo y se pide una aprobación nueva.
                </span>
              )}
            </div>
          )}
          {tieneDescuento && esMixta && (
            <p className="texto-secundario" style={{ marginTop: 12, marginBottom: 0 }}>
              El descuento global (SUNAT cód. 02) aplica únicamente sobre las operaciones gravadas; los ítems exonerados,
              inafectos y gratuitos conservan su importe original.
            </p>
          )}
          <div className="totales">
            {tieneDescuento && (
              <>
                <div>
                  <div className="etiqueta">Subtotal bruto</div>
                  <div className="valor">{soles(datos.subtotalBruto)}</div>
                </div>
                <div>
                  <div className="etiqueta">Descuento</div>
                  <div className="valor">− {soles(datos.montoDescuento)}</div>
                </div>
              </>
            )}
            <div>
              <div className="etiqueta">Op. gravadas</div>
              <div className="valor">{soles(datos.subtotalGravado)}</div>
            </div>
            {datos.subtotalExonerado > 0 && (
              <div>
                <div className="etiqueta">Exoneradas</div>
                <div className="valor">{soles(datos.subtotalExonerado)}</div>
              </div>
            )}
            {datos.subtotalInafecto > 0 && (
              <div>
                <div className="etiqueta">Inafectas</div>
                <div className="valor">{soles(datos.subtotalInafecto)}</div>
              </div>
            )}
            {datos.subtotalGratuito > 0 && (
              <div>
                <div className="etiqueta">Op. gratuitas</div>
                <div className="valor">{soles(datos.subtotalGratuito)}</div>
              </div>
            )}
            <div>
              <div className="etiqueta">IGV</div>
              <div className="valor">{soles(datos.montoIgv)}</div>
            </div>
            <div>
              <div className="etiqueta">Total</div>
              <div className="valor total">{soles(datos.total)}</div>
            </div>
          </div>

          {confirmada && (
            <section style={{ marginTop: 28 }}>
              <div className="seccion-titulo">
                <h2>Cobro</h2>
                {puedeCobrar && (
                  <div className="acciones">
                    <Button type="primary" onClick={() => setModalPago(true)}>
                      Registrar pago
                    </Button>
                  </div>
                )}
              </div>
              <ResumenCobro
                subtotalBruto={datos.subtotalBruto}
                montoDescuento={datos.montoDescuento}
                montoDescuentoBase={datos.montoDescuentoBase}
                montoDescuentoIgv={datos.montoDescuentoIgv}
                montoIgv={datos.montoIgv}
                total={datos.total}
                ajusteNotas={datos.ajusteNotas}
                totalPagado={datos.totalPagado}
                saldo={datos.saldo}
                estadoPago={datos.estadoPago}
                pagos={datos.pagos ?? []}
              />
            </section>
          )}

          <section style={{ marginTop: 28 }}>
            <div className="seccion-titulo">
              <h2>Comprobante</h2>
              <div className="acciones">
                {datos.comprobante && <Button onClick={handleImprimir}>Ver e imprimir</Button>}
                {!datos.comprobante &&
                  puedeRegistrar &&
                  !mostrarForm &&
                  !bloqueadaPorPrecio &&
                  puedeRegistrarComprobante(datos.estadoId, false) && (
                    <Button type="primary" onClick={() => setMostrarForm(true)}>
                      Registrar comprobante
                    </Button>
                  )}
              </div>
            </div>

            {datos.comprobante ? (
              <div style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
                <div>
                  <strong>{datos.comprobante.tipo}</strong>
                  {(datos.comprobante.serie || datos.comprobante.numero) && (
                    <span> {[datos.comprobante.serie, datos.comprobante.numero].filter(Boolean).join('-')}</span>
                  )}{' '}
                  <Tag
                    style={{
                      marginInlineEnd: 0,
                      background: puedeAnularComprobante(datos.comprobante.estado) ? colores.acento600 : 'transparent',
                      color: puedeAnularComprobante(datos.comprobante.estado) ? colores.blanco : colores.textoSecundario,
                      borderColor: puedeAnularComprobante(datos.comprobante.estado) ? colores.acento600 : colores.neutro300,
                    }}
                  >
                    {datos.comprobante.estado}
                  </Tag>
                  {estadoSunat && (
                    <Tooltip title={datos.comprobante.sunatDescripcion}>
                      <span style={{ marginInlineStart: 8 }}>Estado SUNAT: <EstadoSunatTag estado={estadoSunat} /></span>
                    </Tooltip>
                  )}
                  {datos.comprobante.metodoPagoPrincipal && (
                    <div className="texto-secundario">Pago: {datos.comprobante.metodoPagoPrincipal}</div>
                  )}
                  {datos.comprobante.montoDescuentoGlobal > 0 && (
                    <div className="texto-secundario">
                      Descuento global (cód. {datos.comprobante.codigoDescuentoSunat ?? '02'}): −{' '}
                      {soles(datos.comprobante.montoDescuentoGlobal)} · base {soles(datos.comprobante.montoDescuentoBase)} · IGV{' '}
                      {soles(datos.comprobante.montoDescuentoIgv)}
                    </div>
                  )}
                  {datos.comprobante.tieneDetraccion && (
                    <p className="texto-secundario">
                      Operación sujeta a detracción · {datos.comprobante.detraccionPorcentaje}% · {soles(datos.comprobante.detraccionMonto ?? 0)} · cuenta {datos.comprobante.detraccionCuentaBanco}
                    </p>
                  )}
                  {datos.comprobante.condicionPago === 'Credito' && Boolean(datos.comprobante.cuotas?.length) && (
                    <Table rowKey="numero" size="small" pagination={false} dataSource={datos.comprobante.cuotas ?? []}
                      columns={[
                        { title: 'N°', dataIndex: 'numero' },
                        { title: 'Monto', dataIndex: 'monto', render: (monto: number) => soles(monto) },
                        { title: 'Vencimiento', dataIndex: 'fechaVencimiento', render: (fecha: string) => fechaDia(fecha) },
                      ]} />
                  )}
                </div>
                <Space wrap>
                  {puedeEmitir && estadosConEmision.includes(estadoSunat ?? '') && (
                    <Button loading={emitir.isPending} onClick={() => emitir.mutate(datos.comprobante!.id)}>Emitir / Reintentar SUNAT</Button>
                  )}
                  {distribucion.data?.tieneXmlFirmado && (
                    <>
                      <Button type="link" onClick={() => descargar('xml')}>XML</Button>
                      <Button onClick={() => setModalCorreo(true)}>Enviar por correo</Button>
                    </>
                  )}
                  {distribucion.data?.tieneCdrIndividual && <Button type="link" onClick={() => descargar('cdr')}>CDR</Button>}
                  {puedeEmitir && distribucion.data?.tieneCdrAdministrativo && (
                    <Button type="link" onClick={() => descargar('cdr', true)}>CDR de lote (administración)</Button>
                  )}
                  {puedeAnular && aceptadoSunat && <Button onClick={() => setModalNota(true)}>Emitir nota</Button>}
                  {puedeAnular && aceptadoSunat && datos.comprobante.tipo === 'Factura' && dentroPlazoBaja(datos.comprobante.fechaCreacion) && (
                    <Button onClick={() => setModalBaja(true)}>Comunicación de baja</Button>
                  )}
                  {puedeAnular && estadoSunat === 'NoEnviado' && puedeAnularComprobante(datos.comprobante.estado) && (
                    <Popconfirm
                      title="¿Descartar comprobante?"
                      description="Se eliminará este comprobante que nunca se envió a SUNAT para poder registrar el correcto sobre la venta. Esta acción no se puede deshacer."
                      okText="Sí, descartar"
                      cancelText="Cancelar"
                      okButtonProps={{ danger: true, loading: descartar.isPending }}
                      onConfirm={() => descartar.mutate(datos.comprobante!.id)}
                    >
                      <Button danger type="link" loading={descartar.isPending}>Descartar</Button>
                    </Popconfirm>
                  )}
                  {puedeAnular && puedeAnularComprobante(datos.comprobante.estado) && (
                    <Popconfirm
                      title="¿Anular comprobante?"
                      description={aceptadoSunat
                        ? 'Anular emitirá automáticamente una Nota de Crédito (01) a SUNAT, repondrá el stock y revertirá los pagos registrados.'
                        : 'El comprobante quedará registrado administrativamente como Anulado.'}
                      onConfirm={handleAnular}
                      okText="Sí, anular"
                      cancelText="Cancelar"
                      okButtonProps={{ danger: true, loading: anular.isPending }}
                    >
                      <Button danger type="link" loading={anular.isPending}>
                        Anular comprobante
                      </Button>
                    </Popconfirm>
                  )}
                </Space>
              </div>
            ) : (
              !mostrarForm && (
                <p className="texto-secundario">
                  {confirmada && bloqueadaPorPrecio && 'El comprobante se registra cuando Gerencia apruebe el precio.'}
                  {confirmada && !bloqueadaPorPrecio && 'Sin comprobante registrado.'}
                  {!confirmada && 'Solo una venta confirmada lleva comprobante.'}
                </p>
              )
            )}

            {mostrarForm && puedeRegistrarComprobante(datos.estadoId, Boolean(datos.comprobante)) && (
              <div
                style={{
                  marginTop: 8,
                  padding: 16,
                  background: colores.neutro100,
                  border: `1px solid ${colores.neutro300}`,
                }}
              >
                <FormularioComprobante
                  venta={datos}
                  guardando={registrar.isPending}
                  error={registrar.error}
                  onRegistrar={handleRegistrar}
                  onCancelar={() => { setMostrarForm(false); registrar.reset() }}
                />
              </div>
            )}
          </section>

          {datos.comprobante && modalNota && (
            <ModalNotaElectronica comprobante={datos.comprobante} detalles={datos.detalles}
              abierto={modalNota} onCerrar={() => setModalNota(false)} />
          )}
          {modalCorreo && distribucion.data?.tieneXmlFirmado && (
            <ModalEnviarComprobante ventaId={datos.id} correoCliente={distribucion.data.correoCliente}
              tieneCdrIndividual={distribucion.data.tieneCdrIndividual} onCerrar={() => setModalCorreo(false)} />
          )}
          {modalBaja && (
            <Modal title="Comunicación de baja" open onCancel={cerrarBaja}
              onOk={() => formularioBaja.submit()} okText="Comunicar baja" cancelText="Cancelar"
              confirmLoading={baja.isPending} cancelButtonProps={{ disabled: baja.isPending }}
              closable={!baja.isPending} keyboard={!baja.isPending} mask={{ closable: !baja.isPending }} destroyOnHidden>
              <AvisoError error={baja.error} />
              <Form form={formularioBaja} layout="vertical" requiredMark={false} onFinish={enviarBaja} initialValues={{ motivo: '' }}>
                <Form.Item label="Motivo" name="motivo" rules={[{ required: true, whitespace: true, message: 'Ingresa el motivo de la baja.' }]}>
                  <Input.TextArea rows={3} disabled={baja.isPending} />
                </Form.Item>
              </Form>
            </Modal>
          )}

          {editandoCotizacion && (
            <ModalEditarCotizacion venta={datos} onCerrar={() => setEditandoCotizacion(false)} />
          )}

          {modalDescuento && (
            <ModalDescuentoVenta
              venta={datos}
              porcentajeIgv={empresa.data?.porcentajeIgv ?? 18}
              onCerrar={() => setModalDescuento(false)}
            />
          )}

          <ModalRegistrarPago
            abierto={modalPago}
            titulo="Registrar pago de la venta"
            saldo={datos.saldo}
            esAnticipo={false}
            guardando={pagar.isPending}
            error={pagar.error}
            onRegistrar={(pago) => pagar.mutateAsync({ ventaId: datos.id, datos: pago })}
            onCerrar={() => {
              pagar.reset()
              setModalPago(false)
            }}
          />
        </>
      )}
    </Modal>
  )
}

import { Button, Form, Input, Modal, Popconfirm, Space, Table, Tag, Tooltip, type TableProps } from 'antd'
import { useState } from 'react'
import { useSesion } from '../auth/sesion'
import { PERMISOS } from '../auth/acceso'
import {
  ESTADO_VENTA,
  nombresEstadoVenta,
  puedeAnularComprobante,
  puedeRegistrarComprobante,
  useAnularComprobante,
  useActualizarDeclaracionVenta,
  useRegistrarComprobante,
  useVenta,
} from '../api/ventas'
import { tieneSaldo, useRegistrarPagoVenta } from '../api/pagos'
import { obtenerRepresentacionFiscal, rutaDescargaCdr, rutaDescargaXml, useComunicarBaja, useDescartarComprobante, useDistribucionComprobante, useEmitirComprobante } from '../api/facturacion'
import { GERENCIA, nombresGerencia } from '../api/ordenes'
import { useConfiguracionEmpresa } from '../api/configuracion'
import { etiquetaAfectacion, nombresTipoItem, type DetalleVentaResponse, type RegistrarComprobanteRequest } from '../api/tipos'
import { AvisoError } from './AvisoError'
import { EtiquetaEstado, type TonoEstado } from './EtiquetaEstado'
import { ModalEditarCotizacion, esVentaEditable } from './ModalEditarCotizacion'
import { ModalRegistrarPago } from './ModalRegistrarPago'
import { ModalNotaElectronica } from './ModalNotaElectronica'
import { ModalEnviarComprobante } from './ModalEnviarComprobante'
import { FormularioComprobante } from './FormularioComprobante'
import { EstadoSunatTag } from './EstadoSunatTag'
import { ResumenCobro } from './ResumenCobro'
import { colores } from '../theme/tokens'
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

const columnas: TableProps<DetalleVentaResponse>['columns'] = [
  {
    title: 'Concepto',
    key: 'concepto',
    render: (_, detalle) => {
      const tipo = nombresTipoItem[detalle.tipoItem ?? 0] ?? detalle.tipoItemNombre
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

export function ModalDetalleVenta({ abierto, ventaId, onCerrar }: Readonly<Props>) {
  const { tienePermiso } = useSesion()
  const puedeRegistrar = tienePermiso(PERMISOS.ventasCrear)
  const puedeAnular = tienePermiso(PERMISOS.ventasAnular)
  const puedeDeclarar = tienePermiso(PERMISOS.ventasDeclarar)
  const puedeEmitir = tienePermiso(PERMISOS.configuracionEditar)
  const puedeDistribuir = puedeEmitir || tienePermiso(PERMISOS.ventasVer) || tienePermiso(PERMISOS.cajaConsultar)
  const [mostrarForm, setMostrarForm] = useState(false)
  const [modalPago, setModalPago] = useState(false)
  const [editandoCotizacion, setEditandoCotizacion] = useState(false)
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
          {puedeEditarCotizacion && (
            <div style={{ marginTop: 12, display: 'flex', alignItems: 'center', gap: 12, flexWrap: 'wrap' }}>
              <Button onClick={() => setEditandoCotizacion(true)}>Editar cantidades y precios</Button>
              {aprobacion === GERENCIA.rechazado && (
                <span className="texto-secundario">
                  Gerencia rechazó el precio: corrígelo y se pide una aprobación nueva.
                </span>
              )}
            </div>
          )}
          <div className="totales">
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

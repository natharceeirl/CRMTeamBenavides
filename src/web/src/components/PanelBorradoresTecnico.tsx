import { useState } from 'react'
import { Button, Input, Modal, Popconfirm, Space, Table, Tag, Timeline, Tooltip } from 'antd'
import {
  ACCION_REVISION_BORRADOR,
  ESTADO_APLICACION_ITEM,
  ESTADO_BORRADOR,
  motivoBloqueoAplicarBorrador,
  nombresEstadoBorrador,
  tonoEstadoBorrador,
  useBorradoresOrden,
  useEliminarBorrador,
  useEnviarBorrador,
  useRevisarBorrador,
} from '../api/borradores'
import { esEstadoTerminal } from '../api/ordenes'
import type {
  AccionRevisionBorrador,
  BorradorTrabajoDetalleResponse,
  ItemBorradorTrabajoResponse,
  OrdenServicioDetalleResponse,
} from '../api/tipos'
import { useSesion } from '../auth/sesion'
import { PERMISOS } from '../auth/acceso'
import { fechaHora, soles } from '../utils/formato'
import { AvisoError } from './AvisoError'
import { EtiquetaEstado } from './EtiquetaEstado'
import { ModalBorradorTecnico } from './ModalBorradorTecnico'
import { ModalAplicarBorradorOrden } from './ModalAplicarBorradorOrden'

type Props = {
  orden: OrdenServicioDetalleResponse
}

/**
 * Apartado «Borradores y notas del técnico» dentro del detalle de la OS.
 * Visible para Técnicos (sus propios borradores) y Gerencia/Admin (todos los borradores).
 * Recepción no accede a este flujo.
 */
export function PanelBorradoresTecnico({ orden }: Readonly<Props>) {
  const sesion = useSesion()
  const puedeCrear = sesion.tienePermiso(PERMISOS.ordenesBorradoresCrear)
  const puedeVerTodos = sesion.tienePermiso(PERMISOS.ordenesBorradoresVerTodos)
  const puedeRevisar = sesion.tienePermiso(PERMISOS.ordenesBorradoresRevisar)
  const puedeAplicar = sesion.tienePermiso(PERMISOS.ordenesBorradoresAplicar)

  const habilitado = puedeCrear || puedeVerTodos
  const borradores = useBorradoresOrden(orden.id, habilitado)
  const eliminar = useEliminarBorrador()
  const enviar = useEnviarBorrador()
  const revisar = useRevisarBorrador()

  const [modalEditor, setModalEditor] = useState(false)
  const [borradorEnEdicion, setBorradorEnEdicion] = useState<BorradorTrabajoDetalleResponse | null>(null)
  const [historialAbierto, setHistorialAbierto] = useState<BorradorTrabajoDetalleResponse | null>(null)
  const [borradorParaAplicar, setBorradorParaAplicar] = useState<BorradorTrabajoDetalleResponse | null>(null)
  const [accionRevision, setAccionRevision] = useState<{
    borrador: BorradorTrabajoDetalleResponse
    accion: AccionRevisionBorrador
  } | null>(null)
  const [motivoRevision, setMotivoRevision] = useState('')

  if (!habilitado) return null

  const ordenCerrada = esEstadoTerminal(orden.estadoId)
  const motivoBloqueoAplicar = motivoBloqueoAplicarBorrador(orden.estadoId, Boolean(orden.ventaId))
  const lista = borradores.data ?? []

  const abrirNuevo = () => {
    setBorradorEnEdicion(null)
    setModalEditor(true)
  }

  const abrirEdicion = (borrador: BorradorTrabajoDetalleResponse) => {
    setBorradorEnEdicion(borrador)
    setModalEditor(true)
  }

  const confirmarRevision = async () => {
    if (!accionRevision) return
    try {
      await revisar.mutateAsync({
        borradorId: accionRevision.borrador.id,
        datos: {
          accion: accionRevision.accion,
          motivo: motivoRevision.trim() || null,
        },
      })
      setAccionRevision(null)
      setMotivoRevision('')
    } catch {
      // AvisoError muestra el error devuelto por la API.
    }
  }

  const requiereMotivo =
    accionRevision?.accion === ACCION_REVISION_BORRADOR.observar ||
    accionRevision?.accion === ACCION_REVISION_BORRADOR.rechazar

  return (
    <section style={{ marginTop: 36 }}>
      <div className="seccion-titulo">
        <div>
          <h2>Borradores y notas del técnico</h2>
          <p className="texto-secundario" style={{ margin: '4px 0 0' }}>
            Registra repuestos, materiales, trabajos, gastos y solicitudes de revisión de precio sin alterar importes ni
            inventario hasta que Gerencia/Admin los revise y pase a limpio.
          </p>
        </div>
        {puedeCrear && !ordenCerrada && (
          <div className="acciones">
            <Button type="primary" onClick={abrirNuevo}>
              Nuevo borrador
            </Button>
          </div>
        )}
      </div>

      <AvisoError error={borradores.error ?? eliminar.error ?? enviar.error ?? revisar.error} />

      {!borradores.isPending && lista.length === 0 && (
        <p className="texto-secundario">Todavía no hay borradores técnicos registrados en esta orden.</p>
      )}

      <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
        {lista.map((borrador) => {
          const esAutor = borrador.tecnicoAutorId === sesion.usuario?.id
          const puedeEditarEste =
            puedeCrear &&
            esAutor &&
            !ordenCerrada &&
            (borrador.estado === ESTADO_BORRADOR.borrador || borrador.estado === ESTADO_BORRADOR.observado)
          const puedeEliminarEste =
            puedeCrear && esAutor && !ordenCerrada && borrador.estado === ESTADO_BORRADOR.borrador
          const puedeRevisarEste = puedeRevisar && borrador.estado === ESTADO_BORRADOR.enviadoRevision
          const mostrarAplicarEste =
            puedeAplicar &&
            borrador.estado === ESTADO_BORRADOR.aprobado &&
            borrador.itemsPendientesAplicar > 0

          return (
            <div key={borrador.id} className="panel-formulario" style={{ padding: 16 }}>
              <div
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'flex-start',
                  gap: 12,
                  flexWrap: 'wrap',
                  marginBottom: 10,
                }}
              >
                <div>
                  <Space size={8} wrap>
                    <strong>
                      Borrador #{borrador.numeroSecuencia}
                      {borrador.titulo ? ` · ${borrador.titulo}` : ''}
                    </strong>
                    <EtiquetaEstado tono={tonoEstadoBorrador[borrador.estado] ?? 'neutro'}>
                      {nombresEstadoBorrador[borrador.estado] ?? borrador.estadoNombre}
                    </EtiquetaEstado>
                    {borrador.itemsConAlertaPrecio > 0 && (
                      <Tag color={borrador.itemsPrecioPendienteRevision > 0 ? 'orange' : 'blue'}>
                        {borrador.itemsConAlertaPrecio} alerta(s) de precio
                      </Tag>
                    )}
                    {borrador.estado === ESTADO_BORRADOR.aprobado && borrador.totalItems > 0 && (
                      <Tag color={borrador.itemsPendientesAplicar === 0 ? 'green' : 'default'}>
                        Aplicados: {borrador.itemsAplicados}/{borrador.totalItems}
                      </Tag>
                    )}
                  </Space>
                  <div className="texto-secundario" style={{ marginTop: 4 }}>
                    Técnico: {borrador.tecnicoAutorNombre} · Creado {fechaHora(borrador.fechaCreacion)}
                    {borrador.fechaEnvioRevision ? ` · Enviado ${fechaHora(borrador.fechaEnvioRevision)}` : ''}
                  </div>
                </div>

                <Space wrap size="small">
                  {puedeEditarEste && (
                    <Button size="small" onClick={() => abrirEdicion(borrador)}>
                      {borrador.estado === ESTADO_BORRADOR.observado ? 'Corregir' : 'Editar'}
                    </Button>
                  )}
                  {puedeEditarEste && (
                    <Popconfirm
                      title={
                        borrador.estado === ESTADO_BORRADOR.observado
                          ? '¿Reenviar borrador a Gerencia/Admin?'
                          : '¿Enviar borrador a revisión de Gerencia/Admin?'
                      }
                      description="Mientras esté en revisión no podrás editarlo."
                      okText="Enviar"
                      cancelText="Cancelar"
                      onConfirm={() => enviar.mutate({ ordenId: orden.id, borradorId: borrador.id })}
                    >
                      <Button size="small" type="primary" loading={enviar.isPending}>
                        {borrador.estado === ESTADO_BORRADOR.observado ? 'Reenviar a revisión' : 'Enviar a revisión'}
                      </Button>
                    </Popconfirm>
                  )}
                  {puedeEliminarEste && (
                    <Popconfirm
                      title="¿Eliminar este borrador?"
                      okText="Eliminar"
                      cancelText="Cancelar"
                      okButtonProps={{ danger: true }}
                      onConfirm={() => eliminar.mutate({ ordenId: orden.id, borradorId: borrador.id })}
                    >
                      <Button size="small" danger>
                        Eliminar
                      </Button>
                    </Popconfirm>
                  )}
                  {puedeRevisarEste && (
                    <>
                      <Button
                        size="small"
                        type="primary"
                        onClick={() => {
                          setMotivoRevision('')
                          setAccionRevision({ borrador, accion: ACCION_REVISION_BORRADOR.aprobar })
                        }}
                      >
                        Aprobar
                      </Button>
                      <Button
                        size="small"
                        onClick={() => {
                          setMotivoRevision('')
                          setAccionRevision({ borrador, accion: ACCION_REVISION_BORRADOR.observar })
                        }}
                      >
                        Observar
                      </Button>
                      <Button
                        size="small"
                        danger
                        onClick={() => {
                          setMotivoRevision('')
                          setAccionRevision({ borrador, accion: ACCION_REVISION_BORRADOR.rechazar })
                        }}
                      >
                        Rechazar
                      </Button>
                    </>
                  )}
                  {mostrarAplicarEste && (
                    <Tooltip title={motivoBloqueoAplicar}>
                      <Button
                        size="small"
                        type="primary"
                        disabled={Boolean(motivoBloqueoAplicar)}
                        onClick={() => setBorradorParaAplicar(borrador)}
                      >
                        Pasar a limpio en la OS
                      </Button>
                    </Tooltip>
                  )}
                  <Button size="small" type="link" onClick={() => setHistorialAbierto(borrador)}>
                    Historial ({borrador.historial.length})
                  </Button>
                </Space>
              </div>

              {borrador.observacionesTecnicas && (
                <p style={{ margin: '6px 0 10px' }}>
                  <strong>Observaciones:</strong> {borrador.observacionesTecnicas}
                </p>
              )}

              {borrador.motivoRevision && (
                <div
                  style={{
                    padding: '8px 12px',
                    marginBottom: 10,
                    borderLeft: '3px solid #d97706',
                    background: 'rgba(217, 119, 6, 0.06)',
                  }}
                >
                  <strong>
                    {borrador.estado === ESTADO_BORRADOR.observado
                      ? 'Observación de Gerencia/Admin:'
                      : borrador.estado === ESTADO_BORRADOR.rechazado
                        ? 'Motivo de rechazo:'
                        : 'Nota de aprobación:'}
                  </strong>{' '}
                  {borrador.motivoRevision}
                  {borrador.usuarioRevisorNombre && (
                    <span className="texto-secundario">
                      {' '}
                      · {borrador.usuarioRevisorNombre} ({fechaHora(borrador.fechaRevision)})
                    </span>
                  )}
                </div>
              )}

              {borrador.items.length > 0 && (
                <Table<ItemBorradorTrabajoResponse>
                  rowKey="id"
                  size="small"
                  pagination={false}
                  dataSource={borrador.items}
                  columns={[
                    {
                      title: 'Concepto',
                      key: 'descripcion',
                      render: (_, item) => (
                        <>
                          <div>{item.descripcion}</div>
                          <div className="texto-secundario">
                            {[item.tipoConceptoNombre, item.productoCodigo, item.observaciones]
                              .filter(Boolean)
                              .join(' · ')}
                          </div>
                        </>
                      ),
                    },
                    {
                      title: 'Cantidad',
                      key: 'cantidad',
                      align: 'right',
                      className: 'num',
                      render: (_, item) => `${item.cantidad} ${item.unidadMedida}`,
                    },
                    {
                      title: 'Revisión de precio',
                      key: 'precio',
                      render: (_, item) =>
                        item.requiereRevisionPrecio ? (
                          <div>
                            <Tag color={item.precioRevisado ? 'blue' : 'orange'}>
                              {item.precioRevisado ? 'Revisado' : 'Revisar precio'}
                            </Tag>
                            <div className="texto-secundario">
                              {item.precioActualReferencia != null ? `Actual: ${soles(item.precioActualReferencia)}` : ''}
                              {item.precioSugerido != null
                                ? `${item.precioActualReferencia != null ? ' → ' : ''}Sugerido: ${soles(item.precioSugerido)}`
                                : ''}
                            </div>
                            {item.motivoRevisionPrecio && (
                              <div className="texto-secundario">{item.motivoRevisionPrecio}</div>
                            )}
                          </div>
                        ) : (
                          <span className="texto-secundario">—</span>
                        ),
                    },
                    {
                      title: 'Estado OS',
                      key: 'aplicacion',
                      render: (_, item) =>
                        item.estadoAplicacion === ESTADO_APLICACION_ITEM.aplicadoAOrden ? (
                          <Tag color="green">Aplicado a OS</Tag>
                        ) : (
                          <span className="texto-secundario">Pendiente</span>
                        ),
                    },
                  ]}
                />
              )}
            </div>
          )
        })}
      </div>

      <ModalBorradorTecnico
        abierto={modalEditor}
        ordenId={orden.id}
        borrador={borradorEnEdicion}
        onCerrar={() => setModalEditor(false)}
      />

      <ModalAplicarBorradorOrden
        abierto={borradorParaAplicar !== null}
        borrador={borradorParaAplicar}
        onCerrar={() => setBorradorParaAplicar(null)}
      />

      <Modal
        title={
          accionRevision?.accion === ACCION_REVISION_BORRADOR.aprobar
            ? `Aprobar borrador #${accionRevision.borrador.numeroSecuencia}`
            : accionRevision?.accion === ACCION_REVISION_BORRADOR.observar
              ? `Observar borrador #${accionRevision.borrador.numeroSecuencia}`
              : `Rechazar borrador #${accionRevision?.borrador.numeroSecuencia ?? ''}`
        }
        open={accionRevision !== null}
        onCancel={() => setAccionRevision(null)}
        onOk={() => void confirmarRevision()}
        okText={
          accionRevision?.accion === ACCION_REVISION_BORRADOR.aprobar
            ? 'Aprobar'
            : accionRevision?.accion === ACCION_REVISION_BORRADOR.observar
              ? 'Observar y devolver'
              : 'Rechazar'
        }
        cancelText="Cancelar"
        okButtonProps={{
          danger: accionRevision?.accion === ACCION_REVISION_BORRADOR.rechazar,
          disabled: Boolean(requiereMotivo) && !motivoRevision.trim(),
        }}
        confirmLoading={revisar.isPending}
        destroyOnHidden
      >
        <AvisoError error={revisar.error} />
        {accionRevision?.accion === ACCION_REVISION_BORRADOR.aprobar && (
          <p className="texto-secundario" style={{ marginTop: 0 }}>
            Aprobar el borrador no modifica automáticamente la OS, el inventario ni los precios. Luego podrás pasar a
            limpio los conceptos seleccionados.
          </p>
        )}
        <Input.TextArea
          rows={3}
          maxLength={1000}
          value={motivoRevision}
          onChange={(e) => setMotivoRevision(e.target.value)}
          placeholder={requiereMotivo ? 'Motivo obligatorio' : 'Comentario opcional'}
        />
      </Modal>

      <Modal
        title={historialAbierto ? `Historial del borrador #${historialAbierto.numeroSecuencia}` : 'Historial'}
        open={historialAbierto !== null}
        onCancel={() => setHistorialAbierto(null)}
        footer={<Button onClick={() => setHistorialAbierto(null)}>Cerrar</Button>}
        destroyOnHidden
      >
        {historialAbierto && (
          <Timeline
            items={historialAbierto.historial.map((h) => ({
              key: h.id,
              content: (
                <div>
                  <strong>
                    {h.accion} ({h.estadoNuevoNombre})
                  </strong>
                  <div className="texto-secundario">
                    {fechaHora(h.fecha)} · {h.usuarioNombre ?? 'Sistema'}
                  </div>
                  {h.observaciones && <div>{h.observaciones}</div>}
                </div>
              ),
            }))}
          />
        )}
      </Modal>
    </section>
  )
}

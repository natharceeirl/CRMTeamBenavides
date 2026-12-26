import { useState } from 'react'
import { Button, Checkbox, Input, Modal, Select, Space, Table, Tag, Timeline, Tooltip, type TableProps } from 'antd'
import { SearchOutlined } from '@ant-design/icons'
import { Link } from 'react-router'
import {
  ACCION_REVISION_BORRADOR,
  ESTADO_APLICACION_ITEM,
  ESTADO_BORRADOR,
  motivoBloqueoAplicarBorrador,
  nombresEstadoBorrador,
  tonoEstadoBorrador,
  useBorradorDetalle,
  useBorradoresBandeja,
  useMarcarPrecioRevisado,
  useRevisarBorrador,
} from '../api/borradores'
import { useTecnicos } from '../api/usuarios'
import type {
  AccionRevisionBorrador,
  BorradorTrabajoDetalleResponse,
  BorradorTrabajoResumenResponse,
  EstadoBorradorTrabajo,
  ItemBorradorTrabajoResponse,
} from '../api/tipos'
import { useSesion } from '../auth/sesion'
import { PERMISOS } from '../auth/acceso'
import { fechaHora, soles } from '../utils/formato'
import { AvisoError } from './AvisoError'
import { EtiquetaEstado } from './EtiquetaEstado'
import { ModalAplicarBorradorOrden } from './ModalAplicarBorradorOrden'

const opcionesEstadoBorrador: { value: EstadoBorradorTrabajo; label: string }[] = [
  { value: ESTADO_BORRADOR.enviadoRevision, label: 'Enviado a revisión' },
  { value: ESTADO_BORRADOR.aprobado, label: 'Aprobado' },
  { value: ESTADO_BORRADOR.observado, label: 'Observado' },
  { value: ESTADO_BORRADOR.rechazado, label: 'Rechazado' },
  { value: ESTADO_BORRADOR.borrador, label: 'Borrador' },
]

/**
 * Panel exclusivo de Gerencia/Admin: «Revisión de borradores técnicos».
 * Permite filtrar borradores por estado, OS, técnico y alertas de precio,
 * revisar (aprobar, observar, rechazar), marcar alertas de precio revisadas
 * y ejecutar la acción independiente de pasar conceptos a limpio en la OS.
 */
export function PanelRevisionBorradores() {
  const sesion = useSesion()
  const puedeVerTodos = sesion.tienePermiso(PERMISOS.ordenesBorradoresVerTodos)
  const puedeRevisar = sesion.tienePermiso(PERMISOS.ordenesBorradoresRevisar)
  const puedeAplicar = sesion.tienePermiso(PERMISOS.ordenesBorradoresAplicar)
  const puedeEditarCatalogo = sesion.tieneAlgunPermiso([PERMISOS.inventarioEditar, PERMISOS.serviciosEditar])

  const [estado, setEstado] = useState<EstadoBorradorTrabajo | undefined>(ESTADO_BORRADOR.enviadoRevision)
  const [tecnicoId, setTecnicoId] = useState<string | undefined>()
  const [soloConAlertaPrecio, setSoloConAlertaPrecio] = useState(false)
  const [busqueda, setBusqueda] = useState('')

  const [borradorSeleccionadoId, setBorradorSeleccionadoId] = useState<string | null>(null)
  const [borradorParaAplicar, setBorradorParaAplicar] = useState<BorradorTrabajoDetalleResponse | null>(null)
  const [accionRevision, setAccionRevision] = useState<AccionRevisionBorrador | null>(null)
  const [motivoRevision, setMotivoRevision] = useState('')
  const [itemPrecioId, setItemPrecioId] = useState<string | null>(null)
  const [obsPrecio, setObsPrecio] = useState('')

  const tecnicos = useTecnicos(sesion.tienePermiso(PERMISOS.usuariosVer))
  const bandeja = useBorradoresBandeja(
    { estado, tecnicoId, soloConAlertaPrecio: soloConAlertaPrecio || undefined, busqueda },
    puedeVerTodos,
  )
  const detalle = useBorradorDetalle(borradorSeleccionadoId)
  const revisar = useRevisarBorrador()
  const marcarPrecio = useMarcarPrecioRevisado()

  if (!puedeVerTodos) return null

  const confirmarRevision = async () => {
    if (!borradorSeleccionadoId || accionRevision === null) return
    try {
      await revisar.mutateAsync({
        borradorId: borradorSeleccionadoId,
        datos: {
          accion: accionRevision,
          motivo: motivoRevision.trim() || null,
        },
      })
      setAccionRevision(null)
      setMotivoRevision('')
    } catch {
      // AvisoError muestra el error devuelto por la API.
    }
  }

  const confirmarPrecioRevisado = async () => {
    if (!borradorSeleccionadoId || !itemPrecioId) return
    try {
      await marcarPrecio.mutateAsync({
        borradorId: borradorSeleccionadoId,
        itemId: itemPrecioId,
        datos: { observacion: obsPrecio.trim() || null },
      })
      setItemPrecioId(null)
      setObsPrecio('')
    } catch {
      // AvisoError muestra el error devuelto por la API.
    }
  }

  const columnas: TableProps<BorradorTrabajoResumenResponse>['columns'] = [
    {
      title: 'Enviado / creado',
      key: 'fecha',
      className: 'num',
      render: (_, b) => fechaHora(b.fechaEnvioRevision ?? b.fechaCreacion),
    },
    {
      title: 'Orden de servicio',
      key: 'orden',
      render: (_, b) => (
        <>
          <Link to={`/ordenes/${b.ordenServicioId}`} style={{ fontWeight: 600 }}>
            {b.numeroOrden ?? b.ordenServicioId.slice(0, 8)}
          </Link>
          <div className="texto-secundario">
            {[b.clienteNombre, b.vehiculoResumen].filter(Boolean).join(' · ')}
          </div>
        </>
      ),
    },
    {
      title: 'Técnico',
      dataIndex: 'tecnicoAutorNombre',
    },
    {
      title: 'Borrador',
      key: 'borrador',
      render: (_, b) => (
        <>
          <strong>
            #{b.numeroSecuencia}
            {b.titulo ? ` · ${b.titulo}` : ''}
          </strong>
          <div className="texto-secundario">{b.totalItems} concepto(s)</div>
        </>
      ),
    },
    {
      title: 'Alertas precio',
      key: 'alertas',
      render: (_, b) =>
        b.itemsConAlertaPrecio > 0 ? (
          <Tag color={b.itemsPrecioPendienteRevision > 0 ? 'orange' : 'blue'}>
            {b.itemsPrecioPendienteRevision > 0
              ? `${b.itemsPrecioPendienteRevision} por revisar`
              : `${b.itemsConAlertaPrecio} revisada(s)`}
          </Tag>
        ) : (
          <span className="texto-secundario">—</span>
        ),
    },
    {
      title: 'Estado',
      key: 'estado',
      render: (_, b) => (
        <>
          <EtiquetaEstado tono={tonoEstadoBorrador[b.estado] ?? 'neutro'}>
            {nombresEstadoBorrador[b.estado] ?? b.estadoNombre}
          </EtiquetaEstado>
          {b.estado === ESTADO_BORRADOR.aprobado && b.totalItems > 0 && (
            <div className="texto-secundario">
              OS: {b.itemsAplicados}/{b.totalItems} aplicados
            </div>
          )}
        </>
      ),
    },
    {
      title: '',
      key: 'acciones',
      align: 'right',
      render: (_, b) => (
        <Button type="link" onClick={() => setBorradorSeleccionadoId(b.id)}>
          {b.estado === ESTADO_BORRADOR.enviadoRevision ? 'Revisar' : 'Ver detalle'}
        </Button>
      ),
    },
  ]

  const datosDetalle = detalle.data
  const motivoBloqueoAplicar = datosDetalle
    ? motivoBloqueoAplicarBorrador(datosDetalle.estadoOrden, Boolean(datosDetalle.ordenLiquidada))
    : null
  const requiereMotivo =
    accionRevision === ACCION_REVISION_BORRADOR.observar || accionRevision === ACCION_REVISION_BORRADOR.rechazar

  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
      <AvisoError error={bandeja.error} />

      <div className="filtros">
        <Input
          allowClear
          prefix={<SearchOutlined />}
          placeholder="Buscar por OS, cliente, placa o concepto"
          value={busqueda}
          onChange={(e) => setBusqueda(e.target.value)}
          style={{ width: 300 }}
        />
        <Select<EstadoBorradorTrabajo>
          allowClear
          placeholder="Todos los estados"
          value={estado}
          onChange={setEstado}
          options={opcionesEstadoBorrador}
          style={{ width: 200 }}
        />
        <Select<string>
          allowClear
          showSearch={{ optionFilterProp: 'label' }}
          placeholder="Técnico"
          value={tecnicoId}
          onChange={setTecnicoId}
          loading={tecnicos.isPending}
          options={(tecnicos.data ?? []).map((t) => ({ value: t.id, label: t.nombreCompleto }))}
          style={{ width: 220 }}
        />
        <Checkbox checked={soloConAlertaPrecio} onChange={(e) => setSoloConAlertaPrecio(e.target.checked)}>
          Solo con alerta de precio
        </Checkbox>
      </div>

      <Table
        rowKey="id"
        columns={columnas}
        dataSource={bandeja.data ?? []}
        loading={bandeja.isPending}
        pagination={(bandeja.data?.length ?? 0) > 20 ? { pageSize: 20 } : false}
        locale={{ emptyText: 'No hay borradores técnicos con los filtros seleccionados' }}
      />

      <Modal
        title={
          datosDetalle
            ? `Borrador #${datosDetalle.numeroSecuencia} · ${datosDetalle.numeroOrden ?? 'OS'}`
            : 'Detalle de borrador técnico'
        }
        open={borradorSeleccionadoId !== null}
        onCancel={() => {
          setBorradorSeleccionadoId(null)
          setAccionRevision(null)
          setItemPrecioId(null)
        }}
        width={960}
        destroyOnHidden
        footer={
          <Space wrap>
            {datosDetalle &&
              puedeRevisar &&
              datosDetalle.estado === ESTADO_BORRADOR.enviadoRevision && (
                <>
                  <Button
                    type="primary"
                    onClick={() => {
                      setMotivoRevision('')
                      setAccionRevision(ACCION_REVISION_BORRADOR.aprobar)
                    }}
                  >
                    Aprobar borrador
                  </Button>
                  <Button
                    onClick={() => {
                      setMotivoRevision('')
                      setAccionRevision(ACCION_REVISION_BORRADOR.observar)
                    }}
                  >
                    Observar
                  </Button>
                  <Button
                    danger
                    onClick={() => {
                      setMotivoRevision('')
                      setAccionRevision(ACCION_REVISION_BORRADOR.rechazar)
                    }}
                  >
                    Rechazar
                  </Button>
                </>
              )}
            {datosDetalle &&
              puedeAplicar &&
              datosDetalle.estado === ESTADO_BORRADOR.aprobado &&
              datosDetalle.itemsPendientesAplicar > 0 && (
                <Tooltip title={motivoBloqueoAplicar}>
                  <Button
                    type="primary"
                    disabled={Boolean(motivoBloqueoAplicar)}
                    onClick={() => setBorradorParaAplicar(datosDetalle)}
                  >
                    Pasar a limpio en la OS ({datosDetalle.itemsPendientesAplicar} pendientes)
                  </Button>
                </Tooltip>
              )}
            <Button onClick={() => setBorradorSeleccionadoId(null)}>Cerrar</Button>
          </Space>
        }
      >
        <AvisoError error={detalle.error ?? revisar.error ?? marcarPrecio.error} />
        {datosDetalle && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
            <div style={{ display: 'flex', justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
              <div>
                <Space size={8} wrap>
                  <EtiquetaEstado tono={tonoEstadoBorrador[datosDetalle.estado] ?? 'neutro'}>
                    {nombresEstadoBorrador[datosDetalle.estado] ?? datosDetalle.estadoNombre}
                  </EtiquetaEstado>
                  <Link to={`/ordenes/${datosDetalle.ordenServicioId}`}>
                    Ver OS {datosDetalle.numeroOrden ?? ''}
                  </Link>
                  <span>· {datosDetalle.clienteNombre}</span>
                  <span>· {datosDetalle.vehiculoResumen}</span>
                </Space>
                <div className="texto-secundario" style={{ marginTop: 4 }}>
                  Técnico: {datosDetalle.tecnicoAutorNombre} · Creado {fechaHora(datosDetalle.fechaCreacion)}
                  {datosDetalle.fechaEnvioRevision ? ` · Enviado ${fechaHora(datosDetalle.fechaEnvioRevision)}` : ''}
                </div>
              </div>
            </div>

            {datosDetalle.observacionesTecnicas && (
              <div>
                <strong>Observaciones técnicas:</strong> {datosDetalle.observacionesTecnicas}
              </div>
            )}

            {datosDetalle.motivoRevision && (
              <div style={{ padding: '8px 12px', borderLeft: '3px solid #d97706', background: 'rgba(217, 119, 6, 0.06)' }}>
                <strong>Decisión previa ({datosDetalle.usuarioRevisorNombre ?? 'Gerencia'}):</strong>{' '}
                {datosDetalle.motivoRevision}
              </div>
            )}

            <Table<ItemBorradorTrabajoResponse>
              rowKey="id"
              size="small"
              pagination={false}
              dataSource={datosDetalle.items}
              columns={[
                {
                  title: 'Concepto',
                  key: 'desc',
                  render: (_, item) => (
                    <>
                      <div>
                        <strong>{item.descripcion}</strong>
                      </div>
                      <div className="texto-secundario">
                        {[item.tipoConceptoNombre, item.productoCodigo, item.observaciones].filter(Boolean).join(' · ')}
                      </div>
                    </>
                  ),
                },
                {
                  title: 'Cantidad',
                  key: 'cant',
                  align: 'right',
                  className: 'num',
                  render: (_, item) => `${item.cantidad} ${item.unidadMedida}`,
                },
                {
                  title: 'Alerta de precio',
                  key: 'precio',
                  render: (_, item) =>
                    item.requiereRevisionPrecio ? (
                      <div>
                        <div>
                          Actual: {item.precioActualReferencia != null ? soles(item.precioActualReferencia) : '—'} →
                          Sugerido: {item.precioSugerido != null ? soles(item.precioSugerido) : '—'}
                        </div>
                        <div className="texto-secundario">{item.motivoRevisionPrecio}</div>
                        {item.precioRevisado ? (
                          <div className="texto-secundario">
                            <Tag color="blue">Revisado</Tag> {item.precioRevisadoPorNombre}{' '}
                            {item.observacionRevisionPrecio ? `· ${item.observacionRevisionPrecio}` : ''}
                          </div>
                        ) : (
                          puedeRevisar && (
                            <Space size="small" style={{ marginTop: 4 }}>
                              <Button
                                size="small"
                                type="link"
                                style={{ paddingInline: 0 }}
                                onClick={() => {
                                  setObsPrecio('')
                                  setItemPrecioId(item.id)
                                }}
                              >
                                Marcar precio revisado
                              </Button>
                              {puedeEditarCatalogo && (
                                <Link to="/repuestos">Ajustar catálogo</Link>
                              )}
                            </Space>
                          )
                        )}
                      </div>
                    ) : (
                      <span className="texto-secundario">—</span>
                    ),
                },
                {
                  title: 'Estado OS',
                  key: 'estadoOs',
                  render: (_, item) =>
                    item.estadoAplicacion === ESTADO_APLICACION_ITEM.aplicadoAOrden ? (
                      <div>
                        <Tag color="green">Aplicado</Tag>
                        <div className="texto-secundario">
                          {item.aplicadoPorNombre} · {fechaHora(item.fechaAplicacion)}
                        </div>
                      </div>
                    ) : (
                      <span className="texto-secundario">Pendiente</span>
                    ),
                },
              ]}
            />

            <div>
              <h3 style={{ marginBottom: 10 }}>Historial del borrador</h3>
              <Timeline
                items={datosDetalle.historial.map((h) => ({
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
            </div>
          </div>
        )}
      </Modal>

      <Modal
        title={
          accionRevision === ACCION_REVISION_BORRADOR.aprobar
            ? 'Aprobar borrador técnico'
            : accionRevision === ACCION_REVISION_BORRADOR.observar
              ? 'Observar borrador técnico'
              : 'Rechazar borrador técnico'
        }
        open={accionRevision !== null}
        onCancel={() => setAccionRevision(null)}
        onOk={() => void confirmarRevision()}
        okText={
          accionRevision === ACCION_REVISION_BORRADOR.aprobar
            ? 'Aprobar'
            : accionRevision === ACCION_REVISION_BORRADOR.observar
              ? 'Observar y devolver'
              : 'Rechazar'
        }
        cancelText="Cancelar"
        okButtonProps={{
          danger: accionRevision === ACCION_REVISION_BORRADOR.rechazar,
          disabled: Boolean(requiereMotivo) && !motivoRevision.trim(),
        }}
        confirmLoading={revisar.isPending}
        destroyOnHidden
      >
        <AvisoError error={revisar.error} />
        {accionRevision === ACCION_REVISION_BORRADOR.aprobar && (
          <p className="texto-secundario" style={{ marginTop: 0 }}>
            Aprobar no altera automáticamente la OS, el stock ni los precios del catálogo. Después podrás usar «Pasar a
            limpio en la OS» para aplicar los conceptos que decidas.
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
        title="Marcar alerta de precio como revisada"
        open={itemPrecioId !== null}
        onCancel={() => setItemPrecioId(null)}
        onOk={() => void confirmarPrecioRevisado()}
        okText="Marcar como revisada"
        cancelText="Cancelar"
        confirmLoading={marcarPrecio.isPending}
        destroyOnHidden
      >
        <AvisoError error={marcarPrecio.error} />
        <p className="texto-secundario" style={{ marginTop: 0 }}>
          Esta acción solo deja constancia de la revisión. Para cambiar un precio oficial usa Inventario o Servicios con
          los permisos habituales.
        </p>
        <Input.TextArea
          rows={3}
          maxLength={500}
          value={obsPrecio}
          onChange={(e) => setObsPrecio(e.target.value)}
          placeholder="Observación de la revisión (opcional)"
        />
      </Modal>

      <ModalAplicarBorradorOrden
        abierto={borradorParaAplicar !== null}
        borrador={borradorParaAplicar}
        onCerrar={() => setBorradorParaAplicar(null)}
      />
    </div>
  )
}

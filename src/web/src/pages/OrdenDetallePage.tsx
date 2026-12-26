import { useState } from 'react'
import dayjs, { type Dayjs } from 'dayjs'
import { Button, DatePicker, Input, Modal, Popconfirm, Table, Tag, Timeline, Tooltip, type TableProps } from 'antd'
import { Link, useParams } from 'react-router'
import { BarraSuperior } from '../components/BarraSuperior'
import { AvisoError } from '../components/AvisoError'
import { EstadoOrdenApiTag } from '../components/EstadoOrdenApiTag'
import { Indicadores } from '../components/Indicadores'
import { ModalRepuestoOrden } from '../components/ModalRepuestoOrden'
import { ModalItemOrden } from '../components/ModalItemOrden'
import { ModalEditarItemOrden } from '../components/ModalEditarItemOrden'
import { ModalEditarOrden } from '../components/ModalEditarOrden'
import { ModalAsignarTecnico } from '../components/ModalAsignarTecnico'
import { PanelAprobaciones } from '../components/PanelAprobaciones'
import { PanelBorradoresTecnico } from '../components/PanelBorradoresTecnico'
import { ModalFotosOrden } from '../components/ModalFotosOrden'
import { ModalFormatoAtencion } from '../components/ModalFormatoAtencion'
import { ModalYamahaMock } from '../components/ModalYamahaMock'
import { ModalRegistrarPago } from '../components/ModalRegistrarPago'
import { ModalDetalleVenta } from '../components/ModalDetalleVenta'
import { ResumenCobro } from '../components/ResumenCobro'
import { tieneSaldo, useRegistrarPagoOrden } from '../api/pagos'
import { useCrearVenta } from '../api/ventas'
import {
  ESTADO,
  MODALIDADES_ATENCION,
  TIPOS_ATENCION,
  TIPOS_FALLA,
  esEstadoTerminal,
  fechaIngresoOrden,
  estadosVedadosAlTecnico,
  etiquetaDe,
  tiposAtencionDe,
  motivoBloqueoAprobacion,
  motivoCierreInvalido,
  motivoSalidaInvalida,
  nombresEstado,
  motivoItemsBloqueados,
  useCambiarEstado,
  useEliminarDetalle,
  useOrden,
  useRegistrarDiagnostico,
  transicionesValidas,
} from '../api/ordenes'
import {
  etiquetaAfectacion,
  nombresTipoItem,
  type EstadoOrdenServicio,
  type DetalleServicioResponse,
  type HistorialEstadoOrdenResponse,
} from '../api/tipos'
import { fechaHora, fechaHoraConAnio, importe, referenciaOrden, soles } from '../utils/formato'
import { lecturaIngresoOrden } from '../utils/unidades'
import { useSesion } from '../auth/sesion'
import { PERMISOS, fijaPreciosDeOrdenSinAprobacion } from '../auth/acceso'

const porFecha = (a: HistorialEstadoOrdenResponse, b: HistorialEstadoOrdenResponse) =>
  new Date(a.fechaCambio).getTime() - new Date(b.fechaCambio).getTime()

export function OrdenDetallePage() {
  const { id } = useParams()
  const sesion = useSesion()
  const { tienePermiso } = sesion
  const puedeCambiarEstado = tienePermiso(PERMISOS.ordenesCambiarEstado)
  const puedeDiagnosticar = tienePermiso(PERMISOS.ordenesDiagnostico)
  const puedeAgregarItems = tienePermiso(PERMISOS.ordenesAgregarItems)
  const puedeFijarPrecios = tienePermiso(PERMISOS.preciosModificar)
  // Gerencia y Recepción fijan precios de la orden sin pedir aprobación.
  const pideAprobacion = !fijaPreciosDeOrdenSinAprobacion(sesion)
  // Editar y quitar ítems piden `ordenes.editar` o `ordenes.agregar_items`; al
  // técnico el backend se lo permite solo en sus órdenes, que son las que ve.
  const puedeQuitarItems = sesion.tieneAlgunPermiso([PERMISOS.ordenesEditar, PERMISOS.ordenesAgregarItems])
  const puedeEditarOrden = tienePermiso(PERMISOS.ordenesEditar)
  const puedeEditarIdentificacion = tienePermiso(PERMISOS.ordenesEditarIdentificacion)
  const puedeAsignar = tienePermiso(PERMISOS.ordenesAsignarTecnico)
  const puedeCobrar = tienePermiso(PERMISOS.ventasCrear)
  // El técnico no ve pagos: la sección es de quien vende o consulta ventas.
  const veCobro = sesion.tieneAlgunPermiso([PERMISOS.ventasVer, PERMISOS.ventasCrear])
  // El backend trata como técnico a quien lo es sin ser también Gerencia o Recepción.
  const soloTecnico = sesion.esTecnico && !sesion.esGerencia && !sesion.esRecepcion

  const orden = useOrden(id)

  const guardarDiagnostico = useRegistrarDiagnostico()
  const eliminarDetalle = useEliminarDetalle()
  const cambiarEstado = useCambiarEstado()

  const [textoDiagnostico, setTextoDiagnostico] = useState<string | null>(null)
  const [textoSolucion, setTextoSolucion] = useState<string | null>(null)
  const [estadoDestino, setEstadoDestino] = useState<EstadoOrdenServicio | null>(null)
  const [observacionesCambio, setObservacionesCambio] = useState('')
  const [fechaTransicion, setFechaTransicion] = useState<Dayjs | null>(null)
  const [modalRepuesto, setModalRepuesto] = useState(false)
  const [itemEnEdicion, setItemEnEdicion] = useState<DetalleServicioResponse | null>(null)
  const [modalItem, setModalItem] = useState(false)
  const [modalEditar, setModalEditar] = useState(false)
  const [modalTecnico, setModalTecnico] = useState(false)
  const [modalFotos, setModalFotos] = useState(false)
  const [modalFormato, setModalFormato] = useState(false)
  const [modalYamaha, setModalYamaha] = useState(false)
  const [modalAdelanto, setModalAdelanto] = useState(false)
  const [ventaAbierta, setVentaAbierta] = useState<string | null>(null)

  const registrarAdelanto = useRegistrarPagoOrden()
  const liquidar = useCrearVenta()

  if (orden.isPending) {
    return (
      <>
        <BarraSuperior antetitulo="Órdenes" titulo="Cargando orden…" />
        <div className="pagina" />
      </>
    )
  }

  if (orden.isError || !orden.data) {
    return (
      <>
        <BarraSuperior antetitulo="Órdenes" titulo="Orden no encontrada" />
        <div className="pagina">
          <AvisoError error={orden.error} />
          <p>
            <Link to="/ordenes">Volver a órdenes</Link>
          </p>
        </div>
      </>
    )
  }

  const datos = orden.data
  const itemsBloqueados = motivoItemsBloqueados(datos)
  const editableItems = itemsBloqueados === null
  const diagnosticoAbierto = puedeDiagnosticar && !esEstadoTerminal(datos.estadoId)
  const destinos = puedeCambiarEstado
    ? (transicionesValidas[datos.estadoId] ?? []).filter(
        (destino) => !soloTecnico || !estadosVedadosAlTecnico.includes(destino),
      )
    : []
  const historial = [...(datos.historial ?? [])].sort(porFecha)
  const anulando = estadoDestino === ESTADO.cancelada
  const entregando = estadoDestino === ESTADO.entregada
  const ingresoOrden = dayjs(fechaIngresoOrden(datos))
  const errorFechaTransicion = entregando
    ? motivoSalidaInvalida(fechaTransicion, ingresoOrden)
    : anulando
      ? motivoCierreInvalido(fechaTransicion, ingresoOrden)
      : null
  const bloqueoAprobacion = motivoBloqueoAprobacion(datos)

  // Cobro: los adelantos se registran en la orden; al liquidarla nace la venta,
  // que se queda con esos adelantos y recibe el saldo y el comprobante.
  const sinVenta = !datos.ventaId
  const puedeAdelantar =
    puedeCobrar && sinVenta && datos.estadoId !== ESTADO.cancelada && tieneSaldo({ total: datos.total, saldo: datos.saldo ?? datos.total })
  const puedeLiquidar =
    puedeCobrar &&
    sinVenta &&
    (datos.estadoId === ESTADO.lista || datos.estadoId === ESTADO.entregada) &&
    datos.detalles.length > 0

  const liquidarOrden = async () => {
    const venta = await liquidar.mutateAsync({
      clienteId: datos.clienteId,
      ordenServicioId: datos.id,
      detalles: null,
      esCotizacion: false,
    })
    setVentaAbierta(venta.id)
  }

  // Pocas columnas para que la tabla quepa junto a la columna lateral en una
  // laptop de 1366 px: tipo, código y afectación van bajo el concepto, y el
  // subtotal está en el bloque de totales.
  const columnas: TableProps<DetalleServicioResponse>['columns'] = [
    {
      title: 'Concepto',
      dataIndex: 'descripcion',
      render: (descripcion: string, detalle) => {
        const tipo = nombresTipoItem[detalle.tipoItem ?? (detalle.esRepuesto ? 0 : 2)] ?? detalle.tipoItemNombre
        const rasgos = [
          tipo,
          detalle.productoCodigo,
          // Gravado es lo normal: solo se avisa cuando no lo es.
          etiquetaAfectacion(detalle.tipoAfectacionIgv),
          detalle.valorReferencial > 0 ? `vale ${soles(detalle.valorReferencial)}` : null,
        ].filter(Boolean)
        return (
          <>
            <div>{descripcion}</div>
            <div className="texto-secundario">{rasgos.join(' · ')}</div>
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
      dataIndex: 'total',
      align: 'right',
      className: 'num',
      render: (_, detalle) => importe(detalle.total ?? detalle.subtotal),
    },
    {
      title: '',
      key: 'acciones',
      align: 'right',
      render: (_, detalle) =>
        editableItems && puedeQuitarItems ? (
          <span style={{ whiteSpace: 'nowrap' }}>
            <Button type="link" onClick={() => setItemEnEdicion(detalle)}>
              Editar
            </Button>
            <Popconfirm
              title="Quitar el ítem"
              description={detalle.esRepuesto ? 'El repuesto vuelve al stock.' : undefined}
              okText="Quitar"
              cancelText="Cancelar"
              onConfirm={() => eliminarDetalle.mutate({ id: datos.id, detalleId: detalle.id })}
            >
              <Button type="link">Quitar</Button>
            </Popconfirm>
          </span>
        ) : null,
    },
  ]

  const diagnosticoActual = (textoDiagnostico ?? datos.diagnostico ?? '').trim()

  const guardarDiagnosticoActual = async () => {
    const solucion = (textoSolucion ?? datos.solucion ?? '').trim()
    await guardarDiagnostico.mutateAsync({
      id: datos.id,
      datos: {
        diagnostico: diagnosticoActual,
        tecnicoAsignadoId: puedeAsignar ? datos.tecnicoAsignadoId : null,
        observaciones: null,
        solucion: solucion || null,
      },
    })
    setTextoDiagnostico(null)
    setTextoSolucion(null)
  }

  const abrirCambioDeEstado = (destino: EstadoOrdenServicio) => {
    setEstadoDestino(destino)
    setFechaTransicion(destino === ESTADO.entregada || destino === ESTADO.cancelada ? dayjs() : null)
  }

  const cerrarCambioDeEstado = () => {
    setEstadoDestino(null)
    setObservacionesCambio('')
    setFechaTransicion(null)
    cambiarEstado.reset()
  }

  const confirmarCambioDeEstado = async () => {
    if (estadoDestino === null) {
      return
    }
    if ((entregando || anulando) && (!fechaTransicion || errorFechaTransicion)) {
      return
    }

    await cambiarEstado.mutateAsync({
      id: datos.id,
      datos: {
        nuevoEstado: estadoDestino,
        observaciones: observacionesCambio.trim() ? observacionesCambio.trim() : null,
        ...(entregando && fechaTransicion ? { fechaSalida: fechaTransicion.toISOString() } : {}),
        ...(anulando && fechaTransicion ? { fechaCierre: fechaTransicion.toISOString() } : {}),
      },
    })

    cerrarCambioDeEstado()
  }

  return (
    <>
      <header className="barra-superior detalle">
        <div>
          <div className="etiqueta">{referenciaOrden(datos)}</div>
          <h1 className="titulo-orden">
            {datos.vehiculoMarca} {datos.vehiculoModelo} · {datos.vehiculoPlaca ?? datos.numeroSerieVIN ?? 'sin placa'}
          </h1>
          <div className="etiquetas-orden">
            <EstadoOrdenApiTag estadoId={datos.estadoId} />
            <Tag style={{ marginInlineEnd: 0 }}>{datos.tecnicoNombre ?? 'Sin técnico'}</Tag>
            {tiposAtencionDe(datos).map((tipo) => (
              <Tag key={tipo} style={{ marginInlineEnd: 0 }}>
                {etiquetaDe(TIPOS_ATENCION, tipo)}
              </Tag>
            ))}
          </div>
        </div>
        <div className="acciones">
          {puedeAsignar && !esEstadoTerminal(datos.estadoId) && (
            <Button onClick={() => setModalTecnico(true)}>
              {datos.tecnicoAsignadoId ? 'Cambiar técnico' : 'Asignar técnico'}
            </Button>
          )}
          {puedeEditarOrden && !esEstadoTerminal(datos.estadoId) && (
            <Button onClick={() => setModalEditar(true)}>Editar datos</Button>
          )}
          {puedeEditarIdentificacion && esEstadoTerminal(datos.estadoId) && (
            <Button onClick={() => setModalEditar(true)}>Corregir n.° / fechas</Button>
          )}
          <Button onClick={() => setModalFotos(true)}>Fotos</Button>
          <Button onClick={() => setModalFormato(true)}>Formato de atención</Button>
          <Button onClick={() => setModalYamaha(true)}>Catálogo Yamaha</Button>
        </div>
      </header>

      <div className="pagina">
        <AvisoError error={eliminarDetalle.error ?? guardarDiagnostico.error ?? liquidar.error} />

        <Indicadores
          tamano="mediano"
          items={[
            { etiqueta: 'Cliente', valor: datos.clienteNombre },
            { etiqueta: 'Ingreso', valor: fechaHoraConAnio(fechaIngresoOrden(datos)) },
            { etiqueta: 'Entrega estimada', valor: fechaHoraConAnio(datos.fechaEstimadaEntrega) },
            { etiqueta: 'Medidor al ingresar', valor: lecturaIngresoOrden(datos) },
            {
              etiqueta: 'Total',
              valor:
                datos.total > 0 || datos.subtotalGratuito > 0
                  ? soles(
                      (datos.montoDescuentoVenta ?? 0) > 0 && datos.totalVenta != null
                        ? datos.totalVenta
                        : datos.total,
                    )
                  : '—',
            },
          ]}
        />

        <div className="dos-columnas">
          <section>
            <div className="seccion-titulo">
              <h2>Trabajos y repuestos</h2>
            </div>
            <Table
              rowKey="id"
              columns={columnas}
              dataSource={datos.detalles}
              pagination={false}
              locale={{ emptyText: 'Aún no hay trabajos ni repuestos registrados' }}
            />
            <div className="totales">
              <div>
                <div className="etiqueta">Subtotal gravado</div>
                <div className="valor">{soles(datos.subtotalGravado ?? 0)}</div>
              </div>
              {(datos.subtotalExonerado ?? 0) > 0 && (
                <div>
                  <div className="etiqueta">Exonerado</div>
                  <div className="valor">{soles(datos.subtotalExonerado ?? 0)}</div>
                </div>
              )}
              {(datos.subtotalInafecto ?? 0) > 0 && (
                <div>
                  <div className="etiqueta">Inafecto</div>
                  <div className="valor">{soles(datos.subtotalInafecto ?? 0)}</div>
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
                <div className="valor">{soles(datos.montoIgv ?? 0)}</div>
              </div>
              <div>
                <div className="etiqueta">Total</div>
                <div className="valor total">{soles(datos.total)}</div>
              </div>
            </div>

            {editableItems && puedeAgregarItems && (
              <>
                <div style={{ marginTop: 16, display: 'flex', gap: 12, flexWrap: 'wrap' }}>
                  <Button type="primary" onClick={() => setModalItem(true)}>
                    Agregar ítem (repuesto o servicio)
                  </Button>
                  <Button onClick={() => setModalRepuesto(true)}>Agregar repuesto rápido</Button>
                </div>
                {pideAprobacion && (
                  <p className="texto-secundario" style={{ marginTop: 8 }}>
                    Un precio distinto al de lista o una línea gratuita dejan la orden pendiente hasta que Gerencia lo apruebe.
                  </p>
                )}
              </>
            )}
            {itemsBloqueados && (
              <p className="texto-secundario" style={{ marginTop: 16 }}>
                {itemsBloqueados}
              </p>
            )}
            {soloTecnico && !puedeAgregarItems && (
              <p className="texto-secundario" style={{ marginTop: 12 }}>
                Los ítems oficiales los gestiona Recepción o Gerencia. Registra repuestos, materiales, trabajos y
                observaciones en «Borradores y notas del técnico».
              </p>
            )}

            <PanelBorradoresTecnico orden={datos} />

            {veCobro && (
              <>
                <div className="seccion-titulo" style={{ marginTop: 36 }}>
                  <h2>Cobro</h2>
                  <div className="acciones">
                    {puedeAdelantar && <Button onClick={() => setModalAdelanto(true)}>Registrar adelanto</Button>}
                    {datos.ventaId && (
                      <Button onClick={() => setVentaAbierta(datos.ventaId ?? null)}>Ver venta y comprobante</Button>
                    )}
                  </div>
                </div>
                {(() => {
                  const tieneDescuentoVenta = (datos.montoDescuentoVenta ?? 0) > 0 && datos.totalVenta != null
                  const totalCobro = tieneDescuentoVenta ? (datos.totalVenta ?? datos.total) : datos.total
                  return (
                    <ResumenCobro
                      subtotalBruto={tieneDescuentoVenta ? totalCobro + datos.montoDescuentoVenta : undefined}
                      montoDescuento={tieneDescuentoVenta ? datos.montoDescuentoVenta : 0}
                      montoDescuentoBase={tieneDescuentoVenta ? datos.montoDescuentoBaseVenta : undefined}
                      montoDescuentoIgv={tieneDescuentoVenta ? datos.montoDescuentoIgvVenta : undefined}
                      montoIgv={tieneDescuentoVenta ? (datos.montoIgvVenta ?? undefined) : undefined}
                      total={totalCobro}
                      totalPagado={datos.totalPagado ?? 0}
                      saldo={datos.saldo ?? totalCobro}
                      estadoPago={datos.estadoPago}
                      pagos={datos.pagos ?? []}
                    />
                  )
                })()}
                {datos.comprobanteSerieNumero && (
                  <p style={{ marginTop: 12 }}>Comprobante: {datos.comprobanteSerieNumero}</p>
                )}
                {!datos.ventaId && puedeCobrar && !puedeLiquidar && datos.estadoId !== ESTADO.cancelada && (
                  <p className="texto-secundario" style={{ marginTop: 12 }}>
                    La orden se liquida cuando está «Lista» o «Entregada». Mientras tanto se pueden registrar adelantos.
                  </p>
                )}
              </>
            )}
          </section>

          <aside className="columna">
            <section>
              <div className="seccion-titulo">
                <h2>Diagnóstico</h2>
              </div>
              <Input.TextArea
                id="diagnostico"
                rows={4}
                value={textoDiagnostico ?? datos.diagnostico ?? ''}
                onChange={(evento) => setTextoDiagnostico(evento.target.value)}
                placeholder="Qué encontró el técnico"
                disabled={!diagnosticoAbierto}
              />
              <Input.TextArea
                id="solucion"
                rows={3}
                style={{ marginTop: 12 }}
                value={textoSolucion ?? datos.solucion ?? ''}
                onChange={(evento) => setTextoSolucion(evento.target.value)}
                placeholder="Solución propuesta o aplicada"
                disabled={!diagnosticoAbierto}
              />
              {diagnosticoAbierto && (
                <Button
                  type="primary"
                  style={{ marginTop: 12 }}
                  loading={guardarDiagnostico.isPending}
                  disabled={diagnosticoActual.length === 0}
                  onClick={guardarDiagnosticoActual}
                >
                  Guardar diagnóstico
                </Button>
              )}
              {diagnosticoAbierto && datos.estadoId === ESTADO.abierta && (
                <p className="texto-secundario" style={{ marginTop: 8 }}>
                  Al guardar el diagnóstico la orden pasa sola a «Diagnóstico».
                </p>
              )}
            </section>

            <section>
              <div className="seccion-titulo">
                <h2>Recepción</h2>
              </div>
              <table className="tabla-simple">
                <tbody>
                  <tr>
                    <td>Falla reportada</td>
                    <td>{datos.motivoFalla || '—'}</td>
                  </tr>
                  <tr>
                    <td>Tipo de falla</td>
                    <td>{etiquetaDe(TIPOS_FALLA, datos.tipoFallaId)}</td>
                  </tr>
                  <tr>
                    <td>Modalidad</td>
                    <td>{etiquetaDe(MODALIDADES_ATENCION, datos.modalidadAtencionId)}</td>
                  </tr>
                  <tr>
                    <td>Observaciones</td>
                    <td>{datos.observaciones || '—'}</td>
                  </tr>
                </tbody>
              </table>
            </section>

            <section>
              <div className="seccion-titulo">
                <h2>Historial</h2>
              </div>
              {historial.length === 0 ? (
                <p className="texto-secundario">Sin cambios de estado registrados.</p>
              ) : (
                <Timeline
                  items={historial.map((cambio) => {
                    // Las aprobaciones y la asignación de técnico se anotan sin cambiar el estado.
                    const cambiaEstado = cambio.estadoAnteriorId !== cambio.estadoNuevoId
                    return {
                      key: cambio.id,
                      color: cambiaEstado ? undefined : 'gray',
                      content: (
                        <div>
                          <strong>
                            {cambiaEstado
                              ? (nombresEstado[cambio.estadoNuevoId] ?? cambio.estadoNuevo)
                              : (cambio.observaciones ?? 'Actualización')}
                          </strong>
                          <div className="texto-secundario">
                            {fechaHora(cambio.fechaCambio)} · {cambio.usuarioNombre ?? 'Sistema'}
                          </div>
                          {cambiaEstado && cambio.observaciones && <div>{cambio.observaciones}</div>}
                        </div>
                      ),
                    }
                  })}
                />
              )}
            </section>

            <section>
              <div className="seccion-titulo">
                <h2>Unidad y cliente</h2>
              </div>
              <table className="tabla-simple">
                <tbody>
                  <tr>
                    <td>Placa</td>
                    <td>{datos.vehiculoPlaca ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>VIN o serie</td>
                    <td>{datos.numeroSerieVIN ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>Motor</td>
                    <td>{datos.numeroMotor ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>Año</td>
                    <td>{datos.vehiculoAnio ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>Color</td>
                    <td>{datos.vehiculoColor ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>Cliente</td>
                    <td>
                      {tienePermiso(PERMISOS.clientesVer) ? (
                        <Link to={`/clientes/${datos.clienteId}`}>{datos.clienteNombre}</Link>
                      ) : (
                        datos.clienteNombre
                      )}
                    </td>
                  </tr>
                  <tr>
                    <td>Documento</td>
                    <td>{datos.clienteDocumentoIdentidad ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>Teléfono</td>
                    <td>{datos.clienteTelefono ?? '—'}</td>
                  </tr>
                  <tr>
                    <td>Registro en sistema</td>
                    <td>{fechaHoraConAnio(datos.fechaCreacion ?? datos.fechaApertura)}</td>
                  </tr>
                  {(datos.estadoId === ESTADO.entregada || Boolean(datos.fechaSalida)) && (
                    <tr>
                      <td>Entrega real</td>
                      <td>{fechaHoraConAnio(datos.fechaSalida)}</td>
                    </tr>
                  )}
                  {Boolean(datos.fechaCierre) && (
                    <tr>
                      <td>{datos.estadoId === ESTADO.cancelada ? 'Cancelación / cierre' : 'Cierre en sistema'}</td>
                      <td>{fechaHoraConAnio(datos.fechaCierre)}</td>
                    </tr>
                  )}
                </tbody>
              </table>
            </section>
          </aside>
        </div>

        {/* Lo que decide va al final, después de revisar la orden: las aprobaciones,
            la liquidación y el cambio de estado. Arriba quedan solo las herramientas. */}
        <div className="decisiones">
          <PanelAprobaciones orden={datos} />
          {(destinos.length > 0 || (veCobro && puedeLiquidar)) && (
            <section>
              <div className="seccion-titulo">
                <h2>Estado de la orden</h2>
              </div>
              <div className="acciones decisiones-acciones">
                {veCobro && puedeLiquidar && (
                  <Popconfirm
                    title="Liquidar la orden"
                    description="Se genera la venta con los ítems y los adelantos de la orden. Los repuestos no se vuelven a descontar del stock."
                    okText="Liquidar"
                    cancelText="Cancelar"
                    onConfirm={liquidarOrden}
                  >
                    <Button type="primary" loading={liquidar.isPending}>
                      Liquidar y generar comprobante
                    </Button>
                  </Popconfirm>
                )}
                {destinos.map((destino) => {
                  const bloqueado = destino === ESTADO.aprobada ? bloqueoAprobacion : null
                  return (
                    <Tooltip key={destino} title={bloqueado}>
                      <Button
                        danger={destino === ESTADO.cancelada}
                        type={destino === ESTADO.cancelada ? 'default' : 'primary'}
                        disabled={Boolean(bloqueado)}
                        onClick={() => abrirCambioDeEstado(destino)}
                      >
                        {destino === ESTADO.cancelada ? 'Anular' : `Pasar a ${nombresEstado[destino]}`}
                      </Button>
                    </Tooltip>
                  )
                })}
              </div>
            </section>
          )}
        </div>
      </div>

      <ModalItemOrden
        abierto={modalItem}
        ordenId={datos.id}
        puedeModificarPrecios={puedeFijarPrecios}
        pideAprobacion={pideAprobacion}
        onCerrar={() => setModalItem(false)}
      />

      <ModalRepuestoOrden
        abierto={modalRepuesto}
        ordenId={datos.id}
        onCerrar={() => setModalRepuesto(false)}
      />

      {itemEnEdicion && (
        <ModalEditarItemOrden
          ordenId={datos.id}
          detalle={itemEnEdicion}
          pideAprobacion={pideAprobacion}
          onCerrar={() => setItemEnEdicion(null)}
        />
      )}

      <ModalEditarOrden
        abierto={modalEditar}
        orden={datos}
        soloIdentificacion={esEstadoTerminal(datos.estadoId)}
        onCerrar={() => setModalEditar(false)}
      />

      <ModalAsignarTecnico
        abierto={modalTecnico}
        ordenId={datos.id}
        tecnicoActualId={datos.tecnicoAsignadoId}
        onCerrar={() => setModalTecnico(false)}
      />

      <Modal
        title={anulando ? 'Anular la orden' : `Pasar a ${estadoDestino === null ? '' : nombresEstado[estadoDestino]}`}
        open={estadoDestino !== null}
        onCancel={cerrarCambioDeEstado}
        onOk={confirmarCambioDeEstado}
        okText="Confirmar"
        cancelText="Cancelar"
        okButtonProps={{
          danger: anulando,
          disabled:
            (anulando && !observacionesCambio.trim()) ||
            ((entregando || anulando) && (!fechaTransicion || Boolean(errorFechaTransicion))),
        }}
        confirmLoading={cambiarEstado.isPending}
        destroyOnHidden
      >
        <AvisoError error={cambiarEstado.error} />
        {anulando && <p>Los repuestos asignados vuelven al stock. La orden no se puede reabrir.</p>}
        {(entregando || anulando) && (
          <div style={{ marginBottom: 12 }}>
            <label htmlFor="fecha-transicion-orden" style={{ display: 'block', marginBottom: 6, fontWeight: 500 }}>
              {entregando ? 'Fecha y hora real de entrega' : 'Fecha y hora de cancelación / cierre'}
            </label>
            <DatePicker
              id="fecha-transicion-orden"
              showTime={{ format: 'HH:mm' }}
              format="DD/MM/YYYY HH:mm"
              value={fechaTransicion}
              onChange={(valor) => setFechaTransicion(valor)}
              disabledDate={(dia) => dia.isAfter(dayjs(), 'day') || dia.isBefore(ingresoOrden, 'day')}
              status={errorFechaTransicion ? 'error' : undefined}
              style={{ width: '100%' }}
            />
            {errorFechaTransicion ? (
              <p style={{ color: '#cf1322', marginTop: 6, marginBottom: 0 }}>{errorFechaTransicion}</p>
            ) : (
              <p className="texto-secundario" style={{ marginTop: 6, marginBottom: 0 }}>
                {entregando
                  ? 'Puedes elegir una fecha anterior si el servicio se entregó otro día. No altera la fecha de registro en el sistema ni los pagos.'
                  : 'Puedes indicar la fecha real de cancelación. No altera la fecha de registro en el sistema ni los pagos.'}
              </p>
            )}
          </div>
        )}
        <Input.TextArea
          rows={3}
          value={observacionesCambio}
          onChange={(evento) => setObservacionesCambio(evento.target.value)}
          placeholder={anulando ? 'Motivo de la anulación (obligatorio)' : 'Observación (opcional)'}
        />
        <p className="texto-secundario" style={{ marginTop: 8 }}>
          Queda en el historial de la orden con tu usuario y la hora.
        </p>
      </Modal>

      <ModalRegistrarPago
        abierto={modalAdelanto}
        titulo="Registrar adelanto"
        saldo={datos.saldo ?? datos.total}
        esAnticipo
        guardando={registrarAdelanto.isPending}
        error={registrarAdelanto.error}
        onRegistrar={(pago) => registrarAdelanto.mutateAsync({ ordenId: datos.id, datos: pago })}
        onCerrar={() => {
          registrarAdelanto.reset()
          setModalAdelanto(false)
        }}
      />

      <ModalDetalleVenta abierto={ventaAbierta !== null} ventaId={ventaAbierta} onCerrar={() => setVentaAbierta(null)} />

      <ModalFotosOrden
        abierto={modalFotos}
        ordenServicioId={datos.id}
        numeroOrden={datos.numeroOrden}
        puedeSubir={datos.estadoId !== ESTADO.cancelada && !(soloTecnico && datos.estadoId === ESTADO.entregada)}
        puedeEliminar={(foto) =>
          !esEstadoTerminal(datos.estadoId) &&
          (sesion.esGerencia || (!soloTecnico ? true : foto.usuarioId === sesion.usuario?.id))
        }
        onCerrar={() => setModalFotos(false)}
      />

      <ModalFormatoAtencion
        abierto={modalFormato}
        ordenServicioId={datos.id}
        onCerrar={() => setModalFormato(false)}
      />

      <ModalYamahaMock
        abierto={modalYamaha}
        criterioInicial={datos.vehiculoModelo || datos.numeroSerieVIN || 'MT-03'}
        onCerrar={() => setModalYamaha(false)}
      />
    </>
  )
}

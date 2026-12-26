import { useState } from 'react'
import { Alert, Button, Checkbox, Input, InputNumber, Modal, Select, Tag } from 'antd'
import { TIPO_PRODUCTO, useProductos } from '../api/inventario'
import { useServicios } from '../api/servicios'
import {
  esCantidadDecimal,
  ESTADO_APLICACION_ITEM,
  TIPO_CONCEPTO_BORRADOR,
  useAplicarBorradorAOrden,
} from '../api/borradores'
import {
  esAfectacionGravada,
  opcionesAfectacionIgv,
  TIPO_AFECTACION_IGV,
  TIPO_ITEM_SERVICIO,
  type BorradorTrabajoDetalleResponse,
  type ItemAplicarBorradorRequest,
  type ItemBorradorTrabajoResponse,
  type TipoAfectacionIgv,
  type TipoItemServicio,
} from '../api/tipos'
import { precioListaSoles, textoPrecioLista, textoPrecioServicio } from '../utils/precios'
import { soles } from '../utils/formato'
import { AvisoError } from './AvisoError'

type ConfigFila = {
  seleccionado: boolean
  tipoItem: TipoItemServicio
  productoId: string | null
  servicioId: string | null
  descripcion: string
  cantidad: number | null
  precioUnitario: number | null
  precioIncluyeIgv: boolean
  tipoAfectacionIgv: TipoAfectacionIgv
}

function tipoInicialPara(item: ItemBorradorTrabajoResponse): TipoItemServicio {
  if (item.productoId) return TIPO_ITEM_SERVICIO.repuesto
  if (item.servicioId) return TIPO_ITEM_SERVICIO.servicio
  if (item.tipoConcepto === TIPO_CONCEPTO_BORRADOR.otroGasto) return TIPO_ITEM_SERVICIO.terceros
  return TIPO_ITEM_SERVICIO.manoDeObra
}

function configInicial(item: ItemBorradorTrabajoResponse): ConfigFila {
  const tipo = tipoInicialPara(item)
  const decimal = esCantidadDecimal(item.cantidad)
  return {
    seleccionado: item.estadoAplicacion === ESTADO_APLICACION_ITEM.pendiente,
    tipoItem: tipo,
    productoId: tipo === TIPO_ITEM_SERVICIO.repuesto ? item.productoId : null,
    servicioId: tipo === TIPO_ITEM_SERVICIO.servicio ? item.servicioId : null,
    descripcion: item.descripcion,
    // M-01: Si el técnico registró una cantidad decimal, no se redondea silenciosamente;
    // Gerencia debe confirmar explícitamente la cantidad entera oficial.
    cantidad: decimal ? null : Math.max(1, Math.trunc(item.cantidad)),
    precioUnitario:
      tipo === TIPO_ITEM_SERVICIO.repuesto
        ? (item.productoPrecioListaSoles ?? null)
        : tipo === TIPO_ITEM_SERVICIO.servicio
          ? (item.servicioPrecioSugerido ?? null)
          : null,
    precioIncluyeIgv: true,
    tipoAfectacionIgv:
      tipo === TIPO_ITEM_SERVICIO.servicio
        ? (item.servicioTipoAfectacionIgv ?? TIPO_AFECTACION_IGV.gravado)
        : TIPO_AFECTACION_IGV.gravado,
  }
}

function mapaInicial(borrador: BorradorTrabajoDetalleResponse): Record<string, ConfigFila> {
  const mapa: Record<string, ConfigFila> = {}
  for (const item of borrador.items) {
    mapa[item.id] = configInicial(item)
  }
  return mapa
}

type Props = {
  abierto: boolean
  borrador: BorradorTrabajoDetalleResponse | null
  onCerrar: () => void
}

function ContenidoAplicar({
  borrador,
  onCerrar,
}: Readonly<{ borrador: BorradorTrabajoDetalleResponse; onCerrar: () => void }>) {
  const aplicar = useAplicarBorradorAOrden()
  const productos = useProductos({ tipo: TIPO_PRODUCTO.repuesto })
  const servicios = useServicios()

  const [filas, setFilas] = useState<Record<string, ConfigFila>>(() => mapaInicial(borrador))
  const [observaciones, setObservaciones] = useState('')
  const [errorLocal, setErrorLocal] = useState<string | null>(null)

  const pendientes = borrador.items.filter((i) => i.estadoAplicacion === ESTADO_APLICACION_ITEM.pendiente)
  const seleccionados = pendientes.filter((i) => filas[i.id]?.seleccionado)

  const editar = (id: string, cambios: Partial<ConfigFila>) => {
    setFilas((prev) => ({ ...prev, [id]: { ...prev[id], ...cambios } }))
  }

  // A-02: Al cambiar el tipo oficial en la OS, limpiar identificadores, precios y afectación incompatibles.
  const cambiarTipo = (item: ItemBorradorTrabajoResponse, nuevoTipo: TipoItemServicio) => {
    if (nuevoTipo === TIPO_ITEM_SERVICIO.repuesto) {
      const prodId = item.productoId ?? null
      const prod = prodId ? (productos.data ?? []).find((p) => p.id === prodId) : undefined
      editar(item.id, {
        tipoItem: nuevoTipo,
        productoId: prodId,
        servicioId: null,
        descripcion: prod?.nombre ?? item.descripcion,
        precioUnitario: prod
          ? (precioListaSoles(prod) ?? null)
          : prodId
            ? (item.productoPrecioListaSoles ?? null)
            : null,
        precioIncluyeIgv: true,
        tipoAfectacionIgv: TIPO_AFECTACION_IGV.gravado,
      })
      return
    }

    if (nuevoTipo === TIPO_ITEM_SERVICIO.servicio) {
      const servId = item.servicioId ?? null
      const serv = servId ? (servicios.data ?? []).find((s) => s.id === servId) : undefined
      editar(item.id, {
        tipoItem: nuevoTipo,
        productoId: null,
        servicioId: servId,
        descripcion: serv?.nombre ?? item.descripcion,
        precioUnitario: serv ? serv.precioSugerido : servId ? (item.servicioPrecioSugerido ?? null) : null,
        precioIncluyeIgv: true,
        tipoAfectacionIgv: serv?.tipoAfectacionIgv ?? item.servicioTipoAfectacionIgv ?? TIPO_AFECTACION_IGV.gravado,
      })
      return
    }

    editar(item.id, {
      tipoItem: nuevoTipo,
      productoId: null,
      servicioId: null,
      descripcion: item.descripcion,
      precioUnitario: null,
      precioIncluyeIgv: true,
      tipoAfectacionIgv: TIPO_AFECTACION_IGV.gravado,
    })
  }

  const confirmar = async () => {
    setErrorLocal(null)
    if (seleccionados.length === 0) {
      setErrorLocal('Selecciona al menos un concepto pendiente para pasar a limpio.')
      return
    }

    const itemsPayload: ItemAplicarBorradorRequest[] = []
    for (const item of seleccionados) {
      const cfg = filas[item.id]
      if (cfg.cantidad == null || !Number.isInteger(cfg.cantidad) || cfg.cantidad <= 0) {
        setErrorLocal(
          esCantidadDecimal(item.cantidad)
            ? `«${item.descripcion}» tiene cantidad decimal (${item.cantidad} ${item.unidadMedida}): indica explícitamente una cantidad oficial entera mayor a 0.`
            : `Indica una cantidad entera mayor a 0 para «${item.descripcion}».`,
        )
        return
      }
      if (cfg.tipoItem === TIPO_ITEM_SERVICIO.repuesto && !cfg.productoId) {
        setErrorLocal(
          `Selecciona el repuesto de inventario para «${item.descripcion}» o cámbialo a Mano de obra / Terceros.`,
        )
        return
      }
      if (cfg.tipoItem === TIPO_ITEM_SERVICIO.servicio && !cfg.servicioId) {
        setErrorLocal(`Selecciona el servicio del catálogo para «${item.descripcion}» o cámbialo a Mano de obra.`)
        return
      }
      const esManual =
        cfg.tipoItem === TIPO_ITEM_SERVICIO.manoDeObra || cfg.tipoItem === TIPO_ITEM_SERVICIO.terceros
      if (esManual && (cfg.precioUnitario == null || cfg.precioUnitario < 0)) {
        setErrorLocal(`Indica el precio unitario oficial para «${item.descripcion}».`)
        return
      }
      const gravada = esAfectacionGravada(cfg.tipoAfectacionIgv)

      itemsPayload.push({
        itemBorradorId: item.id,
        tipoItem: cfg.tipoItem,
        productoId: cfg.tipoItem === TIPO_ITEM_SERVICIO.repuesto ? cfg.productoId : null,
        servicioId: cfg.tipoItem === TIPO_ITEM_SERVICIO.servicio ? cfg.servicioId : null,
        descripcion: cfg.descripcion.trim() || item.descripcion,
        cantidad: Math.trunc(cfg.cantidad),
        precioUnitario: cfg.precioUnitario,
        precioIncluyeIgv: esManual && gravada ? cfg.precioIncluyeIgv : null,
        tipoAfectacionIgv: cfg.tipoAfectacionIgv,
      })
    }

    try {
      await aplicar.mutateAsync({
        borradorId: borrador.id,
        datos: {
          items: itemsPayload,
          observaciones: observaciones.trim() || null,
        },
      })
      onCerrar()
    } catch {
      // AvisoError muestra el error devuelto por la API.
    }
  }

  return (
    <Modal
      title={`Pasar a limpio en la OS ${borrador.numeroOrden ?? ''} · Borrador #${borrador.numeroSecuencia}`}
      open
      onCancel={onCerrar}
      onOk={() => void confirmar()}
      okText={`Aplicar a la OS (${seleccionados.length})`}
      cancelText="Cancelar"
      confirmLoading={aplicar.isPending}
      okButtonProps={{ disabled: seleccionados.length === 0 }}
      width={940}
      destroyOnHidden
    >
      <AvisoError error={errorLocal ? new Error(errorLocal) : aplicar.error} />
      <p className="texto-secundario" style={{ marginTop: 0 }}>
        Los conceptos seleccionados se incorporan a la OS usando las reglas oficiales de stock, precios e IGV. Esta acción
        no modifica precios del catálogo.
      </p>

      <div style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
        {borrador.items.map((item) => {
          const yaAplicado = item.estadoAplicacion === ESTADO_APLICACION_ITEM.aplicadoAOrden
          const cfg = filas[item.id] ?? configInicial(item)
          const esManual =
            cfg.tipoItem === TIPO_ITEM_SERVICIO.manoDeObra || cfg.tipoItem === TIPO_ITEM_SERVICIO.terceros
          const esDecimal = esCantidadDecimal(item.cantidad)
          const gravada = esAfectacionGravada(cfg.tipoAfectacionIgv)

          const productoElegido = cfg.productoId
            ? (productos.data ?? []).find((p) => p.id === cfg.productoId)
            : undefined
          const servicioElegido = cfg.servicioId
            ? (servicios.data ?? []).find((s) => s.id === cfg.servicioId)
            : undefined

          // A-02: Refleja exactamente la regla del backend: Repuesto y Servicio siguen su flag de catálogo.
          const precioConIgv: boolean | null =
            cfg.tipoItem === TIPO_ITEM_SERVICIO.repuesto
              ? (productoElegido?.precioIncluyeIgv ??
                (cfg.productoId && cfg.productoId === item.productoId ? item.productoPrecioIncluyeIgv : null))
              : cfg.tipoItem === TIPO_ITEM_SERVICIO.servicio
                ? (servicioElegido?.precioIncluyeIgv ??
                  (cfg.servicioId && cfg.servicioId === item.servicioId ? item.servicioPrecioIncluyeIgv : null))
                : cfg.precioIncluyeIgv

          const etiquetaPrecio = !gravada
            ? 'Precio unitario oficial (S/)'
            : precioConIgv === true
              ? 'Precio unitario oficial (S/, con IGV)'
              : precioConIgv === false
                ? 'Precio unitario oficial (S/, sin IGV)'
                : 'Precio unitario oficial (S/)'

          const detalleIgvCatalogo =
            !esManual && gravada && precioConIgv !== null
              ? precioConIgv
                ? `Catálogo con IGV incluido${
                    productoElegido
                      ? ` (${textoPrecioLista(productoElegido)})`
                      : servicioElegido
                        ? ` (${textoPrecioServicio(servicioElegido)})`
                        : ''
                  }.`
                : `Catálogo sin IGV: el sistema sumará IGV al cobrar${
                    productoElegido
                      ? ` (${textoPrecioLista(productoElegido)})`
                      : servicioElegido
                        ? ` (${textoPrecioServicio(servicioElegido)})`
                        : ''
                  }.`
              : null

          const etiquetaDecimal = `${item.cantidad} ${item.unidadMedida}`

          return (
            <div key={item.id} className="panel-formulario" style={{ padding: 12, opacity: yaAplicado ? 0.65 : 1 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', gap: 8 }}>
                <Checkbox
                  checked={yaAplicado ? false : cfg.seleccionado}
                  disabled={yaAplicado}
                  onChange={(e) => editar(item.id, { seleccionado: e.target.checked })}
                >
                  <strong>{item.descripcion}</strong> · {etiquetaDecimal}
                </Checkbox>
                <div>
                  {yaAplicado ? (
                    <Tag color="green">Ya aplicado a la OS</Tag>
                  ) : (
                    <Tag>{item.tipoConceptoNombre}</Tag>
                  )}
                  {item.requiereRevisionPrecio && (
                    <Tag color={item.precioRevisado ? 'blue' : 'orange'}>
                      {item.precioRevisado ? 'Precio revisado' : 'Alerta de precio'}
                    </Tag>
                  )}
                </div>
              </div>

              {item.requiereRevisionPrecio && (
                <div className="texto-secundario" style={{ marginTop: 4 }}>
                  Nota de precio del técnico: actual{' '}
                  {item.precioActualReferencia != null ? soles(item.precioActualReferencia) : '—'} · sugerido{' '}
                  {item.precioSugerido != null ? soles(item.precioSugerido) : '—'} · {item.motivoRevisionPrecio}
                </div>
              )}

              {!yaAplicado && cfg.seleccionado && esDecimal && (
                <Alert
                  type="warning"
                  showIcon
                  style={{ marginTop: 10 }}
                  title={`Cantidad decimal registrada por el técnico (${etiquetaDecimal}). Las líneas oficiales de la OS solo admiten enteros: ingresa explícitamente la cantidad entera a aplicar y verifica el precio o la descripción.`}
                  action={
                    <Button
                      size="small"
                      onClick={() => {
                        const nota = `(${etiquetaDecimal})`
                        const descActual = cfg.descripcion.trim() || item.descripcion
                        const nuevaDesc = descActual.includes(nota) ? descActual : `${descActual} ${nota}`
                        editar(item.id, { cantidad: 1, descripcion: nuevaDesc })
                      }}
                    >
                      Usar 1 y anotar {etiquetaDecimal}
                    </Button>
                  }
                />
              )}

              {!yaAplicado && cfg.seleccionado && (
                <div className="formulario-grid" style={{ marginTop: 10 }}>
                  <div>
                    <label htmlFor={`aplicar-tipo-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                      Tipo oficial en OS
                    </label>
                    <Select<TipoItemServicio>
                      id={`aplicar-tipo-${item.id}`}
                      value={cfg.tipoItem}
                      style={{ width: '100%' }}
                      options={[
                        { value: TIPO_ITEM_SERVICIO.repuesto, label: 'Repuesto (descuenta stock)' },
                        { value: TIPO_ITEM_SERVICIO.servicio, label: 'Servicio de catálogo' },
                        { value: TIPO_ITEM_SERVICIO.manoDeObra, label: 'Mano de obra' },
                        { value: TIPO_ITEM_SERVICIO.terceros, label: 'Terceros / gasto' },
                      ]}
                      onChange={(tipo) => cambiarTipo(item, tipo)}
                    />
                  </div>

                  {cfg.tipoItem === TIPO_ITEM_SERVICIO.repuesto && (
                    <div>
                      <label htmlFor={`aplicar-prod-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                        Producto de inventario *
                      </label>
                      <Select
                        id={`aplicar-prod-${item.id}`}
                        showSearch={{ optionFilterProp: 'label' }}
                        value={cfg.productoId ?? undefined}
                        placeholder="Seleccionar repuesto"
                        style={{ width: '100%' }}
                        options={(productos.data ?? []).map((p) => ({
                          value: p.id,
                          label: `${p.codigo} · ${p.nombre} · ${textoPrecioLista(p)} · stock ${p.stockActual}`,
                        }))}
                        onChange={(pId) => {
                          const p = (productos.data ?? []).find((x) => x.id === pId)
                          editar(item.id, {
                            productoId: pId,
                            descripcion: p?.nombre ?? item.descripcion,
                            precioUnitario: p ? (precioListaSoles(p) ?? null) : null,
                            tipoAfectacionIgv: TIPO_AFECTACION_IGV.gravado,
                          })
                        }}
                      />
                    </div>
                  )}

                  {cfg.tipoItem === TIPO_ITEM_SERVICIO.servicio && (
                    <div>
                      <label htmlFor={`aplicar-serv-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                        Servicio de catálogo *
                      </label>
                      <Select
                        id={`aplicar-serv-${item.id}`}
                        showSearch={{ optionFilterProp: 'label' }}
                        value={cfg.servicioId ?? undefined}
                        placeholder="Seleccionar servicio"
                        style={{ width: '100%' }}
                        options={(servicios.data ?? []).map((s) => ({
                          value: s.id,
                          label: `${s.nombre} · ${textoPrecioServicio(s)}`,
                        }))}
                        onChange={(sId) => {
                          const s = (servicios.data ?? []).find((x) => x.id === sId)
                          editar(item.id, {
                            servicioId: sId,
                            descripcion: s?.nombre ?? item.descripcion,
                            precioUnitario: s?.precioSugerido ?? null,
                            tipoAfectacionIgv: s?.tipoAfectacionIgv ?? TIPO_AFECTACION_IGV.gravado,
                          })
                        }}
                      />
                    </div>
                  )}

                  {esManual && (
                    <div>
                      <label htmlFor={`aplicar-desc-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                        Descripción en la OS *
                      </label>
                      <Input
                        id={`aplicar-desc-${item.id}`}
                        value={cfg.descripcion}
                        onChange={(e) => editar(item.id, { descripcion: e.target.value })}
                      />
                    </div>
                  )}

                  <div>
                    <label htmlFor={`aplicar-cant-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                      Cantidad oficial (entero) *{' '}
                      {esDecimal ? `(técnico anotó ${etiquetaDecimal})` : ''}
                    </label>
                    <InputNumber
                      id={`aplicar-cant-${item.id}`}
                      min={1}
                      precision={0}
                      status={esDecimal && cfg.cantidad == null ? 'warning' : undefined}
                      placeholder={esDecimal ? 'Confirmar entero' : undefined}
                      style={{ width: '100%' }}
                      value={cfg.cantidad ?? undefined}
                      onChange={(v) => editar(item.id, { cantidad: v == null ? null : Number(v) })}
                    />
                  </div>

                  <div>
                    <label htmlFor={`aplicar-prec-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                      {etiquetaPrecio} {esManual ? '*' : '(opcional: usa lista)'}
                    </label>
                    <InputNumber
                      id={`aplicar-prec-${item.id}`}
                      min={0}
                      step={0.5}
                      precision={2}
                      style={{ width: '100%' }}
                      value={cfg.precioUnitario ?? undefined}
                      onChange={(v) => editar(item.id, { precioUnitario: v == null ? null : Number(v) })}
                    />
                    {detalleIgvCatalogo && (
                      <div className="texto-secundario" style={{ marginTop: 4 }}>
                        {detalleIgvCatalogo}
                      </div>
                    )}
                  </div>

                  <div>
                    <label htmlFor={`aplicar-igv-${item.id}`} style={{ display: 'block', marginBottom: 4 }}>
                      Afectación IGV
                    </label>
                    <Select
                      id={`aplicar-igv-${item.id}`}
                      value={cfg.tipoAfectacionIgv}
                      options={opcionesAfectacionIgv}
                      style={{ width: '100%' }}
                      onChange={(val) => editar(item.id, { tipoAfectacionIgv: val })}
                    />
                  </div>

                  {esManual && gravada && (
                    <div style={{ display: 'flex', alignItems: 'flex-end', paddingBottom: 6 }}>
                      <Checkbox
                        checked={cfg.precioIncluyeIgv}
                        onChange={(e) => editar(item.id, { precioIncluyeIgv: e.target.checked })}
                      >
                        Precio incluye IGV
                      </Checkbox>
                    </div>
                  )}
                </div>
              )}
            </div>
          )
        })}
      </div>

      <div style={{ marginTop: 14 }}>
        <label htmlFor="aplicar-obs" style={{ display: 'block', marginBottom: 4 }}>
          Nota de aplicación (opcional)
        </label>
        <Input
          id="aplicar-obs"
          maxLength={500}
          value={observaciones}
          onChange={(e) => setObservaciones(e.target.value)}
          placeholder="Comentario para el historial de auditoría"
        />
      </div>
    </Modal>
  )
}

export function ModalAplicarBorradorOrden({ abierto, borrador, onCerrar }: Readonly<Props>) {
  if (!abierto || !borrador) return null
  return <ContenidoAplicar key={borrador.id} borrador={borrador} onCerrar={onCerrar} />
}

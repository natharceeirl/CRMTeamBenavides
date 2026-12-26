import { useState } from 'react'
import { Button, Checkbox, Input, InputNumber, Modal, Select, Space } from 'antd'
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons'
import { TIPO_PRODUCTO, useProductos } from '../api/inventario'
import { useServicios } from '../api/servicios'
import {
  opcionesTipoConceptoBorrador,
  TIPO_CONCEPTO_BORRADOR,
  useActualizarBorrador,
  useCrearBorrador,
} from '../api/borradores'
import type {
  BorradorTrabajoDetalleResponse,
  ItemBorradorTrabajoRequest,
  TipoConceptoBorrador,
} from '../api/tipos'
import { precioListaSoles, textoPrecioLista, textoPrecioServicio } from '../utils/precios'
import { AvisoError } from './AvisoError'

type FilaBorrador = {
  clave: string
  tipoConcepto: TipoConceptoBorrador
  productoId: string | null
  servicioId: string | null
  descripcion: string
  cantidad: number
  unidadMedida: string
  observaciones: string
  requiereRevisionPrecio: boolean
  precioActualReferencia: number | null
  precioSugerido: number | null
  motivoRevisionPrecio: string
}

const nuevaFila = (tipo: TipoConceptoBorrador = TIPO_CONCEPTO_BORRADOR.repuesto): FilaBorrador => ({
  clave: `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`,
  tipoConcepto: tipo,
  productoId: null,
  servicioId: null,
  descripcion: '',
  cantidad: 1,
  unidadMedida: 'UND',
  observaciones: '',
  requiereRevisionPrecio: false,
  precioActualReferencia: null,
  precioSugerido: null,
  motivoRevisionPrecio: '',
})

function filasIniciales(borrador?: BorradorTrabajoDetalleResponse | null): FilaBorrador[] {
  if (!borrador || borrador.items.length === 0) return [nuevaFila()]
  return borrador.items.map((item) => ({
    clave: item.id,
    tipoConcepto: item.tipoConcepto,
    productoId: item.productoId,
    servicioId: item.servicioId,
    descripcion: item.descripcion,
    cantidad: item.cantidad,
    unidadMedida: item.unidadMedida || 'UND',
    observaciones: item.observaciones ?? '',
    requiereRevisionPrecio: item.requiereRevisionPrecio,
    precioActualReferencia: item.precioActualReferencia,
    precioSugerido: item.precioSugerido,
    motivoRevisionPrecio: item.motivoRevisionPrecio ?? '',
  }))
}

type Props = {
  abierto: boolean
  ordenId: string
  borrador?: BorradorTrabajoDetalleResponse | null
  onCerrar: () => void
}

function ContenidoBorrador({
  ordenId,
  borrador,
  onCerrar,
}: Readonly<{ ordenId: string; borrador?: BorradorTrabajoDetalleResponse | null; onCerrar: () => void }>) {
  const crear = useCrearBorrador()
  const actualizar = useActualizarBorrador()
  const productos = useProductos({ tipo: TIPO_PRODUCTO.repuesto })
  const servicios = useServicios()

  const [titulo, setTitulo] = useState(borrador?.titulo ?? '')
  const [observacionesTecnicas, setObservacionesTecnicas] = useState(borrador?.observacionesTecnicas ?? '')
  const [filas, setFilas] = useState<FilaBorrador[]>(() => filasIniciales(borrador))
  const [errorLocal, setErrorLocal] = useState<string | null>(null)

  const editarFila = (clave: string, cambios: Partial<FilaBorrador>) => {
    setFilas((actuales) => actuales.map((fila) => (fila.clave === clave ? { ...fila, ...cambios } : fila)))
  }

  const quitarFila = (clave: string) => {
    setFilas((actuales) => actuales.filter((fila) => fila.clave !== clave))
  }

  const validarYConstruirItems = (enviarARevision: boolean): ItemBorradorTrabajoRequest[] | null => {
    setErrorLocal(null)
    const items: ItemBorradorTrabajoRequest[] = []

    for (let idx = 0; idx < filas.length; idx++) {
      const fila = filas[idx]
      const desc = fila.descripcion.trim()
      if (!desc) {
        setErrorLocal(`El concepto #${idx + 1} requiere una descripción.`)
        return null
      }
      if (!fila.cantidad || fila.cantidad <= 0) {
        setErrorLocal(`El concepto «${desc}» debe tener una cantidad mayor a 0.`)
        return null
      }
      const pideRevision = fila.requiereRevisionPrecio || fila.precioSugerido != null
      if (pideRevision && !fila.motivoRevisionPrecio.trim()) {
        setErrorLocal(`Indica el motivo de revisión de precio en «${desc}».`)
        return null
      }
      items.push({
        tipoConcepto: fila.tipoConcepto,
        productoId: fila.productoId,
        servicioId: fila.servicioId,
        descripcion: desc,
        cantidad: fila.cantidad,
        unidadMedida: fila.unidadMedida.trim() || 'UND',
        observaciones: fila.observaciones.trim() || null,
        requiereRevisionPrecio: pideRevision,
        precioActualReferencia: fila.precioActualReferencia,
        precioSugerido: fila.precioSugerido,
        motivoRevisionPrecio: pideRevision ? fila.motivoRevisionPrecio.trim() : null,
      })
    }

    if (enviarARevision && items.length === 0 && !observacionesTecnicas.trim()) {
      setErrorLocal('Para enviar a revisión debes registrar al menos un concepto o una observación técnica.')
      return null
    }

    return items
  }

  const guardar = async (enviarARevision: boolean) => {
    const items = validarYConstruirItems(enviarARevision)
    if (!items) return

    const cuerpo = {
      titulo: titulo.trim() || null,
      observacionesTecnicas: observacionesTecnicas.trim() || null,
      items,
      enviarARevision,
    }

    try {
      if (borrador) {
        await actualizar.mutateAsync({ ordenId, borradorId: borrador.id, datos: cuerpo })
      } else {
        await crear.mutateAsync({ ordenId, datos: cuerpo })
      }
      onCerrar()
    } catch {
      // AvisoError muestra el error devuelto por la API.
    }
  }

  const guardando = crear.isPending || actualizar.isPending
  const opcionesProductos = (productos.data ?? []).map((p) => ({
    value: p.id,
    label: `${p.codigo} · ${p.nombre} · ${textoPrecioLista(p)} (stock ${p.stockActual})`,
  }))
  const opcionesServicios = (servicios.data ?? []).map((s) => ({
    value: s.id,
    label: `${s.nombre} · ${textoPrecioServicio(s)}`,
  }))

  return (
    <Modal
      title={borrador ? `Editar borrador #${borrador.numeroSecuencia}` : 'Nuevo borrador técnico'}
      open
      onCancel={onCerrar}
      width={920}
      destroyOnHidden
      footer={
        <Space wrap>
          <Button onClick={onCerrar} disabled={guardando}>
            Cancelar
          </Button>
          <Button onClick={() => void guardar(false)} loading={guardando}>
            Guardar borrador
          </Button>
          <Button type="primary" onClick={() => void guardar(true)} loading={guardando}>
            Guardar y enviar a revisión
          </Button>
        </Space>
      }
    >
      <AvisoError error={errorLocal ? new Error(errorLocal) : (crear.error ?? actualizar.error)} />
      <p className="texto-secundario" style={{ marginTop: 0, marginBottom: 16 }}>
        Este borrador es informativo para Gerencia/Admin: no descuenta stock ni modifica los importes o precios oficiales
        de la orden.
      </p>

      <div className="formulario-grid" style={{ marginBottom: 16 }}>
        <div>
          <label htmlFor="borrador-titulo" style={{ display: 'block', marginBottom: 6, fontWeight: 500 }}>
            Título o resumen corto (opcional)
          </label>
          <Input
            id="borrador-titulo"
            maxLength={200}
            value={titulo}
            onChange={(e) => setTitulo(e.target.value)}
            placeholder="Ej. Repuestos y trabajos adicionales del motor"
          />
        </div>
        <div className="ancho-completo">
          <label htmlFor="borrador-observaciones" style={{ display: 'block', marginBottom: 6, fontWeight: 500 }}>
            Observaciones técnicas generales
          </label>
          <Input.TextArea
            id="borrador-observaciones"
            rows={2}
            maxLength={2000}
            value={observacionesTecnicas}
            onChange={(e) => setObservacionesTecnicas(e.target.value)}
            placeholder="Hallazgos, condiciones de piezas, gastos externos o notas para Gerencia"
          />
        </div>
      </div>

      <div className="seccion-titulo" style={{ marginBottom: 12 }}>
        <h3 style={{ margin: 0 }}>Conceptos registrados ({filas.length})</h3>
        <Button icon={<PlusOutlined />} onClick={() => setFilas((prev) => [...prev, nuevaFila()])}>
          Agregar concepto
        </Button>
      </div>

      {filas.length === 0 && (
        <p className="texto-secundario">Sin conceptos todavía. Puedes agregar ítems o enviar solo observaciones técnicas.</p>
      )}

      <div style={{ display: 'flex', flexDirection: 'column', gap: 14 }}>
        {filas.map((fila, indice) => {
          const admiteProducto =
            fila.tipoConcepto === TIPO_CONCEPTO_BORRADOR.repuesto ||
            fila.tipoConcepto === TIPO_CONCEPTO_BORRADOR.materialConsumible
          const admiteServicio = fila.tipoConcepto === TIPO_CONCEPTO_BORRADOR.servicioCatalogo

          return (
            <div key={fila.clave} className="panel-formulario" style={{ padding: 14 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 10 }}>
                <strong>Concepto #{indice + 1}</strong>
                <Button
                  type="text"
                  danger
                  size="small"
                  icon={<DeleteOutlined />}
                  onClick={() => quitarFila(fila.clave)}
                >
                  Quitar
                </Button>
              </div>

              <div className="formulario-grid">
                <div>
                  <label htmlFor={`tipo-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                    Tipo
                  </label>
                  <Select<TipoConceptoBorrador>
                    id={`tipo-${fila.clave}`}
                    value={fila.tipoConcepto}
                    options={opcionesTipoConceptoBorrador}
                    style={{ width: '100%' }}
                    onChange={(tipo) =>
                      editarFila(fila.clave, {
                        tipoConcepto: tipo,
                        productoId:
                          tipo === TIPO_CONCEPTO_BORRADOR.repuesto || tipo === TIPO_CONCEPTO_BORRADOR.materialConsumible
                            ? fila.productoId
                            : null,
                        servicioId: tipo === TIPO_CONCEPTO_BORRADOR.servicioCatalogo ? fila.servicioId : null,
                      })
                    }
                  />
                </div>

                {admiteProducto && (
                  <div>
                    <label htmlFor={`prod-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                      Repuesto del catálogo (opcional)
                    </label>
                    <Select
                      id={`prod-${fila.clave}`}
                      allowClear
                      showSearch={{ optionFilterProp: 'label' }}
                      loading={productos.isPending}
                      placeholder="Elegir del catálogo o dejar libre"
                      value={fila.productoId ?? undefined}
                      options={opcionesProductos}
                      style={{ width: '100%' }}
                      onChange={(prodId) => {
                        const prod = (productos.data ?? []).find((p) => p.id === prodId)
                        editarFila(fila.clave, {
                          productoId: prodId ?? null,
                          descripcion: prod ? prod.nombre : fila.descripcion,
                          unidadMedida: prod?.unidad || fila.unidadMedida,
                          precioActualReferencia: prod ? (precioListaSoles(prod) ?? null) : null,
                        })
                      }}
                    />
                  </div>
                )}

                {admiteServicio && (
                  <div>
                    <label htmlFor={`serv-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                      Servicio del catálogo (opcional)
                    </label>
                    <Select
                      id={`serv-${fila.clave}`}
                      allowClear
                      showSearch={{ optionFilterProp: 'label' }}
                      loading={servicios.isPending}
                      placeholder="Elegir del catálogo o dejar libre"
                      value={fila.servicioId ?? undefined}
                      options={opcionesServicios}
                      style={{ width: '100%' }}
                      onChange={(servId) => {
                        const serv = (servicios.data ?? []).find((s) => s.id === servId)
                        editarFila(fila.clave, {
                          servicioId: servId ?? null,
                          descripcion: serv ? serv.nombre : fila.descripcion,
                          unidadMedida: 'SERV',
                          precioActualReferencia: serv ? serv.precioSugerido : null,
                        })
                      }}
                    />
                  </div>
                )}

                <div className="ancho-completo">
                  <label htmlFor={`desc-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                    Descripción *
                  </label>
                  <Input
                    id={`desc-${fila.clave}`}
                    maxLength={300}
                    value={fila.descripcion}
                    onChange={(e) => editarFila(fila.clave, { descripcion: e.target.value })}
                    placeholder="Ej. Aceite 10W-40 a granel, perno de culata, tornería de bocina…"
                  />
                </div>

                <div>
                  <label htmlFor={`cant-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                    Cantidad (admite decimales) *
                  </label>
                  <InputNumber
                    id={`cant-${fila.clave}`}
                    min={0.001}
                    step={0.5}
                    precision={3}
                    style={{ width: '100%' }}
                    value={fila.cantidad}
                    onChange={(val) => editarFila(fila.clave, { cantidad: Number(val ?? 0) })}
                  />
                </div>

                <div>
                  <label htmlFor={`und-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                    Unidad de medida
                  </label>
                  <Input
                    id={`und-${fila.clave}`}
                    maxLength={30}
                    value={fila.unidadMedida}
                    onChange={(e) => editarFila(fila.clave, { unidadMedida: e.target.value })}
                    placeholder="UND, L, ML, M, JGO, SERV…"
                  />
                </div>

                <div className="ancho-completo">
                  <label htmlFor={`obs-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                    Observaciones del concepto
                  </label>
                  <Input
                    id={`obs-${fila.clave}`}
                    maxLength={500}
                    value={fila.observaciones}
                    onChange={(e) => editarFila(fila.clave, { observaciones: e.target.value })}
                    placeholder="Detalle adicional, marca, ubicación o comentario"
                  />
                </div>

                <div className="ancho-completo">
                  <Checkbox
                    checked={fila.requiereRevisionPrecio}
                    onChange={(e) =>
                      editarFila(fila.clave, {
                        requiereRevisionPrecio: e.target.checked,
                        ...(!e.target.checked ? { precioSugerido: null, motivoRevisionPrecio: '' } : {}),
                      })
                    }
                  >
                    Solicitar revisión de precio a Gerencia/Admin (informativo)
                  </Checkbox>
                </div>

                {fila.requiereRevisionPrecio && (
                  <>
                    <div>
                      <label htmlFor={`pact-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                        Precio actual conocido (S/)
                      </label>
                      <InputNumber
                        id={`pact-${fila.clave}`}
                        min={0}
                        step={0.5}
                        precision={2}
                        style={{ width: '100%' }}
                        value={fila.precioActualReferencia ?? undefined}
                        placeholder="Opcional"
                        onChange={(val) =>
                          editarFila(fila.clave, { precioActualReferencia: val == null ? null : Number(val) })
                        }
                      />
                    </div>
                    <div>
                      <label htmlFor={`psug-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                        Precio sugerido u observado (S/)
                      </label>
                      <InputNumber
                        id={`psug-${fila.clave}`}
                        min={0}
                        step={0.5}
                        precision={2}
                        style={{ width: '100%' }}
                        value={fila.precioSugerido ?? undefined}
                        placeholder="Ej. 55.00"
                        onChange={(val) => editarFila(fila.clave, { precioSugerido: val == null ? null : Number(val) })}
                      />
                    </div>
                    <div className="ancho-completo">
                      <label htmlFor={`mot-${fila.clave}`} style={{ display: 'block', marginBottom: 4 }}>
                        Motivo de revisión del precio *
                      </label>
                      <Input
                        id={`mot-${fila.clave}`}
                        maxLength={500}
                        value={fila.motivoRevisionPrecio}
                        onChange={(e) => editarFila(fila.clave, { motivoRevisionPrecio: e.target.value })}
                        placeholder="Ej. Precio del proveedor subió / precio de lista desactualizado"
                      />
                    </div>
                  </>
                )}
              </div>
            </div>
          )
        })}
      </div>
    </Modal>
  )
}

export function ModalBorradorTecnico({ abierto, ordenId, borrador, onCerrar }: Readonly<Props>) {
  if (!abierto) return null
  return <ContenidoBorrador key={borrador?.id ?? 'nuevo'} ordenId={ordenId} borrador={borrador} onCerrar={onCerrar} />
}

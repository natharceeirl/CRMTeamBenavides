// @vitest-environment jsdom
import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { apiFalsa, montar, usuarioConSesion } from '../test/pantalla'
import type {
  BorradorTrabajoDetalleResponse,
  FormatoAtencionResponse,
  OrdenServicioDetalleResponse,
} from '../api/tipos'
import { motivoBloqueoAplicarBorrador } from '../api/borradores'
import { htmlFormatoAtencion } from '../utils/formatoAtencion'
import { OrdenDetallePage } from '../pages/OrdenDetallePage'
import { AprobacionesPage } from '../pages/AprobacionesPage'
import { ModalAplicarBorradorOrden } from './ModalAplicarBorradorOrden'
import { ModalFormatoAtencion } from './ModalFormatoAtencion'

const ordenBase: OrdenServicioDetalleResponse = {
  id: 'os-1',
  vehiculoId: 'v1',
  vehiculoPlaca: 'BOR-101',
  vehiculoMarca: 'Yamaha',
  vehiculoModelo: 'R15',
  vehiculoAnio: 2025,
  vehiculoKilometraje: 3200,
  vehiculoColor: 'Azul',
  clienteId: 'c1',
  clienteNombre: 'Mario Vargas',
  clienteTelefono: '999888777',
  clienteDocumentoIdentidad: '40112233',
  tecnicoAsignadoId: 'u1',
  tecnicoNombre: 'Técnico Uno',
  estado: 'EnProceso',
  estadoId: 3,
  fechaCreacion: '2026-12-20T10:00:00Z',
  fechaApertura: '2026-12-20T10:00:00Z',
  fechaCierre: null,
  diagnostico: 'Fuga en retén',
  observaciones: null,
  activo: true,
  detalles: [
    {
      id: 'det-1',
      productoId: null,
      productoCodigo: null,
      servicioId: null,
      servicioNombre: null,
      tipoItem: 2,
      tipoItemNombre: 'ManoDeObra',
      descripcion: 'Diagnóstico inicial',
      cantidad: 1,
      precioUnitario: 84.75,
      precioUnitarioConIgv: 100,
      subtotal: 84.75,
      costoUnitarioHistorico: 0,
      tipoAfectacionIgv: 0,
      tipoAfectacionIgvNombre: 'Gravado',
      subtotalGravado: 84.75,
      porcentajeIgvAplicado: 18,
      montoIgv: 15.25,
      total: 100,
      esRepuesto: false,
      valorReferencial: 0,
    },
  ],
  total: 100,
  numeroOrden: 'OS-002001',
  fechaIngreso: '2026-12-20T10:00:00Z',
  fechaEstimadaEntrega: null,
  fechaSalida: null,
  motivoFalla: 'Pérdida de aceite',
  solucion: null,
  tipoAtencion: 'MantenimientoCorrectivo',
  tipoAtencionId: 1,
  modalidadAtencion: 'EnTaller',
  modalidadAtencionId: 0,
  tipoFalla: null,
  tipoFallaId: null,
  kilometrajeIngreso: 3200,
  horasUsoIngreso: null,
  lecturaMedidorIngreso: 3200,
  subtotalGravado: 84.75,
  subtotalExonerado: 0,
  subtotalInafecto: 0,
  montoIgv: 15.25,
  estadoPresupuestoClienteId: 1,
  estadoPresupuestoCliente: 'Aprobado',
  fechaRespuestaCliente: null,
  observacionesPresupuestoCliente: null,
  estadoAprobacionGerenciaId: 0,
  estadoAprobacionGerencia: 'NoAplica',
  fechaAprobacionGerencia: null,
  usuarioAprobacionGerenciaId: null,
  usuarioAprobacionGerenciaNombre: null,
  observacionesAprobacionGerencia: null,
  tipoUnidad: 'Motocicleta',
  numeroSerieVIN: null,
  numeroMotor: null,
  historial: [],
  ventaId: null,
  comprobanteSerieNumero: null,
  tipoMedidor: 'Km',
  totalPagado: 0,
  saldo: 100,
  estadoPago: 'Pendiente',
  pagos: [],
  fechaEnvioPresupuesto: null,
  tiposAtencionIds: [1],
  subtotalGratuito: 0,
  reportarAYamaha: false,
  montoDescuentoVenta: 0,
  montoDescuentoBaseVenta: 0,
  montoDescuentoIgvVenta: 0,
  montoIgvVenta: null,
  totalVenta: null,
}

const borradorObservado: BorradorTrabajoDetalleResponse = {
  id: 'bor-1',
  ordenServicioId: 'os-1',
  numeroOrden: 'OS-002001',
  estadoOrden: 3,
  estadoOrdenNombre: 'EnProceso',
  clienteNombre: 'Mario Vargas',
  vehiculoResumen: 'Yamaha R15 · BOR-101',
  tecnicoAutorId: 'u1',
  tecnicoAutorNombre: 'Técnico Uno',
  numeroSecuencia: 1,
  titulo: 'Cambio de retén y aceite',
  observacionesTecnicas: 'Retén reseco, se usó aceite a granel',
  estado: 2,
  estadoNombre: 'Observado',
  fechaCreacion: '2026-12-20T12:00:00Z',
  fechaModificacion: '2026-12-20T13:00:00Z',
  fechaEnvioRevision: '2026-12-20T12:15:00Z',
  fechaRevision: '2026-12-20T13:00:00Z',
  usuarioRevisorId: 'ger-1',
  usuarioRevisorNombre: 'Gerente General',
  motivoRevision: 'Confirmar cantidad exacta en litros',
  totalItems: 1,
  itemsConAlertaPrecio: 1,
  itemsPrecioPendienteRevision: 1,
  itemsAplicados: 0,
  itemsPendientesAplicar: 1,
  ordenLiquidada: false,
  items: [
    {
      id: 'it-1',
      orden: 1,
      tipoConcepto: 1,
      tipoConceptoNombre: 'Material / consumible',
      productoId: null,
      productoCodigo: null,
      productoNombre: null,
      productoStockActual: null,
      productoPrecioListaSoles: null,
      productoPrecioIncluyeIgv: null,
      servicioId: null,
      servicioNombre: null,
      servicioPrecioSugerido: null,
      servicioPrecioIncluyeIgv: null,
      servicioTipoAfectacionIgv: null,
      descripcion: 'Aceite 10W-40 a granel',
      cantidad: 1.5,
      unidadMedida: 'L',
      observaciones: 'Relleno completo',
      requiereRevisionPrecio: true,
      precioActualReferencia: 40,
      precioSugerido: 48,
      motivoRevisionPrecio: 'Subió precio del bidón',
      precioRevisado: false,
      precioRevisadoPorId: null,
      precioRevisadoPorNombre: null,
      fechaPrecioRevisado: null,
      observacionRevisionPrecio: null,
      estadoAplicacion: 0,
      estadoAplicacionNombre: 'Pendiente',
      detalleServicioGeneradoId: null,
      aplicadoPorId: null,
      aplicadoPorNombre: null,
      fechaAplicacion: null,
    },
  ],
  historial: [
    {
      id: 'h-1',
      accion: 'Observado',
      estadoAnterior: 1,
      estadoAnteriorNombre: 'Enviado a revisión',
      estadoNuevo: 2,
      estadoNuevoNombre: 'Observado',
      usuarioId: 'ger-1',
      usuarioNombre: 'Gerente General',
      fecha: '2026-12-20T13:00:00Z',
      observaciones: 'Confirmar cantidad exacta en litros',
    },
  ],
}

describe('Borradores y notas del técnico (Frontend)', () => {
  it('el técnico no ve botones de edición directa de ítems oficiales, pero gestiona sus borradores y ve observaciones', async () => {
    const usuario = userEvent.setup()
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({
        roles: ['Tecnico'],
        permisos: [
          'ordenes.ver_asignadas',
          'ordenes.diagnostico',
          'ordenes.borradores_crear',
          'ordenes.cambiar_estado',
          'inventario.ver',
          'servicios.ver',
        ],
      }),
      'GET /ordenes-servicio/os-1': () => ordenBase,
      'GET /ordenes-servicio/os-1/borradores': () => [borradorObservado],
      'GET /productos': () => [],
      'GET /servicios': () => [],
      'POST /ordenes-servicio/os-1/borradores': () => ({ ...borradorObservado, id: 'bor-2', numeroSecuencia: 2, estado: 0 }),
    })

    montar(<OrdenDetallePage />, { ruta: '/ordenes/os-1', patron: '/ordenes/:id' })

    expect(await screen.findByText('Borradores y notas del técnico')).toBeTruthy()
    expect(await screen.findByText(/Confirmar cantidad exacta en litros/)).toBeTruthy()

    // Fase 5: el técnico no puede agregar, editar ni quitar ítems oficiales directamente
    expect(screen.queryByRole('button', { name: /Agregar ítem/i })).toBeNull()
    expect(screen.queryByRole('button', { name: /Agregar repuesto rápido/i })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Quitar' })).toBeNull()

    // Pero sí conserva Diagnóstico y puede crear un nuevo borrador con concepto libre y cantidad decimal
    expect(screen.getByRole('button', { name: 'Guardar diagnóstico' })).toBeTruthy()
    await usuario.click(screen.getByRole('button', { name: 'Nuevo borrador' }))

    const modal = await screen.findByRole('dialog')
    await usuario.type(within(modal).getByPlaceholderText(/Aceite 10W-40/), 'Limpieza de inyector')
    await usuario.click(within(modal).getByRole('button', { name: 'Guardar borrador' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'POST' && l.ruta === '/ordenes-servicio/os-1/borradores')).toBe(true),
    )
    const enviado = JSON.parse(
      String(llamadas.find((l) => l.metodo === 'POST' && l.ruta === '/ordenes-servicio/os-1/borradores')?.cuerpo),
    )
    expect(enviado.items[0]).toMatchObject({ descripcion: 'Limpieza de inyector', cantidad: 1 })
    expect(enviado.enviarARevision).toBe(false)
  }, 15_000)

  it('recepción conserva edición de ítems oficiales y no ve la sección de borradores técnicos', async () => {
    apiFalsa({
      ...usuarioConSesion({
        roles: ['Recepcion'],
        permisos: [
          'ordenes.ver_todas',
          'ordenes.editar',
          'ordenes.agregar_items',
          'precios.modificar',
        ],
      }),
      'GET /ordenes-servicio/os-1': () => ordenBase,
    })

    montar(<OrdenDetallePage />, { ruta: '/ordenes/os-1', patron: '/ordenes/:id' })

    expect(await screen.findByRole('button', { name: /Agregar ítem/i })).toBeTruthy()
    expect(screen.queryByText('Borradores y notas del técnico')).toBeNull()
  })

  it('Gerencia/Admin revisa y aprueba borradores desde Aprobaciones -> Revisión de borradores técnicos', async () => {
    const usuario = userEvent.setup()
    const enviado: BorradorTrabajoDetalleResponse = {
      ...borradorObservado,
      estado: 1,
      estadoNombre: 'Enviado a revisión',
      motivoRevision: null,
    }
    const { llamadas } = apiFalsa({
      ...usuarioConSesion({
        roles: ['Gerencia/Admin'],
      }),
      'GET /aprobaciones/pendientes': () => [],
      'GET /borradores-trabajo': () => [enviado],
      'GET /borradores-trabajo/bor-1': () => enviado,
      'GET /usuarios': () => [],
      'POST /borradores-trabajo/bor-1/revisar': () => ({ ...enviado, estado: 3, estadoNombre: 'Aprobado' }),
    })

    montar(<AprobacionesPage />, { ruta: '/aprobaciones?tab=borradores', patron: '/aprobaciones' })

    expect(await screen.findByText(/Revisión de borradores técnicos/i)).toBeTruthy()
    expect(await screen.findByText('OS-002001')).toBeTruthy()
    expect(screen.getByText('1 por revisar')).toBeTruthy()

    await usuario.click(screen.getByRole('button', { name: 'Revisar' }))
    const detalleModal = await screen.findByRole('dialog')
    expect(within(detalleModal).getByText('Aceite 10W-40 a granel')).toBeTruthy()

    await usuario.click(within(detalleModal).getByRole('button', { name: 'Aprobar borrador' }))
    const confirmModal = (await screen.findAllByRole('dialog')).at(-1)!
    await usuario.click(within(confirmModal).getByRole('button', { name: 'Aprobar' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'POST' && l.ruta === '/borradores-trabajo/bor-1/revisar')).toBe(true),
    )
    const body = JSON.parse(
      String(llamadas.find((l) => l.metodo === 'POST' && l.ruta === '/borradores-trabajo/bor-1/revisar')?.cuerpo),
    )
    expect(body).toEqual({ accion: 0, motivo: null })
  }, 15_000)

  it('A-02 y M-01: ModalAplicarBorradorOrden muestra IGV de catálogo, limpia estado al cambiar tipo y no redondea decimales en silencio', async () => {
    const usuario = userEvent.setup()
    const borradorAprobado: BorradorTrabajoDetalleResponse = {
      ...borradorObservado,
      estado: 3,
      estadoNombre: 'Aprobado',
      itemsAplicados: 0,
      itemsPendientesAplicar: 2,
      totalItems: 2,
      items: [
        {
          ...borradorObservado.items[0],
          id: 'it-rep-sin-igv',
          tipoConcepto: 0,
          tipoConceptoNombre: 'Repuesto',
          productoId: 'prod-1',
          productoCodigo: 'EMP-01',
          productoNombre: 'Empaquetadura sin IGV',
          productoStockActual: 8,
          productoPrecioListaSoles: 100,
          productoPrecioIncluyeIgv: false,
          descripcion: 'Empaquetadura sin IGV',
          cantidad: 2,
          unidadMedida: 'UND',
          requiereRevisionPrecio: false,
          precioActualReferencia: 100,
          precioSugerido: null,
          motivoRevisionPrecio: null,
        },
        {
          ...borradorObservado.items[0],
          id: 'it-decimal',
          orden: 2,
          descripcion: 'Aceite 10W-40 a granel',
          cantidad: 1.5,
          unidadMedida: 'L',
        },
      ],
    }

    const { llamadas } = apiFalsa({
      ...usuarioConSesion({ roles: ['Gerencia/Admin'] }),
      'GET /productos': () => [
        {
          id: 'prod-1',
          codigo: 'EMP-01',
          nombre: 'Empaquetadura sin IGV',
          descripcion: null,
          unidad: 'UND',
          precioVenta: 100,
          stockActual: 8,
          stockMinimo: 2,
          bajoStock: false,
          categoriaId: 'cat-1',
          categoriaNombre: 'Repuestos',
          activo: true,
          fechaCreacion: '2026-12-01T00:00:00Z',
          costo: 40,
          stockMinimoEfectivo: 2,
          marca: 'Yamaha',
          fotoUrl: null,
          monedaPrecio: 0,
          precioIncluyeIgv: false,
          precioListaSoles: 100,
          tipo: 'Repuesto',
          tipoId: 0,
        },
      ],
      'GET /servicios': () => [],
      'POST /borradores-trabajo/bor-1/aplicar-a-orden': () => ({
        borrador: { ...borradorAprobado, itemsAplicados: 2, itemsPendientesAplicar: 0 },
        detallesGenerados: [],
        cantidadAplicadosAhora: 2,
        cantidadPendientesRestantes: 0,
      }),
    })

    const onCerrar = vi.fn()
    montar(<ModalAplicarBorradorOrden abierto borrador={borradorAprobado} onCerrar={onCerrar} />)

    const dialog = await screen.findByRole('dialog')
    // A-02: indica explícitamente sin IGV para el repuesto con precioIncluyeIgv=false
    expect(within(dialog).getByText(/Precio unitario oficial \(S\/, sin IGV\)/)).toBeTruthy()
    expect(within(dialog).getByText(/Catálogo sin IGV: el sistema sumará IGV al cobrar/)).toBeTruthy()

    // M-01: alerta visible para cantidad decimal 1.5 L y NO permite aplicar con redondeo silencioso
    expect(within(dialog).getByText(/Cantidad decimal registrada por el técnico \(1\.5 L\)/)).toBeTruthy()
    await usuario.click(within(dialog).getByRole('button', { name: 'Aplicar a la OS (2)' }))
    expect(
      await within(dialog).findByText(/tiene cantidad decimal \(1\.5 L\): indica explícitamente una cantidad oficial entera/i),
    ).toBeTruthy()
    expect(llamadas.some((l) => l.metodo === 'POST')).toBe(false)

    // M-01: acción rápida asigna cantidad 1 y anota (1.5 L) en descripción
    await usuario.click(within(dialog).getByRole('button', { name: /Usar 1 y anotar 1\.5 L/ }))

    // A-02: cambiar el primer ítem de Repuesto a Mano de obra limpia precioUnitario (100) y productoId
    const selectTipo = within(dialog).getAllByLabelText('Tipo oficial en OS')[0]
    await usuario.click(selectTipo)
    const opcionesManoObra = await screen.findAllByTitle('Mano de obra')
    const opcionManoObra = opcionesManoObra.find((el) => el.classList.contains('ant-select-item-option'))
    expect(opcionManoObra).toBeTruthy()
    await usuario.click(opcionManoObra!)

    // Intentar aplicar ahora exige precio manual para el primer ítem (prueba que NO arrastró el 100 del repuesto)
    await usuario.click(within(dialog).getByRole('button', { name: 'Aplicar a la OS (2)' }))
    expect(await within(dialog).findByText(/Indica el precio unitario oficial para «Empaquetadura sin IGV»/)).toBeTruthy()

    // A-02: cambiar el segundo ítem a Exonerado oculta «Precio incluye IGV» y envía precioIncluyeIgv: null
    const selectAfectacion = within(dialog).getAllByLabelText('Afectación IGV')[1]
    await usuario.click(selectAfectacion)
    const opcionesExo = await screen.findAllByTitle('Exonerado (IGV 0%)')
    const opcionExo = opcionesExo.find((el) => el.classList.contains('ant-select-item-option'))
    expect(opcionExo).toBeTruthy()
    await usuario.click(opcionExo!)

    // Completar precios manuales para ambos conceptos y aplicar
    const inputsPrecio = within(dialog).getAllByLabelText(/Precio unitario oficial/)
    await usuario.type(inputsPrecio[0], '80')
    await usuario.type(inputsPrecio[1], '65')
    await usuario.click(within(dialog).getByRole('button', { name: 'Aplicar a la OS (2)' }))

    await vi.waitFor(() =>
      expect(llamadas.some((l) => l.metodo === 'POST' && l.ruta === '/borradores-trabajo/bor-1/aplicar-a-orden')).toBe(true),
    )
    const payload = JSON.parse(
      String(llamadas.find((l) => l.metodo === 'POST' && l.ruta === '/borradores-trabajo/bor-1/aplicar-a-orden')?.cuerpo),
    )
    expect(payload.items[0]).toMatchObject({
      itemBorradorId: 'it-rep-sin-igv',
      tipoItem: 2,
      productoId: null,
      servicioId: null,
      cantidad: 2,
      precioUnitario: 80,
      precioIncluyeIgv: true,
      tipoAfectacionIgv: 0,
    })
    expect(payload.items[1]).toMatchObject({
      itemBorradorId: 'it-decimal',
      cantidad: 1,
      descripcion: 'Aceite 10W-40 a granel (1.5 L)',
      precioUnitario: 65,
      precioIncluyeIgv: null,
      tipoAfectacionIgv: 1,
    })
  }, 20_000)

  it('M-02: deshabilita «Pasar a limpio en la OS» cuando la OS está Lista, Entregada, Cancelada o liquidada', async () => {
    expect(motivoBloqueoAplicarBorrador(3, false)).toBeNull()
    expect(motivoBloqueoAplicarBorrador(4, false)).toMatch(/Lista/)
    expect(motivoBloqueoAplicarBorrador(5, false)).toMatch(/entregada o cancelada/i)
    expect(motivoBloqueoAplicarBorrador(6, false)).toMatch(/entregada o cancelada/i)
    expect(motivoBloqueoAplicarBorrador(3, true)).toMatch(/liquidada/i)

    const usuario = userEvent.setup()
    const aprobadoEnLista: BorradorTrabajoDetalleResponse = {
      ...borradorObservado,
      estado: 3,
      estadoNombre: 'Aprobado',
      estadoOrden: 4,
      estadoOrdenNombre: 'Lista',
      ordenLiquidada: false,
      motivoRevision: null,
    }
    apiFalsa({
      ...usuarioConSesion({ roles: ['Gerencia/Admin'] }),
      'GET /aprobaciones/pendientes': () => [],
      'GET /borradores-trabajo': () => [aprobadoEnLista],
      'GET /borradores-trabajo/bor-1': () => aprobadoEnLista,
      'GET /usuarios': () => [],
    })

    montar(<AprobacionesPage />, { ruta: '/aprobaciones?tab=borradores', patron: '/aprobaciones' })
    await usuario.click(await screen.findByRole('button', { name: 'Ver detalle' }))

    const modal = await screen.findByRole('dialog')
    const btnAplicar = within(modal).getByRole('button', { name: /Pasar a limpio en la OS/ })
    expect((btnAplicar as HTMLButtonElement).disabled).toBe(true)
  }, 15_000)

  it('A-01: ModalFormatoAtencion y htmlFormatoAtencion ocultan Pagado y Saldo al Técnico', async () => {
    const formatoFixture: FormatoAtencionResponse = {
      empresa: {
        nombreTaller: 'Team Benavides',
        razonSocial: 'Team Benavides S.A.C.',
        ruc: '20123456789',
        direccion: 'Av. Taller 123',
        telefono: '999000111',
        email: 'taller@test.local',
      },
      orden: {
        id: 'os-1',
        numeroOrden: 'OS-002001',
        estadoId: 3,
        estadoNombre: 'EnProceso',
        fechaIngreso: '2026-12-20T10:00:00Z',
        fechaEstimadaEntrega: null,
        fechaSalida: null,
        tipoAtencion: 'MantenimientoCompleto',
        modalidadAtencion: 'Regular',
        tipoFalla: null,
        tiposAtencion: null,
      },
      cliente: {
        id: 'c1',
        nombreCompleto: 'Mario Vargas',
        razonSocial: null,
        tipoDocumento: 'DNI',
        numeroDocumento: '40112233',
        telefono: '999888777',
        email: null,
        direccion: null,
      },
      unidad: {
        id: 'v1',
        tipoUnidad: 'Motocicleta',
        marca: 'Yamaha',
        modelo: 'R15',
        anio: 2025,
        placa: 'BOR-101',
        numeroSerieVIN: null,
        numeroMotor: null,
        color: 'Azul',
        tipoMedidor: 'Kilometros',
        lecturaIngreso: 3200,
        lecturaActualSalida: null,
      },
      trabajo: {
        motivoFalla: 'Fuga de aceite',
        diagnostico: 'Empaquetadura dañada',
        solucion: null,
        observaciones: null,
        tecnicoResponsable: 'Técnico Uno',
        tecnicoEmail: 'tec@test.local',
      },
      items: [],
      financiero: {
        subtotalGravado: 169.49,
        subtotalExonerado: 0,
        subtotalInafecto: 0,
        montoIgv: 30.51,
        total: 200,
        totalPagado: 0,
        saldoPendiente: 200,
        porcentajeIgv: 18,
        moneda: 'PEN',
        subtotalGratuito: 0,
      },
      fechaEmision: '2026-12-20T15:00:00Z',
    }

    apiFalsa({
      ...usuarioConSesion({
        roles: ['Técnico'],
        permisos: ['ordenes.ver_asignadas', 'ordenes.diagnostico', 'ordenes.borradores_crear'],
      }),
      'GET /ordenes-servicio/os-1/formato-atencion': () => formatoFixture,
    })

    montar(<ModalFormatoAtencion abierto ordenServicioId="os-1" onCerrar={() => undefined} />)
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText('Team Benavides')).toBeTruthy()
    expect(within(dialog).queryByText('Pagado')).toBeNull()
    expect(within(dialog).queryByText('Saldo')).toBeNull()

    const htmlSinCobro = htmlFormatoAtencion(formatoFixture, { mostrarCobro: false })
    expect(htmlSinCobro).not.toContain('Pagado')
    expect(htmlSinCobro).not.toContain('Saldo pendiente')

    const htmlConCobro = htmlFormatoAtencion(formatoFixture, { mostrarCobro: true })
    expect(htmlConCobro).toContain('Pagado')
    expect(htmlConCobro).toContain('Saldo pendiente')
  }, 15_000)
})

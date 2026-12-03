import dayjs from 'dayjs'
import type { ComprobanteResponse, DetalleVentaResponse, DetraccionConfigResponse, VentaDetalleResponse } from '../api/tipos'

export const detalleFacturacion = (cambios: Partial<DetalleVentaResponse> = {}): DetalleVentaResponse => ({
  id: 'detalle-1', productoId: null, productoCodigo: null, productoNombre: 'Mantenimiento', cantidad: 2,
  precioUnitario: 400, subtotal: 800, tipoItem: 1, tipoItemNombre: 'Servicio', servicioId: 'servicio-1',
  costoUnitarioHistorico: 0, tipoAfectacionIgv: 10, tipoAfectacionIgvNombre: 'Gravado',
  subtotalGravado: 800, porcentajeIgvAplicado: 18, montoIgv: 144, total: 944,
  precioUnitarioConIgv: 472, unidadesInventarioIds: null, series: null, valorReferencial: 0,
  ...cambios,
})

export const comprobanteFacturacion = (cambios: Partial<ComprobanteResponse> = {}): ComprobanteResponse => ({
  id: 'comprobante-1', ventaId: 'venta-1', tipo: 'Factura', serie: 'F001', numero: '000001', estado: 'Emitido',
  fechaCreacion: dayjs().toISOString(), activo: true, subtotalGravado: 800, subtotalExonerado: 0,
  subtotalInafecto: 0, porcentajeIgv: 18, montoIgv: 144, total: 944, metodoPagoPrincipal: null,
  observaciones: null, ordenServicioId: null, subtotalGratuito: 0, estadoSunat: 'Aceptado',
  sunatDescripcion: 'Aceptado por SUNAT', condicionPago: 'Contado', tieneDetraccion: false,
  detraccionMonto: null, detraccionPorcentaje: null, detraccionCuentaBanco: null,
  detraccionMedioPagoCodigo: null, codigoTipoOperacion: null, montoNetoPendiente: null, cuotas: null,
  ...cambios,
})

export const ventaFacturacion = (cambios: Partial<VentaDetalleResponse> = {}): VentaDetalleResponse => ({
  id: 'venta-1', clienteId: 'cliente-1', clienteNombre: 'Taller Cliente', clienteDocumento: '20123456789',
  clienteTelefono: null, ordenServicioId: null, estado: 'Confirmada', estadoId: 1,
  fecha: dayjs().toISOString(), total: 944, detalles: [detalleFacturacion()], activo: true,
  comprobante: null, subtotalGravado: 800, subtotalExonerado: 0, subtotalInafecto: 0, montoIgv: 144,
  totalPagado: 0, saldo: 944, estadoPago: 'Pendiente', pagos: [], estadoComprobante: 'Pendiente',
  estadoAprobacionGerenciaId: 0, estadoAprobacionGerencia: 'NoAplica', numeroOrdenServicio: null,
  subtotalGratuito: 0, reportarAYamaha: false, declarada: false, ajusteNotas: 0,
  ...cambios,
})

export const configDetraccion: DetraccionConfigResponse = {
  cuentaBanco: '00123456789', medioPagoCodigo: '001', porcentaje: 12, codigoBienServicio: '037',
}

import dayjs from 'dayjs'
import type { ComprobanteResponse, DetalleVentaResponse, DetraccionConfigResponse, RepresentacionFiscalResponse, VentaDetalleResponse } from '../api/tipos'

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
  subtotalGravadoBruto: null, montoDescuentoGlobal: 0, montoDescuentoBase: 0, montoDescuentoIgv: 0,
  factorDescuentoSunat: null, codigoDescuentoSunat: null, motivoDescuento: null,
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
  subtotalBruto: 944, subtotalGravadoBruto: null, tipoDescuento: 'Ninguno', tipoDescuentoId: 0,
  valorDescuento: null, montoDescuento: 0, montoDescuentoBase: 0, montoDescuentoIgv: 0,
  factorDescuentoSunat: null, porcentajeIgvDescuento: null, codigoDescuentoSunat: null,
  motivoDescuento: null, descuentoAplicadoPorId: null, descuentoAplicadoPorNombre: null, fechaDescuento: null,
  ...cambios,
})

export const configDetraccion: DetraccionConfigResponse = {
  cuentaBanco: '00123456789', medioPagoCodigo: '001', porcentaje: 12, codigoBienServicio: '020',
  codigosHabilitados: [
    { codigo: '019', descripcion: 'Arrendamiento de bienes', porcentaje: 10 },
    { codigo: '020', descripcion: 'Mantenimiento y reparación de bienes muebles', porcentaje: 12 },
    { codigo: '022', descripcion: 'Otros servicios empresariales', porcentaje: 12 },
    { codigo: '037', descripcion: 'Demás servicios gravados con el IGV', porcentaje: 12 },
  ],
}

export const representacionFacturacion = (): RepresentacionFiscalResponse => ({
  tipoDocumento: '01', serie: 'F003', numero: '20', fechaEmision: '2026-12-03', moneda: 'PEN',
  emisor: { tipoDocumento: '6', numeroDocumento: '20455687765', razonSocial: 'Taller original', direccion: 'Local original' },
  receptor: { tipoDocumento: '6', numeroDocumento: '20100066603', razonSocial: 'Cliente original', direccion: 'Dirección original' },
  numeroOrdenServicio: 'OS-000024',
  lineas: [
    { descripcion: 'Servicio firmado', cantidad: '1', unidad: 'ZZ', placa: 'A1B-234',
      precioUnitario: 1000, igv: 180, importe: 1180, esGratuita: false },
  ],
  gravadas: 1000, exoneradas: 0, inafectas: 0, gratuitas: 0,
  igv: '180.00', total: '1180.00', importeEnLetras: 'MIL CIENTO OCHENTA CON 00/100 SOLES',
  formaPago: 'Credito', netoPendiente: 1062, cuotas: [{ numero: '001', vencimiento: '2026-12-15', importe: 1062 }],
  detraccion: { codigo: '019', tasa: 10, importe: 118, cuenta: '00101221911' },
  digestValue: 'dmFsb3ItcmVzdW1lbg==', estadoDocumento: null, descuentoGlobal: null,
})

using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Services;

public class VentaService : IVentaService
{
    private const string MensajeSinPermisoDescuento =
        "No tiene permisos para aplicar ni modificar descuentos globales.";

    private readonly ApplicationDbContext _context;
    private readonly IAuditoriaService _auditoriaService;
    private readonly IRegistroComprobanteElectronico? _registroElectronico;
    private readonly IPoliticaDescuentos _politicaDescuentos;

    /// <param name="registroElectronico">El facturador: sin él (pruebas antiguas) el registro es solo interno.</param>
    public VentaService(
        ApplicationDbContext context,
        IAuditoriaService auditoriaService,
        IRegistroComprobanteElectronico? registroElectronico = null,
        IPoliticaDescuentos? politicaDescuentos = null)
    {
        _context = context;
        _auditoriaService = auditoriaService;
        _registroElectronico = registroElectronico;
        _politicaDescuentos = politicaDescuentos ?? PoliticaDescuentosPorDefecto.Instancia;
    }

    public async Task<List<VentaResponse>> GetAllAsync(FiltrosVentas filtros, Guid? soloClienteId = null)
    {
        var query = _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.Detalles)
            .Include(v => v.Pagos)
            .Include(v => v.Comprobante)
            .Include(v => v.DescuentoAplicadoPor)
            .Where(v => v.Activo);

        // El cliente ve solo sus ventas, pida el filtro que pida.
        if (soloClienteId.HasValue)
        {
            filtros = filtros with { ClienteId = soloClienteId.Value };
        }

        query = filtros.Aplicar(query);

        var lista = await query
            .OrderByDescending(v => v.Fecha)
            .ToListAsync();

        var idsComprobante = lista.Where(v => v.Comprobante != null).Select(v => v.Comprobante!.Id).ToList();
        var ajustesNotas = await CalcularAjustesNotasAsync(idsComprobante);

        return lista.Select(v =>
        {
            var totalPagado = v.Pagos.Where(p => p.Activo).Sum(p => p.Monto);
            var ajusteNotas = v.Comprobante != null && ajustesNotas.TryGetValue(v.Comprobante.Id, out var aj) ? aj : 0m;
            var saldo = Math.Max(0m, v.Total + ajusteNotas - totalPagado);
            var estadoPago = saldo == 0m ? "Pagado" : (totalPagado > 0m ? "Parcial" : "Pendiente");
            var estadoComprobante = v.Comprobante == null ? "Pendiente" : v.Comprobante.Estado;

            return new VentaResponse(
                v.Id,
                v.ClienteId,
                v.Cliente.NombreCompleto,
                v.OrdenServicioId,
                v.Estado.ToString(),
                (int)v.Estado,
                v.Fecha,
                v.Total,
                v.Detalles.Count(d => d.Activo),
                v.Activo,
                v.SubtotalGravado,
                v.SubtotalExonerado,
                v.SubtotalInafecto,
                v.MontoIgv,
                totalPagado,
                saldo,
                estadoPago,
                estadoComprobante,
                (int)v.EstadoAprobacionGerencia,
                v.EstadoAprobacionGerencia.ToString(),
                v.OrdenServicio?.NumeroOrden,
                v.SubtotalGratuito,
                v.ReportarAYamaha,
                v.Declarada,
                AjusteNotas: ajusteNotas,
                SubtotalBruto: TotalesBrutosVenta.Redondear(v.Total + v.MontoDescuento),
                SubtotalGravadoBruto: v.SubtotalGravadoBruto,
                TipoDescuento: v.TipoDescuento.ToString(),
                TipoDescuentoId: (int)v.TipoDescuento,
                ValorDescuento: v.ValorDescuento,
                MontoDescuento: v.MontoDescuento,
                MontoDescuentoBase: v.MontoDescuentoBase,
                MontoDescuentoIgv: v.MontoDescuentoIgv,
                CodigoDescuentoSunat: v.CodigoDescuentoSunat,
                MotivoDescuento: v.MotivoDescuento,
                DescuentoAplicadoPorId: v.DescuentoAplicadoPorId,
                DescuentoAplicadoPorNombre: v.DescuentoAplicadoPor?.NombreCompleto,
                FechaDescuento: v.FechaDescuento);
        }).ToList();
    }

    public async Task<ServiceResult<VentaDetalleResponse>> GetByIdAsync(Guid id, Guid? soloClienteId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Servicio)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.MetodoPago)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.Usuario)
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (soloClienteId.HasValue && venta.ClienteId != soloClienteId.Value)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        var ajusteNotas = venta.Comprobante is null ? 0m
            : (await CalcularAjustesNotasAsync(new[] { venta.Comprobante.Id })).GetValueOrDefault(venta.Comprobante.Id);
        var respuesta = MapToDetalleResponse(venta, ajusteNotas);
        var idsMotos = venta.Detalles.SelectMany(d => d.UnidadesInventarioIds).Distinct().ToList();
        if (idsMotos.Count > 0)
        {
            var series = await _context.UnidadesInventario.AsNoTracking()
                .Where(u => idsMotos.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.NumeroSerieVIN);
            respuesta = respuesta with
            {
                Detalles = respuesta.Detalles
                    .Select(d => d.UnidadesInventarioIds is null ? d : d with
                    {
                        Series = d.UnidadesInventarioIds.Select(id => series.GetValueOrDefault(id, "—")).ToList()
                    })
                    .ToList()
            };
        }

        return ServiceResult<VentaDetalleResponse>.Success(respuesta);
    }

    public async Task<ServiceResult<VentaDetalleResponse>> CreateAsync(
        CreateVentaRequest request,
        bool puedeModificarPrecios = false,
        bool puedeAplicarDescuentos = false,
        Guid? soloClienteId = null,
        Guid? usuarioId = null)
    {
        if (soloClienteId.HasValue && request.ClienteId != soloClienteId.Value)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("No tiene permisos para registrar ventas a nombre de otro cliente.");
        }

        if (TieneAfectacionInvalida(request.Detalles))
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La afectación de IGV no es válida.");
        }

        var resolucionDescuento = ResolverSolicitudDescuentoCreacion(request, puedeAplicarDescuentos);
        if (!resolucionDescuento.IsSuccess)
        {
            return resolucionDescuento.Status == ServiceResultStatus.Forbidden
                ? ServiceResult<VentaDetalleResponse>.Forbidden(resolucionDescuento.Error!)
                : ServiceResult<VentaDetalleResponse>.Invalid(resolucionDescuento.Error!);
        }
        var solicitudDescuentoCrear = resolucionDescuento.Data;

        var cliente = await _context.Clientes
            .FirstOrDefaultAsync(c => c.Id == request.ClienteId && c.Activo);

        if (cliente is null)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("El cliente indicado no existe o está inactivo.");
        }

        var config = await _context.ConfiguracionesEmpresa.FirstOrDefaultAsync();
        var porcentajeIgv = config?.PorcentajeIgv ?? 18.00m;
        var parametros = new ParametrosPrecio(porcentajeIgv, config?.TipoCambioVigente is > 0 ? config.TipoCambioVigente : null);

        // -------------------------------------------------------------------
        // CASO A: VENTA VINCULADA A ORDEN DE SERVICIO (Liquidación de taller)
        // -------------------------------------------------------------------
        if (request.OrdenServicioId.HasValue)
        {
            // La orden se bloquea mientras se liquida: dos liquidaciones simultáneas
            // no deben pasar las dos el control de venta vigente.
            await using var transaccionOs = await _context.Database.BeginTransactionAsync();
            if (_context.Database.IsRelational())
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT \"Id\" FROM \"OrdenesServicio\" WHERE \"Id\" = {request.OrdenServicioId.Value} FOR UPDATE");
            }

            var ordenServicio = await _context.OrdenesServicio
                .Include(o => o.Detalles.Where(d => d.Activo))
                    .ThenInclude(d => d.Producto)
                .Include(o => o.Detalles.Where(d => d.Activo))
                    .ThenInclude(d => d.Servicio)
                .Include(o => o.Pagos.Where(p => p.Activo))
                .FirstOrDefaultAsync(o => o.Id == request.OrdenServicioId.Value && o.Activo);

            if (ordenServicio is null)
            {
                return ServiceResult<VentaDetalleResponse>.Invalid("La orden de servicio indicada no existe o está inactiva.");
            }

            if (ordenServicio.ClienteId != request.ClienteId)
            {
                return ServiceResult<VentaDetalleResponse>.Invalid("El cliente indicado no coincide con el cliente de la orden de servicio.");
            }

            // Se liquida el trabajo terminado: antes de «Lista» los ítems todavía cambian.
            if (ordenServicio.Estado is not (EstadoOrdenServicio.Lista or EstadoOrdenServicio.Entregada))
            {
                return ServiceResult<VentaDetalleResponse>.Invalid(
                    "La orden se liquida cuando está lista o entregada.");
            }

            // Una orden se liquida una sola vez: sus repuestos ya salieron del stock y
            // sus adelantos ya pasaron a esa venta. Para rehacerla, primero se anula.
            var yaLiquidada = await _context.Ventas.AnyAsync(v =>
                v.OrdenServicioId == ordenServicio.Id && v.Activo && v.Estado != EstadoVenta.Anulada);
            if (yaLiquidada)
            {
                return ServiceResult<VentaDetalleResponse>.Conflict(
                    "La orden de servicio ya tiene una venta vigente. Anúlala antes de liquidarla de nuevo.");
            }

            var ventaOs = new Venta
            {
                ClienteId       = request.ClienteId,
                Cliente         = cliente,
                OrdenServicioId = ordenServicio.Id,
                OrdenServicio   = ordenServicio,
                Estado          = request.EsCotizacion ? EstadoVenta.Cotizacion : EstadoVenta.Confirmada,
                ReportarAYamaha = ordenServicio.ReportarAYamaha,
                Fecha           = DateTime.UtcNow,
                FechaCreacion   = DateTime.UtcNow,
                Activo          = true
            };

            bool requiereAprobacionOs = false;
            var detallesCambioOs = new List<object>();

            // Si no se pasaron detalles manuales, liquidamos los ítems vigentes de la OS
            if (request.Detalles is null || request.Detalles.Count == 0)
            {
                var detallesActivos = ordenServicio.Detalles.ToList();
                if (detallesActivos.Count == 0)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid("La orden de servicio no cuenta con ítems para liquidar.");
                }

                foreach (var det in detallesActivos)
                {
                    var itemVenta = new DetalleVenta
                    {
                        VentaId                 = ventaOs.Id,
                        Venta                   = ventaOs,
                        ProductoId              = det.ProductoId,
                        Producto                = det.Producto,
                        ServicioId              = det.ServicioId,
                        Servicio                = det.Servicio,
                        TipoItem                = det.TipoItem,
                        DetalleServicioOrigenId = det.Id,
                        Cantidad                = det.Cantidad,
                        PrecioUnitario          = det.PrecioUnitario,
                        PrecioUnitarioConIgv    = det.PrecioUnitarioConIgv,
                        CostoUnitarioHistorico  = det.CostoUnitarioHistorico,
                        TipoAfectacionIgv       = det.TipoAfectacionIgv,
                        SubtotalGravado         = det.SubtotalGravado,
                        PorcentajeIgvAplicado   = det.PorcentajeIgvAplicado,
                        MontoIgv                = det.MontoIgv,
                        Total                   = det.Total,
                        FechaCreacion           = DateTime.UtcNow,
                        Activo                  = true
                    };
                    ventaOs.Detalles.Add(itemVenta);
                    _context.DetallesVenta.Add(itemVenta);
                }

                var brutosOs = TotalesBrutosVenta.DesdeDetalles(ventaOs.Detalles, porcentajeIgv);
                var calculoOs = DescuentoGlobalCalculator.Calcular(brutosOs, solicitudDescuentoCrear, _politicaDescuentos);
                if (!calculoOs.IsSuccess)
                {
                    await transaccionOs.RollbackAsync();
                    return ServiceResult<VentaDetalleResponse>.Invalid(calculoOs.Error!);
                }
                DescuentoGlobalCalculator.AplicarAVenta(ventaOs, calculoOs.Data!, usuarioId, DateTime.UtcNow, actualizarAuditoria: calculoOs.Data!.TieneDescuento);
            }
            else
            {
                // Detalles especificados manualmente para la OS
                foreach (var item in request.Detalles)
                {
                    if (item.Cantidad <= 0)
                    {
                        return ServiceResult<VentaDetalleResponse>.Invalid("La cantidad de cada producto debe ser mayor a 0.");
                    }

                    var prod = await _context.Productos.FirstOrDefaultAsync(p => p.Id == item.ProductoId && p.Activo);
                    if (prod is null)
                    {
                        return ServiceResult<VentaDetalleResponse>.Invalid($"El producto indicado ({item.ProductoId}) no existe o está inactivo.");
                    }

                    var calculo = PrecioDeRepuesto(prod, item.Cantidad, item.PrecioUnitario, TipoAfectacionIgv.Gravado, parametros);
                    if (calculo is null)
                    {
                        return ServiceResult<VentaDetalleResponse>.Invalid(PrecioLista.MensajeSinTipoDeCambio);
                    }
                    var precioBase = calculo.Lista;
                    var precioUnitario = calculo.Escrito;

                    if (Math.Abs(precioUnitario - precioBase) > 0.001m || (item.Descuento.HasValue && item.Descuento.Value > 0))
                    {
                        requiereAprobacionOs = true;
                        detallesCambioOs.Add(new
                        {
                            ProductoId = prod.Id,
                            ProductoNombre = prod.Nombre,
                            PrecioBase = precioBase,
                            PrecioSolicitado = precioUnitario,
                            Descuento = item.Descuento ?? 0m
                        });
                    }

                    var detVenta = new DetalleVenta
                    {
                        VentaId                = ventaOs.Id,
                        Venta                  = ventaOs,
                        ProductoId             = prod.Id,
                        Producto               = prod,
                        TipoItem               = TipoItemServicio.Repuesto,
                        Cantidad               = item.Cantidad,
                        PrecioUnitario         = calculo.Precio.SinIgv,
                        PrecioUnitarioConIgv   = calculo.Precio.ConIgv,
                        CostoUnitarioHistorico = prod.Costo,
                        TipoAfectacionIgv      = TipoAfectacionIgv.Gravado,
                        SubtotalGravado        = calculo.SubtotalGravado,
                        PorcentajeIgvAplicado  = calculo.PorcentajeIgv,
                        MontoIgv               = calculo.MontoIgv,
                        Total                  = calculo.Total,
                        FechaCreacion          = DateTime.UtcNow,
                        Activo                 = true
                    };
                    ventaOs.Detalles.Add(detVenta);
                    _context.DetallesVenta.Add(detVenta);
                }

                var brutosOsManual = TotalesBrutosVenta.DesdeDetalles(ventaOs.Detalles, porcentajeIgv);
                var calculoOsManual = DescuentoGlobalCalculator.Calcular(brutosOsManual, solicitudDescuentoCrear, _politicaDescuentos);
                if (!calculoOsManual.IsSuccess)
                {
                    await transaccionOs.RollbackAsync();
                    return ServiceResult<VentaDetalleResponse>.Invalid(calculoOsManual.Error!);
                }
                DescuentoGlobalCalculator.AplicarAVenta(ventaOs, calculoOsManual.Data!, usuarioId, DateTime.UtcNow, actualizarAuditoria: calculoOsManual.Data!.TieneDescuento);
            }

            if (requiereAprobacionOs)
            {
                ventaOs.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                {
                    Id = Guid.NewGuid(),
                    Tipo = "CambioPrecio",
                    Entidad = "Venta",
                    EntidadId = ventaOs.Id.ToString(),
                    UsuarioSolicitanteId = usuarioId,
                    FechaSolicitud = DateTime.UtcNow,
                    Estado = EstadoAprobacionGerencia.Pendiente,
                    DetalleCambio = $"Modificación de precio al liquidar OS #{ordenServicio.NumeroOrden ?? ordenServicio.Id.ToString()}",
                    ClaveObjetivo = AprobacionService.ClaveEntidadVenta,
                    Motivo = "Modificación de precio al liquidar OS",
                    FechaCreacion = DateTime.UtcNow,
                    Activo = true
                });
            }
            else
            {
                ventaOs.EstadoAprobacionGerencia = ordenServicio.EstadoAprobacionGerencia;
            }

            // CRÍTICO: NO descontar stock de nuevo. Los repuestos ya fueron descontados al agregarse a la OS.
            // Vinculamos los pagos/anticipos ya existentes en la OS a esta Venta y verificamos que el descuento no deje saldo negativo.
            var pagosOsDisponibles = ordenServicio.Pagos.Where(p => p.Activo && p.VentaId == null).ToList();
            var totalPagadoOs = TotalesBrutosVenta.Redondear(pagosOsDisponibles.Sum(p => p.Monto));
            if (ventaOs.MontoDescuento > 0m && ventaOs.Total < totalPagadoOs)
            {
                await transaccionOs.RollbackAsync();
                return ServiceResult<VentaDetalleResponse>.Invalid(
                    $"El total con descuento (S/ {ventaOs.Total:0.00}) no puede ser menor a los adelantos ya registrados en la orden (S/ {totalPagadoOs:0.00}).");
            }

            foreach (var pagoOs in pagosOsDisponibles)
            {
                pagoOs.VentaId = ventaOs.Id;
                pagoOs.FechaModificacion = DateTime.UtcNow;
                ventaOs.Pagos.Add(pagoOs);
            }

            _context.Ventas.Add(ventaOs);
            await _context.SaveChangesAsync();
            await transaccionOs.CommitAsync();

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Crear",
                "Venta",
                ventaOs.Id.ToString(),
                new
                {
                    Tipo = "LiquidacionOS",
                    OrdenServicioId = ventaOs.OrdenServicioId,
                    ClienteId = ventaOs.ClienteId,
                    Total = ventaOs.Total,
                    SubtotalGravado = ventaOs.SubtotalGravado,
                    MontoDescuento = ventaOs.MontoDescuento,
                    TipoDescuento = ventaOs.TipoDescuento.ToString(),
                    Estado = ventaOs.Estado.ToString()
                });

            if (ventaOs.MontoDescuento > 0m)
            {
                await RegistrarAuditoriaDescuentoAsync(ventaOs.Id, usuarioId, null, ventaOs);
                await CargarUsuarioDescuentoSiFaltaAsync(ventaOs);
            }

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(ventaOs));
        }

        // -------------------------------------------------------------------
        // CASO B: VENTA DE MOSTRADOR / DIRECTA (Sin Orden de Servicio)
        // -------------------------------------------------------------------
        if (request.Detalles is null || request.Detalles.Count == 0)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La venta debe contener al menos un detalle.");
        }

        if (request.Detalles.Any(d => d.Cantidad <= 0))
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La cantidad de cada producto debe ser mayor a 0.");
        }

        var motoRepetida = MotosInventario.MotoRepetida(request.Detalles.Select(d => d.UnidadesInventarioIds));
        if (motoRepetida is not null)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid(motoRepetida);
        }

        var cantidadesPorProducto = request.Detalles
            .GroupBy(d => d.ProductoId)
            .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

        var orderedProductIds = cantidadesPorProducto.Keys.OrderBy(id => id).ToList();

        // 1. Cotización directa (sin reserva ni descuento de inventario)
        if (request.EsCotizacion)
        {
            var productos = await _context.Productos
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            if (productos.Count != orderedProductIds.Count || productos.Values.Any(p => !p.Activo))
            {
                return ServiceResult<VentaDetalleResponse>.Invalid("Uno o más productos no existen o están inactivos.");
            }

            bool requiereAprobacionCotiz = false;
            var detallesCambioCotiz = new List<object>();

            var cotizacion = new Venta
            {
                ClienteId       = request.ClienteId,
                Cliente         = cliente,
                OrdenServicioId = null,
                Estado          = EstadoVenta.Cotizacion,
                ReportarAYamaha = request.ReportarAYamaha,
                Declarada       = false,
                Fecha           = DateTime.UtcNow,
                FechaCreacion   = DateTime.UtcNow,
                Activo          = true
            };

            foreach (var item in request.Detalles)
            {
                var prod = productos[item.ProductoId];

                var afectacion = item.TipoAfectacionIgv ?? TipoAfectacionIgv.Gravado;
                var calculo = PrecioDeRepuesto(prod, item.Cantidad, item.PrecioUnitario, afectacion, parametros);
                if (calculo is null)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(PrecioLista.MensajeSinTipoDeCambio);
                }
                var precioBase = calculo.Lista;
                var precioUnitario = calculo.Escrito;

                if (Math.Abs(precioUnitario - precioBase) > 0.001m || (item.Descuento.HasValue && item.Descuento.Value > 0)
                    || afectacion.EsGratuita())
                {
                    requiereAprobacionCotiz = true;
                    detallesCambioCotiz.Add(new
                    {
                        ProductoId = prod.Id,
                        ProductoNombre = prod.Nombre,
                        PrecioBase = precioBase,
                        PrecioSolicitado = afectacion.EsGratuita() ? 0m : precioUnitario,
                        Descuento = item.Descuento ?? 0m
                    });
                }

                var detalle = new DetalleVenta
                {
                    VentaId                = cotizacion.Id,
                    Venta                  = cotizacion,
                    ProductoId             = prod.Id,
                    Producto               = prod,
                    TipoItem               = TipoItemServicio.Repuesto,
                    Cantidad               = item.Cantidad,
                    PrecioUnitario         = calculo.Precio.SinIgv,
                    PrecioUnitarioConIgv   = calculo.Precio.ConIgv,
                    CostoUnitarioHistorico = prod.Costo,
                    TipoAfectacionIgv      = afectacion,
                    SubtotalGravado        = calculo.SubtotalGravado,
                    PorcentajeIgvAplicado  = calculo.PorcentajeIgv,
                    MontoIgv               = calculo.MontoIgv,
                    Total                  = calculo.Total,
                    FechaCreacion          = DateTime.UtcNow,
                    Activo                 = true
                };
                // La cotización no aparta la moto: al confirmar se comprueba que siga en stock.
                var (motosCotizacion, errorMotosCotizacion) = await MotosInventario.ValidarSeleccionAsync(
                    _context, prod, item.Cantidad, item.UnidadesInventarioIds);
                if (errorMotosCotizacion is not null)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(errorMotosCotizacion);
                }
                detalle.UnidadesInventarioIds = motosCotizacion;

                cotizacion.Detalles.Add(detalle);
                _context.DetallesVenta.Add(detalle);
            }

            var brutosCotiz = TotalesBrutosVenta.DesdeDetalles(cotizacion.Detalles, porcentajeIgv);
            var calculoCotiz = DescuentoGlobalCalculator.Calcular(brutosCotiz, solicitudDescuentoCrear, _politicaDescuentos);
            if (!calculoCotiz.IsSuccess)
            {
                return ServiceResult<VentaDetalleResponse>.Invalid(calculoCotiz.Error!);
            }
            DescuentoGlobalCalculator.AplicarAVenta(cotizacion, calculoCotiz.Data!, usuarioId, DateTime.UtcNow, actualizarAuditoria: calculoCotiz.Data!.TieneDescuento);

            if (requiereAprobacionCotiz)
            {
                cotizacion.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                {
                    Id = Guid.NewGuid(),
                    Tipo = "CambioPrecio",
                    Entidad = "Venta",
                    EntidadId = cotizacion.Id.ToString(),
                    UsuarioSolicitanteId = usuarioId,
                    FechaSolicitud = DateTime.UtcNow,
                    Estado = EstadoAprobacionGerencia.Pendiente,
                    DetalleCambio = $"Modificación de precio en cotización ({detallesCambioCotiz.Count} ítems)",
                    ClaveObjetivo = AprobacionService.ClaveEntidadVenta,
                    Motivo = "Modificación de precio en cotización",
                    FechaCreacion = DateTime.UtcNow,
                    Activo = true
                });
            }
            else
            {
                cotizacion.EstadoAprobacionGerencia = EstadoAprobacionGerencia.NoAplica;
            }

            _context.Ventas.Add(cotizacion);
            await _context.SaveChangesAsync();

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Crear",
                "Venta",
                cotizacion.Id.ToString(),
                new
                {
                    Tipo = "CotizacionDirecta",
                    ClienteId = cotizacion.ClienteId,
                    Total = cotizacion.Total,
                    SubtotalGravado = cotizacion.SubtotalGravado,
                    MontoDescuento = cotizacion.MontoDescuento,
                    TipoDescuento = cotizacion.TipoDescuento.ToString(),
                    Estado = cotizacion.Estado.ToString()
                });

            if (cotizacion.MontoDescuento > 0m)
            {
                await RegistrarAuditoriaDescuentoAsync(cotizacion.Id, usuarioId, null, cotizacion);
                await CargarUsuarioDescuentoSiFaltaAsync(cotizacion);
            }

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(cotizacion));
        }

        // 2. Venta directa confirmada (Transaccional con bloqueo pesimista y descuento de inventario)
        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (_context.Database.IsRelational())
            {
                foreach (var prodId in orderedProductIds)
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {prodId} FOR UPDATE");
                }
            }

            var productos = await _context.Productos
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            if (productos.Count != orderedProductIds.Count || productos.Values.Any(p => !p.Activo))
            {
                return ServiceResult<VentaDetalleResponse>.Invalid("Uno o más productos no existen o están inactivos.");
            }

            // Validar suficiencia de stock bajo bloqueo
            foreach (var (prodId, cantidadRequerida) in cantidadesPorProducto)
            {
                var prod = productos[prodId];
                if (prod.StockActual < cantidadRequerida)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(
                        $"Stock insuficiente para el producto '{prod.Nombre}'. Stock disponible: {prod.StockActual}, solicitado: {cantidadRequerida}.");
                }
            }

            bool requiereAprobacionVenta = false;
            var detallesCambioVenta = new List<object>();

            var venta = new Venta
            {
                ClienteId       = request.ClienteId,
                Cliente         = cliente,
                OrdenServicioId = null,
                Estado          = EstadoVenta.Confirmada,
                ReportarAYamaha = request.ReportarAYamaha,
                Declarada       = false,
                Fecha           = DateTime.UtcNow,
                FechaCreacion   = DateTime.UtcNow,
                Activo          = true
            };
            _context.Ventas.Add(venta);

            foreach (var item in request.Detalles)
            {
                var prod = productos[item.ProductoId];

                var afectacion = item.TipoAfectacionIgv ?? TipoAfectacionIgv.Gravado;
                var calculo = PrecioDeRepuesto(prod, item.Cantidad, item.PrecioUnitario, afectacion, parametros);
                if (calculo is null)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(PrecioLista.MensajeSinTipoDeCambio);
                }
                var precioBase = calculo.Lista;
                var precioUnitario = calculo.Escrito;

                if (Math.Abs(precioUnitario - precioBase) > 0.001m || (item.Descuento.HasValue && item.Descuento.Value > 0)
                    || afectacion.EsGratuita())
                {
                    requiereAprobacionVenta = true;
                    detallesCambioVenta.Add(new
                    {
                        ProductoId = prod.Id,
                        ProductoNombre = prod.Nombre,
                        PrecioBase = precioBase,
                        PrecioSolicitado = afectacion.EsGratuita() ? 0m : precioUnitario,
                        Descuento = item.Descuento ?? 0m
                    });
                }

                prod.StockActual -= item.Cantidad;
                prod.FechaModificacion = DateTime.UtcNow;

                var detalle = new DetalleVenta
                {
                    VentaId                = venta.Id,
                    Venta                  = venta,
                    ProductoId             = prod.Id,
                    Producto               = prod,
                    TipoItem               = TipoItemServicio.Repuesto,
                    Cantidad               = item.Cantidad,
                    PrecioUnitario         = calculo.Precio.SinIgv,
                    PrecioUnitarioConIgv   = calculo.Precio.ConIgv,
                    CostoUnitarioHistorico = prod.Costo,
                    TipoAfectacionIgv      = afectacion,
                    SubtotalGravado        = calculo.SubtotalGravado,
                    PorcentajeIgvAplicado  = calculo.PorcentajeIgv,
                    MontoIgv               = calculo.MontoIgv,
                    Total                  = calculo.Total,
                    FechaCreacion          = DateTime.UtcNow,
                    Activo                 = true
                };
                var (motosVenta, errorMotosVenta) = await MotosInventario.ValidarSeleccionAsync(
                    _context, prod, item.Cantidad, item.UnidadesInventarioIds);
                if (errorMotosVenta is not null)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(errorMotosVenta);
                }
                detalle.UnidadesInventarioIds = motosVenta;
                var errorVenderMotos = await MotosInventario.VenderAsync(_context, venta, detalle, prod);
                if (errorVenderMotos is not null)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(errorVenderMotos);
                }

                venta.Detalles.Add(detalle);
                _context.DetallesVenta.Add(detalle);

                var movimiento = new MovimientoInventario
                {
                    ProductoId    = prod.Id,
                    Tipo          = TipoMovimientoInventario.Salida,
                    Cantidad      = item.Cantidad,
                    Motivo        = $"Venta mostrador #{venta.Id}",
                    VentaId       = venta.Id,
                    FechaCreacion = DateTime.UtcNow,
                    Activo        = true
                };
                _context.MovimientosInventario.Add(movimiento);
            }

            var brutosVenta = TotalesBrutosVenta.DesdeDetalles(venta.Detalles, porcentajeIgv);
            var calculoVenta = DescuentoGlobalCalculator.Calcular(brutosVenta, solicitudDescuentoCrear, _politicaDescuentos);
            if (!calculoVenta.IsSuccess)
            {
                await transaction.RollbackAsync();
                return ServiceResult<VentaDetalleResponse>.Invalid(calculoVenta.Error!);
            }
            DescuentoGlobalCalculator.AplicarAVenta(venta, calculoVenta.Data!, usuarioId, DateTime.UtcNow, actualizarAuditoria: calculoVenta.Data!.TieneDescuento);

            if (requiereAprobacionVenta)
            {
                venta.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                {
                    Id = Guid.NewGuid(),
                    Tipo = "CambioPrecio",
                    Entidad = "Venta",
                    EntidadId = venta.Id.ToString(),
                    UsuarioSolicitanteId = usuarioId,
                    FechaSolicitud = DateTime.UtcNow,
                    Estado = EstadoAprobacionGerencia.Pendiente,
                    DetalleCambio = $"Modificación de precio en venta directa ({detallesCambioVenta.Count} ítems)",
                    ClaveObjetivo = AprobacionService.ClaveEntidadVenta,
                    Motivo = "Modificación de precio en venta directa",
                    FechaCreacion = DateTime.UtcNow,
                    Activo = true
                });
            }
            else
            {
                venta.EstadoAprobacionGerencia = EstadoAprobacionGerencia.NoAplica;
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Crear",
                "Venta",
                venta.Id.ToString(),
                new
                {
                    Tipo = "VentaDirecta",
                    ClienteId = venta.ClienteId,
                    Total = venta.Total,
                    SubtotalGravado = venta.SubtotalGravado,
                    MontoDescuento = venta.MontoDescuento,
                    TipoDescuento = venta.TipoDescuento.ToString(),
                    Estado = venta.Estado.ToString()
                });

            if (venta.MontoDescuento > 0m)
            {
                await RegistrarAuditoriaDescuentoAsync(venta.Id, usuarioId, null, venta);
                await CargarUsuarioDescuentoSiFaltaAsync(venta);
            }

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<ServiceResult<VentaDetalleResponse>> ActualizarAsync(
        Guid id,
        ActualizarVentaRequest request,
        bool puedeModificarPrecios = false,
        bool puedeAplicarDescuentos = false,
        Guid? soloClienteId = null,
        Guid? usuarioId = null)
    {
        if (request.Detalles is null || request.Detalles.Count == 0)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La venta debe contener al menos un detalle.");
        }

        if (request.Detalles.Any(d => d.Cantidad <= 0))
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La cantidad de cada producto debe ser mayor a 0.");
        }

        if (TieneAfectacionInvalida(request.Detalles))
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La afectación de IGV no es válida.");
        }

        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Detalles.Where(d => d.Activo))
            .Include(v => v.Pagos.Where(p => p.Activo))
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (soloClienteId.HasValue && venta.ClienteId != soloClienteId.Value)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (venta.Estado != EstadoVenta.Cotizacion)
        {
            bool esVentaConfirmadaRecuperable = venta.Estado == EstadoVenta.Confirmada
                && (venta.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Rechazado || venta.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Pendiente)
                && !venta.Pagos.Any(p => p.Activo)
                && venta.Comprobante == null;

            if (!esVentaConfirmadaRecuperable)
            {
                return ServiceResult<VentaDetalleResponse>.Invalid(
                    "Solo se pueden modificar ventas en estado Cotización o ventas confirmadas con aprobación de precios pendiente o rechazada y sin pagos ni comprobantes emitidos.");
            }
        }

        if (venta.Pagos.Any(p => p.Activo))
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("No se puede modificar una venta que ya registra pagos.");
        }

        if (venta.Comprobante != null)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("No se puede modificar una venta que ya cuenta con comprobante emitido.");
        }

        var resolucionDescuentoEdicion = ResolverSolicitudDescuentoEdicion(venta, request, puedeAplicarDescuentos);
        if (!resolucionDescuentoEdicion.IsSuccess)
        {
            return resolucionDescuentoEdicion.Status == ServiceResultStatus.Forbidden
                ? ServiceResult<VentaDetalleResponse>.Forbidden(resolucionDescuentoEdicion.Error!)
                : ServiceResult<VentaDetalleResponse>.Invalid(resolucionDescuentoEdicion.Error!);
        }
        var (solicitudDescuentoEdicion, cambiaDescuentoEdicion) = resolucionDescuentoEdicion.Data;
        var descuentoAnteriorEdicion = CapturarSnapshotDescuento(venta);

        var parametros = await PrecioLista.ParametrosAsync(_context);

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var oldDetallesActivos = venta.Detalles.Where(d => d.Activo).ToList();
            var oldCantidades = oldDetallesActivos
                .Where(d => d.ProductoId != null)
                .GroupBy(d => d.ProductoId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

            var newCantidades = request.Detalles
                .GroupBy(d => d.ProductoId)
                .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

            var allProductIds = oldCantidades.Keys.Union(newCantidades.Keys).OrderBy(pid => pid).ToList();

            if (venta.Estado == EstadoVenta.Confirmada && _context.Database.IsRelational())
            {
                foreach (var prodId in allProductIds)
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {prodId} FOR UPDATE");
                }
            }

            var productos = await _context.Productos
                .Where(p => allProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            if (newCantidades.Keys.Any(pid => !productos.ContainsKey(pid) || !productos[pid].Activo))
            {
                await transaction.RollbackAsync();
                return ServiceResult<VentaDetalleResponse>.Invalid("Uno o más productos no existen o están inactivos.");
            }

            // Las motos de una venta confirmada ya pasaron a sus clientes: se anula y se vuelve a registrar.
            if (venta.Estado == EstadoVenta.Confirmada
                && productos.Values.Any(p => p.Tipo == TipoProducto.Vehiculo))
            {
                await transaction.RollbackAsync();
                return ServiceResult<VentaDetalleResponse>.Invalid(
                    "Una venta confirmada con motos no se edita: anúlala y regístrala de nuevo.");
            }

            var motoRepetidaEdicion = MotosInventario.MotoRepetida(request.Detalles.Select(d => d.UnidadesInventarioIds));
            if (motoRepetidaEdicion is not null)
            {
                await transaction.RollbackAsync();
                return ServiceResult<VentaDetalleResponse>.Invalid(motoRepetidaEdicion);
            }

            // Si es venta confirmada, ajustar inventario según diferencia de cantidades
            if (venta.Estado == EstadoVenta.Confirmada)
            {
                foreach (var prodId in allProductIds)
                {
                    var prod = productos[prodId];
                    int oldQty = oldCantidades.GetValueOrDefault(prodId, 0);
                    int newQty = newCantidades.GetValueOrDefault(prodId, 0);
                    int diff = newQty - oldQty;

                    if (diff > 0)
                    {
                        if (prod.StockActual < diff)
                        {
                            await transaction.RollbackAsync();
                            return ServiceResult<VentaDetalleResponse>.Invalid(
                                $"Stock insuficiente para el producto '{prod.Nombre}'. Stock disponible: {prod.StockActual}, solicitado adicional: {diff}.");
                        }
                        prod.StockActual -= diff;
                        prod.FechaModificacion = DateTime.UtcNow;
                        _context.MovimientosInventario.Add(new MovimientoInventario
                        {
                            ProductoId    = prod.Id,
                            Tipo          = TipoMovimientoInventario.Salida,
                            Cantidad      = diff,
                            Motivo        = $"Ajuste por incremento de cantidad en venta mostrador #{venta.Id}",
                            VentaId       = venta.Id,
                            FechaCreacion = DateTime.UtcNow,
                            Activo        = true
                        });
                    }
                    else if (diff < 0)
                    {
                        int devolucion = Math.Abs(diff);
                        prod.StockActual += devolucion;
                        prod.FechaModificacion = DateTime.UtcNow;
                        _context.MovimientosInventario.Add(new MovimientoInventario
                        {
                            ProductoId    = prod.Id,
                            Tipo          = TipoMovimientoInventario.Entrada,
                            Cantidad      = devolucion,
                            Motivo        = $"Ajuste por reducción o eliminación de ítem en venta mostrador #{venta.Id}",
                            VentaId       = venta.Id,
                            FechaCreacion = DateTime.UtcNow,
                            Activo        = true
                        });
                    }
                }
            }

            foreach (var det in oldDetallesActivos)
            {
                det.Activo = false;
                det.FechaModificacion = DateTime.UtcNow;
            }

            bool requiereAprobacion = false;
            var detallesCambio = new List<AprobacionService.CambioPrecioLinea>();

            decimal subtotalGravadoTotal = 0m;
            decimal subtotalExoneradoTotal = 0m;
            decimal subtotalInafectoTotal = 0m;
            decimal subtotalGratuitoTotal = 0m;
            decimal montoIgvTotal = 0m;

            foreach (var item in request.Detalles)
            {
                var prod = productos[item.ProductoId];
                var afectacion = item.TipoAfectacionIgv ?? TipoAfectacionIgv.Gravado;
                var calculo = PrecioDeRepuesto(prod, item.Cantidad, item.PrecioUnitario, afectacion, parametros);
                if (calculo is null)
                {
                    await transaction.RollbackAsync();
                    return ServiceResult<VentaDetalleResponse>.Invalid(PrecioLista.MensajeSinTipoDeCambio);
                }
                var precioBase = calculo.Lista;
                var precioUnitario = calculo.Escrito;

                bool precioModificado = Math.Abs(precioUnitario - precioBase) > 0.001m;
                bool tieneDescuento = item.Descuento.HasValue && item.Descuento.Value > 0;

                // Una línea gratuita se cobra S/ 0.00: Gerencia la aprueba como un descuento.
                if (precioModificado || tieneDescuento || afectacion.EsGratuita())
                {
                    requiereAprobacion = true;
                    detallesCambio.Add(new AprobacionService.CambioPrecioLinea(prod.Nombre, precioBase, afectacion.EsGratuita() ? 0m : precioUnitario, item.Descuento ?? 0m));
                }

                subtotalGravadoTotal += calculo.SubtotalGravado;
                if (afectacion == TipoAfectacionIgv.Exonerado) subtotalExoneradoTotal += calculo.Total;
                if (afectacion == TipoAfectacionIgv.Inafecto) subtotalInafectoTotal += calculo.Total;
                montoIgvTotal += calculo.MontoIgv;

                var nuevoDetalle = new DetalleVenta
                {
                    VentaId = venta.Id,
                    ProductoId = prod.Id,
                    Producto = prod,
                    TipoItem = TipoItemServicio.Repuesto,
                    Cantidad = item.Cantidad,
                    PrecioUnitario = calculo.Precio.SinIgv,
                    PrecioUnitarioConIgv = calculo.Precio.ConIgv,
                    CostoUnitarioHistorico = prod.Costo,
                    TipoAfectacionIgv = afectacion,
                    SubtotalGravado = calculo.SubtotalGravado,
                    PorcentajeIgvAplicado = calculo.PorcentajeIgv,
                    MontoIgv = calculo.MontoIgv,
                    Total = calculo.Total,
                    Activo = true,
                    FechaCreacion = DateTime.UtcNow
                };
                var (motosEdicion, errorMotosEdicion) = await MotosInventario.ValidarSeleccionAsync(
                    _context, prod, item.Cantidad, item.UnidadesInventarioIds);
                if (errorMotosEdicion is not null)
                {
                    await transaction.RollbackAsync();
                    return ServiceResult<VentaDetalleResponse>.Invalid(errorMotosEdicion);
                }
                nuevoDetalle.UnidadesInventarioIds = motosEdicion;

                subtotalGratuitoTotal += nuevoDetalle.ValorReferencial;

                venta.Detalles.Add(nuevoDetalle);
                _context.DetallesVenta.Add(nuevoDetalle);
            }

            var brutosEdicion = new TotalesBrutosVenta(
                subtotalGravadoTotal,
                subtotalExoneradoTotal,
                subtotalInafectoTotal,
                subtotalGratuitoTotal,
                montoIgvTotal,
                parametros.PorcentajeIgv);
            var calculoEdicion = DescuentoGlobalCalculator.Calcular(brutosEdicion, solicitudDescuentoEdicion, _politicaDescuentos);
            if (!calculoEdicion.IsSuccess)
            {
                await transaction.RollbackAsync();
                return ServiceResult<VentaDetalleResponse>.Invalid(calculoEdicion.Error!);
            }
            DescuentoGlobalCalculator.AplicarAVenta(venta, calculoEdicion.Data!, usuarioId, DateTime.UtcNow, actualizarAuditoria: cambiaDescuentoEdicion);
            venta.FechaModificacion = DateTime.UtcNow;

            if (requiereAprobacion)
            {
                await AprobacionService.RetirarSolicitudesPendientesPorObjetivoAsync(
                    _context,
                    "Venta",
                    venta.Id.ToString(),
                    AprobacionService.ClaveEntidadVenta,
                    "Superada automáticamente por nueva modificación de precios.");

                venta.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                {
                    Id = Guid.NewGuid(),
                    Tipo = "CambioPrecio",
                    Entidad = "Venta",
                    EntidadId = venta.Id.ToString(),
                    UsuarioSolicitanteId = usuarioId,
                    FechaSolicitud = DateTime.UtcNow,
                    Estado = EstadoAprobacionGerencia.Pendiente,
                    // Gerencia lee el texto en su bandeja: qué cambia y de cuánto a cuánto.
                    DetalleCambio = AprobacionService.ResumenCambiosDePrecio(
                        venta.Estado == EstadoVenta.Confirmada ? "venta" : "cotización",
                        detallesCambio),
                    ClaveObjetivo = AprobacionService.ClaveEntidadVenta,
                    // Con un solo producto se muestra su precio de lista y el pedido; con varios, el detalle va en el texto.
                    ValorAnterior = detallesCambio.Count == 1 ? detallesCambio[0].PrecioBase : null,
                    ValorSolicitado = detallesCambio.Count == 1 ? detallesCambio[0].PrecioSolicitado : null,
                    Motivo = venta.Estado == EstadoVenta.Confirmada
                        ? "Modificación de precios en venta mostrador corregida"
                        : "Modificación de precios en cotización actualizada",
                    FechaCreacion = DateTime.UtcNow,
                    Activo = true
                });
            }
            else
            {
                if (venta.EstadoAprobacionGerencia is EstadoAprobacionGerencia.Pendiente or EstadoAprobacionGerencia.Rechazado)
                {
                    venta.EstadoAprobacionGerencia = EstadoAprobacionGerencia.NoAplica;
                    venta.ObservacionesAprobacionGerencia = null;
                }

                var solicitudesPendientes = await _context.SolicitudesAprobacion
                    .Where(s => s.Entidad == "Venta" && s.EntidadId == venta.Id.ToString() && s.Estado == EstadoAprobacionGerencia.Pendiente && s.Activo)
                    .ToListAsync();

                foreach (var sol in solicitudesPendientes)
                {
                    sol.Activo = false;
                    sol.ObservacionesRespuesta = "Retirada automáticamente por restablecimiento de precios a catálogo.";
                    sol.FechaRespuesta = DateTime.UtcNow;
                    sol.FechaModificacion = DateTime.UtcNow;
                }
            }

            if (request.ReportarAYamaha.HasValue)
            {
                venta.ReportarAYamaha = request.ReportarAYamaha.Value;
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            if (cambiaDescuentoEdicion)
            {
                await RegistrarAuditoriaDescuentoAsync(venta.Id, usuarioId, descuentoAnteriorEdicion, venta);
                await CargarUsuarioDescuentoSiFaltaAsync(venta);
            }

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<ServiceResult<VentaDetalleResponse>> ConfirmarCotizacionAsync(Guid id, Guid? soloClienteId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Pagos.Where(p => p.Activo))
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (soloClienteId.HasValue && venta.ClienteId != soloClienteId.Value)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (venta.Estado == EstadoVenta.Confirmada)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La venta ya se encuentra confirmada.");
        }

        if (venta.Estado == EstadoVenta.Anulada)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("No se puede confirmar una cotización que ha sido anulada.");
        }

        if (venta.Estado != EstadoVenta.Cotizacion)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("Solo se pueden confirmar ventas en estado Cotización.");
        }

        if (!venta.Cliente.Activo)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("El cliente asociado a la cotización se encuentra inactivo.");
        }

        if (venta.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Pendiente)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid(
                "No se puede confirmar la cotización porque tiene modificaciones de precio pendientes de aprobación por Gerencia.");
        }

        if (venta.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Rechazado)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid(
                "No se puede confirmar la cotización porque la modificación de precios fue rechazada por Gerencia.");
        }

        // Si la venta está ligada a una Orden de Servicio, el stock ya fue gestionado por la OS.
        if (venta.OrdenServicioId.HasValue)
        {
            venta.Estado = EstadoVenta.Confirmada;
            venta.FechaModificacion = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }

        // Venta directa: validar y descontar stock transaccionalmente
        var activeDetails = venta.Detalles.Where(d => d.Activo && d.ProductoId.HasValue).ToList();
        if (activeDetails.Count == 0)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La cotización no tiene detalles activos para confirmar.");
        }

        var cantidadesPorProducto = activeDetails
            .GroupBy(d => d.ProductoId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(d => d.Cantidad));

        var orderedProductIds = cantidadesPorProducto.Keys.OrderBy(pId => pId).ToList();

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (_context.Database.IsRelational())
            {
                foreach (var prodId in orderedProductIds)
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {prodId} FOR UPDATE");
                }
            }

            var productos = await _context.Productos
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            foreach (var (prodId, cantidadRequerida) in cantidadesPorProducto)
            {
                if (!productos.TryGetValue(prodId, out var prod) || !prod.Activo)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid("Uno o más productos de la cotización ya no existen o están inactivos.");
                }

                if (prod.StockActual < cantidadRequerida)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(
                        $"Stock insuficiente para confirmar la cotización. Producto: '{prod.Nombre}'. Stock disponible: {prod.StockActual}, solicitado: {cantidadRequerida}.");
                }
            }

            foreach (var det in activeDetails)
            {
                var prod = productos[det.ProductoId!.Value];
                prod.StockActual -= det.Cantidad;
                prod.FechaModificacion = DateTime.UtcNow;

                // Las motos elegidas tienen que seguir en stock: la cotización no las apartó.
                var errorMotos = await MotosInventario.VenderAsync(_context, venta, det, prod);
                if (errorMotos is not null)
                {
                    return ServiceResult<VentaDetalleResponse>.Invalid(errorMotos + " Edita la cotización.");
                }

                var movimiento = new MovimientoInventario
                {
                    ProductoId    = prod.Id,
                    Tipo          = TipoMovimientoInventario.Salida,
                    Cantidad      = det.Cantidad,
                    Motivo        = $"Venta #{venta.Id}",
                    VentaId       = venta.Id,
                    FechaCreacion = DateTime.UtcNow,
                    Activo        = true
                };
                _context.MovimientosInventario.Add(movimiento);
            }

            venta.Estado            = EstadoVenta.Confirmada;
            venta.FechaModificacion = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<ServiceResult<VentaDetalleResponse>> AnularAsync(Guid id, Guid? usuarioId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Pagos.Where(p => p.Activo))
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (venta.Estado == EstadoVenta.Anulada)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La venta ya se encuentra anulada.");
        }

        var estadoAnterior = venta.Estado.ToString();

        // Facturación (decisión 25/09): no se anula mientras SUNAT procesa el comprobante; si no
        // salió, sale de la cola; si SUNAT ya lo aceptó, la anulación emite una nota de crédito.
        var comprobanteActivo = venta.Comprobante is { Activo: true } && venta.Comprobante.Estado != "Anulado";
        var eraAceptada = comprobanteActivo && venta.Comprobante!.EstadoSunat
            is EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones;
        if (_registroElectronico is not null && comprobanteActivo)
        {
            var bloqueo = await _registroElectronico.PrepararAnulacionAsync(venta.Comprobante!);
            if (bloqueo is not null)
            {
                return ServiceResult<VentaDetalleResponse>.Invalid(bloqueo);
            }
        }

        var solicitudesPendientes = await _context.SolicitudesAprobacion
            .Where(s => s.Entidad == "Venta" && s.EntidadId == venta.Id.ToString() && s.Estado == EstadoAprobacionGerencia.Pendiente && s.Activo)
            .ToListAsync();

        foreach (var sol in solicitudesPendientes)
        {
            sol.Activo = false;
            sol.ObservacionesRespuesta = "Cancelada automáticamente por anulación de la venta/cotización.";
            sol.FechaRespuesta = DateTime.UtcNow;
            sol.FechaModificacion = DateTime.UtcNow;
        }

        // Si era cotización o proviene de una OS, no reponemos stock en almacén de venta directa
        if (venta.Estado == EstadoVenta.Cotizacion || venta.OrdenServicioId.HasValue)
        {
            venta.Estado            = EstadoVenta.Anulada;
            venta.FechaModificacion = DateTime.UtcNow;

            RevertirPagos(venta);

            if (venta.Comprobante != null && venta.Comprobante.Estado != "Anulado")
            {
                venta.Comprobante.Estado = "Anulado";
                venta.Comprobante.FechaModificacion = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync();

            var notaError = await EmitirNotaAnulacionSiCorrespondeAsync(venta, eraAceptada, usuarioId);

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Anular",
                "Venta",
                venta.Id.ToString(),
                new
                {
                    ValoresAnteriores = new { Estado = estadoAnterior },
                    ValoresNuevos = new { Estado = EstadoVenta.Anulada.ToString() },
                    Total = venta.Total,
                    MontoDescuento = venta.MontoDescuento,
                    OrdenServicioId = venta.OrdenServicioId,
                    NotaCreditoAnulacion = eraAceptada ? (notaError ?? "emitida") : null
                });

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }

        // Si era Confirmada de mostrador, reponer stock transaccionalmente
        var activeDetails = venta.Detalles.Where(d => d.Activo && d.ProductoId.HasValue).ToList();
        var orderedProductIds = activeDetails
            .Select(d => d.ProductoId!.Value)
            .Distinct()
            .OrderBy(pId => pId)
            .ToList();

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            if (_context.Database.IsRelational())
            {
                foreach (var prodId in orderedProductIds)
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {prodId} FOR UPDATE");
                }
            }

            var productos = await _context.Productos
                .Where(p => orderedProductIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id);

            foreach (var det in activeDetails)
            {
                if (productos.TryGetValue(det.ProductoId!.Value, out var prod))
                {
                    prod.StockActual += det.Cantidad;
                    prod.FechaModificacion = DateTime.UtcNow;

                    var movimiento = new MovimientoInventario
                    {
                        ProductoId    = prod.Id,
                        Tipo          = TipoMovimientoInventario.Entrada,
                        Cantidad      = det.Cantidad,
                        Motivo        = $"Reposición por anulación de venta #{venta.Id}",
                        VentaId       = venta.Id,
                        FechaCreacion = DateTime.UtcNow,
                        Activo        = true
                    };
                    _context.MovimientosInventario.Add(movimiento);
                }
            }

            // Las motos vuelven al stock y la unidad del cliente se da de baja si no pasó por el taller.
            await MotosInventario.RevertirVentaAsync(_context, venta.Id);

            venta.Estado            = EstadoVenta.Anulada;
            venta.FechaModificacion = DateTime.UtcNow;

            RevertirPagos(venta);

            if (venta.Comprobante != null && venta.Comprobante.Estado != "Anulado")
            {
                venta.Comprobante.Estado = "Anulado";
                venta.Comprobante.FechaModificacion = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();
            // Se cierra la transacción de stock antes de la nota de crédito, que abre la suya propia.
            await transaction.DisposeAsync();

            var notaError = await EmitirNotaAnulacionSiCorrespondeAsync(venta, eraAceptada, usuarioId);

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Anular",
                "Venta",
                venta.Id.ToString(),
                new
                {
                    ValoresAnteriores = new { Estado = estadoAnterior },
                    ValoresNuevos = new { Estado = EstadoVenta.Anulada.ToString() },
                    Total = venta.Total,
                    MontoDescuento = venta.MontoDescuento,
                    OrdenServicioId = venta.OrdenServicioId,
                    NotaCreditoAnulacion = eraAceptada ? (notaError ?? "emitida") : null
                });

            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<ServiceResult<ComprobanteResponse>> GetComprobanteAsync(Guid ventaId, Guid? soloClienteId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .FirstOrDefaultAsync(v => v.Id == ventaId && v.Activo);

        if (venta is null)
        {
            return ServiceResult<ComprobanteResponse>.NotFound();
        }

        if (soloClienteId.HasValue && venta.ClienteId != soloClienteId.Value)
        {
            return ServiceResult<ComprobanteResponse>.NotFound();
        }

        if (venta.Comprobante is null || !venta.Comprobante.Activo)
        {
            return ServiceResult<ComprobanteResponse>.NotFound();
        }

        return ServiceResult<ComprobanteResponse>.Success(MapToComprobanteResponse(venta.Comprobante));
    }

    public async Task<ServiceResult<ComprobanteResponse>> RegistrarComprobanteAsync(
        Guid ventaId, RegistrarComprobanteRequest request, Guid? usuarioId = null)
    {
        if (string.IsNullOrWhiteSpace(request.Tipo) ||
            !Enum.TryParse<TipoComprobante>(request.Tipo.Trim(), ignoreCase: true, out var tipoEnum) ||
            tipoEnum is not (TipoComprobante.Boleta or TipoComprobante.Factura))
        {
            // Las notas de crédito/débito tienen su propio flujo de emisión; este endpoint
            // solo registra el comprobante de la venta (Boleta o Factura).
            return ServiceResult<ComprobanteResponse>.Invalid("El tipo de comprobante no es válido. Solo se permite Boleta o Factura.");
        }

        var venta = await _context.Ventas
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.MetodoPago)
            .FirstOrDefaultAsync(v => v.Id == ventaId && v.Activo);

        if (venta is null)
        {
            return ServiceResult<ComprobanteResponse>.NotFound();
        }

        if (venta.Estado != EstadoVenta.Confirmada)
        {
            return ServiceResult<ComprobanteResponse>.Invalid("Solo se pueden asociar comprobantes a ventas en estado Confirmada.");
        }

        if (venta.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Pendiente)
        {
            return ServiceResult<ComprobanteResponse>.Invalid(
                "No se puede emitir comprobante mientras la venta tenga modificaciones de precio pendientes de aprobación por Gerencia.");
        }

        if (venta.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Rechazado)
        {
            return ServiceResult<ComprobanteResponse>.Invalid(
                "No se puede emitir comprobante mientras la venta tenga la aprobación gerencial rechazada.");
        }

        if (venta.Comprobante != null)
        {
            return ServiceResult<ComprobanteResponse>.Invalid("La venta ya cuenta con un comprobante registrado.");
        }

        var config = await _context.ConfiguracionesEmpresa.FirstOrDefaultAsync();
        var porcentajeIgv = config?.PorcentajeIgv ?? 18.00m;

        var metodoPrincipal = request.MetodoPagoPrincipal
            ?? venta.Pagos.OrderByDescending(p => p.Monto).FirstOrDefault()?.MetodoPago?.Nombre;

        var serieDefecto = tipoEnum == TipoComprobante.Factura ? "F003" : "B003";
        var serieFinal = string.IsNullOrWhiteSpace(request.Serie) ? serieDefecto : request.Serie.Trim().ToUpperInvariant();
        var numeroManual = string.IsNullOrWhiteSpace(request.Numero) ? null : request.Numero.Trim();

        if (serieFinal.Length == 4 && (serieFinal[0] is 'F' or 'B')
            && serieFinal[0] != (tipoEnum == TipoComprobante.Factura ? 'F' : 'B'))
        {
            return ServiceResult<ComprobanteResponse>.Invalid(serieFinal[0] == 'F'
                ? $"La serie {serieFinal} es de factura electrónica (empieza con F); una Boleta debe usar una serie que empiece con B (p. ej. B001)."
                : $"La serie {serieFinal} es de boleta electrónica (empieza con B); una Factura debe usar una serie que empiece con F (p. ej. F001).");
        }

        if (numeroManual is null && serieFinal.Length != SerieComprobanteService.LargoSerie)
        {
            return ServiceResult<ComprobanteResponse>.Invalid(
                $"Para numerar automáticamente, la serie debe tener {SerieComprobanteService.LargoSerie} caracteres (p. ej. B001). " +
                "Si es de otro talonario, escribe también el número.");
        }

        // Emisión electrónica: solo un comprobante de serie electrónica (F/B) se firma y se envía.
        // Su número lo pone el correlativo; el número a mano queda para series de papel o contingencia.
        var emitirElectronico = _registroElectronico is { EmisionAutomatica: true }
            && _registroElectronico.EsSerieElectronica(tipoEnum, serieFinal);
        if (_registroElectronico is { EmisionAutomatica: true })
        {
            if (emitirElectronico && numeroManual is not null)
            {
                return ServiceResult<ComprobanteResponse>.Invalid(
                    $"La serie {serieFinal} es electrónica: su número lo pone el sistema. Deja el número en blanco.");
            }

            if (!emitirElectronico && numeroManual is null)
            {
                return ServiceResult<ComprobanteResponse>.Invalid(
                    $"La serie {serieFinal} no es electrónica (papel o contingencia): escribe el número del talonario.");
            }

            if (emitirElectronico)
            {
                var motivo = await _registroElectronico.ValidarAsync(ventaId, tipoEnum, serieFinal, venta.Total);
                if (motivo is not null)
                {
                    return ServiceResult<ComprobanteResponse>.Invalid(motivo);
                }
            }
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            var ahora = DateTime.UtcNow;
            EmisorElectronico? emisor = null;
            CatalogosSunat.BienServicioDetraccion? bienServicioDetraccion = null;
            decimal? detraccionMonto = null;
            if (request.TieneDetraccion)
            {
                if (tipoEnum != TipoComprobante.Factura)
                {
                    return ServiceResult<ComprobanteResponse>.Invalid("La detracción solo se permite en facturas.");
                }

                emisor = await _context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo);
                if (string.IsNullOrWhiteSpace(emisor?.CuentaDetracciones))
                {
                    return ServiceResult<ComprobanteResponse>.Invalid(
                        "Configura la cuenta de detracción del emisor antes de emitir una factura con detracción.");
                }

                var codigo = string.IsNullOrWhiteSpace(request.DetraccionCodigoBienServicio)
                    ? CatalogosSunat.DetraccionCodigoBienServicioDefecto
                    : request.DetraccionCodigoBienServicio.Trim();
                bienServicioDetraccion = CatalogosSunat.DetraccionesHabilitadas.FirstOrDefault(bien => bien.Codigo == codigo);
                if (bienServicioDetraccion is null)
                {
                    return ServiceResult<ComprobanteResponse>.Invalid(
                        "El código de bien/servicio de detracción no está habilitado. Elige un código del catálogo disponible.");
                }

                detraccionMonto = decimal.Round(venta.Total * bienServicioDetraccion.Porcentaje / 100m,
                    2, MidpointRounding.AwayFromZero);
            }

            decimal? montoNetoPendiente = null;
            if (request.CondicionPago == CondicionPagoComprobante.Credito)
            {
                if (request.Cuotas is null || request.Cuotas.Count == 0)
                {
                    return ServiceResult<ComprobanteResponse>.Invalid("El comprobante al crédito necesita al menos una cuota.");
                }
                if (request.Cuotas.Any(c => c.Monto <= 0m))
                {
                    return ServiceResult<ComprobanteResponse>.Invalid("El monto de cada cuota debe ser mayor que cero.");
                }
                var fechaEmision = DateOnly.FromDateTime(HoraPeru.DesdeUtc(ahora));
                if (request.Cuotas.Any(c => c.FechaVencimiento <= fechaEmision))
                {
                    return ServiceResult<ComprobanteResponse>.Invalid(
                        "El vencimiento de cada cuota debe ser posterior a la fecha de emisión.");
                }

                montoNetoPendiente = venta.Total - (detraccionMonto ?? 0m);
                if (Math.Abs(request.Cuotas.Sum(c => c.Monto) - montoNetoPendiente.Value) > 0.01m)
                {
                    return ServiceResult<ComprobanteResponse>.Invalid(
                        "La suma de las cuotas no coincide con el monto neto pendiente de pago.");
                }
            }

            // Correlativo con bloqueo de fila sobre SerieComprobante (nunca MAX()+1), dentro
            // de esta misma transacción de emisión. Un número escrito a mano sube el contador
            // para que la numeración automática no lo repita después.
            var series = new SerieComprobanteService(_context);
            string numeroFinal;
            if (numeroManual is not null)
            {
                numeroFinal = numeroManual;
                await series.RegistrarNumeroManualAsync(tipoEnum, serieFinal, numeroManual);
            }
            else
            {
                var siguiente = await series.ReservarSiguienteNumeroAsync(tipoEnum, serieFinal);
                numeroFinal = siguiente.ToString("D6");
            }

            var comprobante = new Comprobante
            {
                VentaId              = ventaId,
                Tipo                 = tipoEnum.ToString(),
                Serie                = serieFinal,
                Numero               = numeroFinal,
                Estado               = "Emitido",
                Activo               = true,
                FechaCreacion        = ahora,
                SubtotalGravado      = venta.SubtotalGravado,
                SubtotalExonerado    = venta.SubtotalExonerado,
                SubtotalInafecto     = venta.SubtotalInafecto,
                SubtotalGratuito     = venta.SubtotalGratuito,
                PorcentajeIgv        = porcentajeIgv,
                MontoIgv             = venta.MontoIgv,
                Total                = venta.Total,
                MetodoPagoPrincipal  = metodoPrincipal,
                Observaciones        = string.IsNullOrWhiteSpace(request.Observaciones) ? null : request.Observaciones.Trim(),
                OrdenServicioId      = venta.OrdenServicioId,
                TieneDetraccion      = request.TieneDetraccion,
                CodigoTipoOperacion  = request.TieneDetraccion ? CatalogosSunat.OperacionSujetaDetraccion : CatalogosSunat.OperacionVentaInterna,
                DetraccionCodigoBienServicio = bienServicioDetraccion?.Codigo,
                DetraccionPorcentaje = bienServicioDetraccion?.Porcentaje,
                DetraccionMonto      = detraccionMonto,
                DetraccionCuentaBanco = request.TieneDetraccion ? emisor!.CuentaDetracciones : null,
                DetraccionMedioPagoCodigo = request.TieneDetraccion
                    ? emisor!.MedioPagoDetraccionCodigo ?? CatalogosSunat.DetraccionMedioPagoDefecto : null,
                CondicionPago        = request.CondicionPago,
                MontoNetoPendiente   = montoNetoPendiente
            };
            DescuentoGlobalCalculator.CopiarAComprobante(venta, comprobante);

            if (request.CondicionPago == CondicionPagoComprobante.Credito)
            {
                foreach (var cuota in request.Cuotas!)
                {
                    comprobante.Cuotas.Add(new CuotaComprobante
                    {
                        Numero = cuota.Numero,
                        Monto = cuota.Monto,
                        FechaVencimiento = cuota.FechaVencimiento,
                        Activo = true,
                        FechaCreacion = ahora
                    });
                }
            }

            _context.Comprobantes.Add(comprobante);

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync();
                return ServiceResult<ComprobanteResponse>.Invalid(EsNumeroRepetido(ex)
                    ? $"Ya existe un comprobante {comprobante.Tipo} {comprobante.Serie}-{comprobante.Numero}."
                    : "La venta ya cuenta con un comprobante registrado.");
            }

            if (emitirElectronico)
            {
                // Firma y encola en la misma transacción: si no se puede firmar, no queda registrado.
                var firma = await _registroElectronico!.FirmarYEncolarAsync(comprobante.Id, usuarioId);
                if (!firma.IsSuccess)
                {
                    await transaction.RollbackAsync();
                    return ServiceResult<ComprobanteResponse>.Invalid(firma.Error ?? "No se pudo firmar el comprobante.");
                }
            }

            await transaction.CommitAsync();

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Crear",
                "Comprobante",
                comprobante.Id.ToString(),
                new
                {
                    VentaId = ventaId,
                    Tipo = comprobante.Tipo,
                    Serie = comprobante.Serie,
                    Numero = comprobante.Numero,
                    Total = comprobante.Total,
                    MontoDescuentoGlobal = comprobante.MontoDescuentoGlobal,
                    MetodoPagoPrincipal = comprobante.MetodoPagoPrincipal
                });

            return ServiceResult<ComprobanteResponse>.Success(MapToComprobanteResponse(comprobante));
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<ServiceResult<ComprobanteResponse>> AnularComprobanteAsync(Guid ventaId, Guid? usuarioId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .FirstOrDefaultAsync(v => v.Id == ventaId && v.Activo);

        if (venta is null)
        {
            return ServiceResult<ComprobanteResponse>.NotFound();
        }

        if (venta.Comprobante is null || !venta.Comprobante.Activo)
        {
            return ServiceResult<ComprobanteResponse>.NotFound();
        }

        if (venta.Comprobante.Estado == "Anulado")
        {
            return ServiceResult<ComprobanteResponse>.Invalid("El comprobante ya se encuentra anulado.");
        }

        var eraAceptada = venta.Comprobante.EstadoSunat
            is EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones;

        if (_registroElectronico is not null)
        {
            // Si está en trámite en SUNAT se bloquea; si no salió, sale de la cola; si fue aceptado, se permite.
            var bloqueo = await _registroElectronico.PrepararAnulacionAsync(venta.Comprobante);
            if (bloqueo is not null)
            {
                return ServiceResult<ComprobanteResponse>.Invalid(bloqueo);
            }

            // Lo que SUNAT aceptó se anula emitiendo una nota de crédito. Si no se puede emitir, no se anula.
            if (eraAceptada)
            {
                var errorNota = await _registroElectronico.EmitirNotaAnulacionAsync(venta.Comprobante.Id, usuarioId);
                if (errorNota is not null)
                {
                    return ServiceResult<ComprobanteResponse>.Invalid(
                        $"No se pudo emitir la nota de crédito de anulación: {errorNota}");
                }
            }
        }

        venta.Comprobante.Estado = "Anulado";
        venta.Comprobante.FechaModificacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "Anular",
            "Comprobante",
            venta.Comprobante.Id.ToString(),
            new
            {
                VentaId = ventaId,
                ValoresAnteriores = new { Estado = "Emitido" },
                ValoresNuevos = new { Estado = "Anulado" }
            });

        return ServiceResult<ComprobanteResponse>.Success(MapToComprobanteResponse(venta.Comprobante));
    }

    public async Task<ServiceResult<bool>> DescartarComprobanteAsync(Guid comprobanteId, Guid? usuarioId = null)
    {
        var comprobante = await _context.Comprobantes
            .Include(c => c.Venta)
            .Include(c => c.Cuotas)
            .FirstOrDefaultAsync(c => c.Id == comprobanteId);

        if (comprobante is null)
        {
            return ServiceResult<bool>.NotFound();
        }

        if (comprobante.Estado == "Anulado")
        {
            return ServiceResult<bool>.Invalid("El comprobante está anulado; no se puede descartar.");
        }

        if (comprobante.EstadoSunat != EstadoSunat.NoEnviado
            || !string.IsNullOrWhiteSpace(comprobante.SunatTicket)
            || !string.IsNullOrWhiteSpace(comprobante.CdrRutaRelativa)
            || !string.IsNullOrWhiteSpace(comprobante.XmlRutaRelativa))
        {
            return ServiceResult<bool>.Invalid(
                "Solo se puede descartar un comprobante que nunca se envió a SUNAT. Usa la comunicación de baja o una nota de crédito.");
        }

        if (comprobante.VentaId is null || comprobante.Tipo is not ("Factura" or "Boleta"))
        {
            return ServiceResult<bool>.Invalid("Solo se descarta el comprobante de una venta.");
        }

        _context.OutboxComprobantes.RemoveRange(_context.OutboxComprobantes.Where(o => o.ComprobanteId == comprobante.Id));
        _context.CuotasComprobante.RemoveRange(comprobante.Cuotas);
        _context.Comprobantes.Remove(comprobante);
        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "Descartar",
            "Comprobante",
            comprobante.Id.ToString(),
            new
            {
                VentaId = comprobante.VentaId,
                Tipo = comprobante.Tipo,
                Serie = comprobante.Serie,
                Numero = comprobante.Numero,
                Total = comprobante.Total
            });

        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<VentaDetalleResponse>> AprobacionGerenciaAsync(
        Guid ventaId,
        CRMTeamBenavides.Api.Features.OrdenesServicio.AprobacionGerenciaRequest request,
        Guid? usuarioId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Pagos.Where(p => p.Activo))
            .FirstOrDefaultAsync(v => v.Id == ventaId && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (venta.Estado == EstadoVenta.Anulada)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("No se puede modificar la aprobación de una venta anulada.");
        }

        venta.EstadoAprobacionGerencia = request.Estado;
        venta.FechaAprobacionGerencia = DateTime.UtcNow;
        venta.UsuarioAprobacionGerenciaId = usuarioId;
        venta.ObservacionesAprobacionGerencia = request.Observaciones?.Trim();
        venta.FechaModificacion = DateTime.UtcNow;

        var solicitudes = await _context.SolicitudesAprobacion
            .Where(s => s.Entidad == "Venta" && s.EntidadId == ventaId.ToString() && s.Estado == EstadoAprobacionGerencia.Pendiente)
            .ToListAsync();

        foreach (var s in solicitudes)
        {
            s.Estado = request.Estado;
            s.UsuarioAprobadorId = usuarioId;
            s.FechaRespuesta = DateTime.UtcNow;
            s.ObservacionesRespuesta = request.Observaciones?.Trim();
            s.FechaModificacion = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            request.Estado == EstadoAprobacionGerencia.Aprobado ? "AprobacionGerencia" : "RechazoGerencia",
            "Venta",
            venta.Id.ToString(),
            new
            {
                Estado = request.Estado.ToString(),
                Observaciones = request.Observaciones?.Trim(),
                Total = venta.Total
            });

        return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
    }

    private static bool TieneAfectacionInvalida(IEnumerable<CreateDetalleVentaRequest>? detalles) =>
        detalles?.Any(d => d.TipoAfectacionIgv is TipoAfectacionIgv afectacion && !Enum.IsDefined(afectacion)) == true;

    /// <summary>
    /// Un repuesto en una línea de venta: <see cref="Lista"/> es el precio de lista de hoy y
    /// <see cref="Escrito"/> el que se cobra, los dos con IGV si el repuesto lo incluye.
    /// </summary>
    private sealed record PrecioDeLinea(
        decimal Lista, decimal Escrito, PrecioDeLista Precio,
        decimal SubtotalGravado, decimal MontoIgv, decimal Total, decimal PorcentajeIgv);

    /// <summary>Null si el repuesto está en dólares y no hay tipo de cambio.</summary>
    private static PrecioDeLinea? PrecioDeRepuesto(
        Producto prod, int cantidad, decimal? escrito, TipoAfectacionIgv afectacion, ParametrosPrecio parametros)
    {
        var lista = PrecioLista.Calcular(prod, parametros.TipoCambio, parametros.PorcentajeIgv);
        if (lista is null) return null;

        var precioEscrito = escrito ?? lista.Value.Referencia;
        var precio = PrecioLista.DeEscrito(precioEscrito, prod.PrecioIncluyeIgv, afectacion, parametros.PorcentajeIgv);
        var (subtotalGravado, montoIgv, total, porcentaje) = OrdenServicioService.CalcularFinanzasLinea(
            cantidad, precio.SinIgv, afectacion, parametros.PorcentajeIgv, precio.ConIgv);
        return new PrecioDeLinea(lista.Value.Referencia, precioEscrito, precio, subtotalGravado, montoIgv, total, porcentaje);
    }

    // Ajuste de cuentas por cobrar por notas vigentes: +ND, −NC. No toca Total ni cuotas.
    private async Task<Dictionary<Guid, decimal>> CalcularAjustesNotasAsync(
        IReadOnlyCollection<Guid> comprobanteIds, CancellationToken ct = default)
    {
        if (comprobanteIds.Count == 0) return new();
        var notas = await _context.Comprobantes.AsNoTracking()
            .Where(c => c.Activo && c.ComprobanteAfectadoId != null
                && comprobanteIds.Contains(c.ComprobanteAfectadoId.Value)
                && (c.Tipo == "NotaCredito" || c.Tipo == "NotaDebito")
                && c.Estado != "Anulado" && c.EstadoSunat != EstadoSunat.Rechazado)
            .Select(c => new { Afectado = c.ComprobanteAfectadoId!.Value, c.Tipo, c.Total })
            .ToListAsync(ct);
        return notas.GroupBy(n => n.Afectado)
            .ToDictionary(g => g.Key, g => g.Sum(n => n.Tipo == "NotaDebito" ? n.Total : -n.Total));
    }

    // ajusteNotas: solo la lectura por id pasa el valor real; tras una acción se usa 0 porque ninguna acción muta notas y el front recarga.
    private static VentaDetalleResponse MapToDetalleResponse(Venta v, decimal ajusteNotas = 0m)
    {
        var totalPagado = v.Pagos.Where(p => p.Activo).Sum(p => p.Monto);
        var saldo = Math.Max(0m, v.Total + ajusteNotas - totalPagado);
        var estadoPago = saldo == 0m ? "Pagado" : (totalPagado > 0m ? "Parcial" : "Pendiente");
        var estadoComprobante = v.Comprobante == null ? "Pendiente" : v.Comprobante.Estado;

        return new VentaDetalleResponse(
            v.Id,
            v.ClienteId,
            v.Cliente.NombreCompleto,
            v.Cliente.DocumentoIdentidad,
            v.Cliente.Telefono,
            v.OrdenServicioId,
            v.Estado.ToString(),
            (int)v.Estado,
            v.Fecha,
            v.Total,
            v.Detalles
                .Where(d => d.Activo)
                .OrderBy(d => d.FechaCreacion)
                .Select(d => new DetalleVentaResponse(
                    d.Id,
                    d.ProductoId,
                    d.Producto?.Codigo,
                    d.Producto?.Nombre ?? (d.Servicio?.Nombre ?? "Ítem"),
                    d.Cantidad,
                    d.PrecioUnitario,
                    d.TipoAfectacionIgv.EsGratuita() ? 0m
                        : d.PrecioUnitarioConIgv.HasValue ? d.SubtotalGravado : d.Cantidad * d.PrecioUnitario,
                    (int)d.TipoItem,
                    d.TipoItem.ToString(),
                    d.ServicioId,
                    d.CostoUnitarioHistorico,
                    (int)d.TipoAfectacionIgv,
                    d.TipoAfectacionIgv.ToString(),
                    d.SubtotalGravado,
                    d.PorcentajeIgvAplicado,
                    d.MontoIgv,
                    d.Total,
                    d.PrecioUnitarioConIgv,
                    d.UnidadesInventarioIds.Count > 0 ? d.UnidadesInventarioIds : null,
                    ValorReferencial: d.ValorReferencial))
                .ToList(),
            v.Activo,
            v.Comprobante != null ? MapToComprobanteResponse(v.Comprobante) : null,
            v.SubtotalGravado,
            v.SubtotalExonerado,
            v.SubtotalInafecto,
            v.MontoIgv,
            totalPagado,
            saldo,
            estadoPago,
            v.Pagos
                .Where(p => p.Activo)
                .OrderBy(p => p.Fecha)
                .Select(p => new PagoResponse(
                    p.Id,
                    p.Monto,
                    p.MetodoPagoId,
                    p.MetodoPago?.Nombre ?? string.Empty,
                    p.MetodoPago?.Codigo ?? string.Empty,
                    p.Fecha,
                    p.Referencia,
                    p.EsAnticipo,
                    p.VentaId,
                    p.OrdenServicioId,
                    p.UsuarioId,
                    p.Usuario?.NombreCompleto,
                    p.Observaciones,
                    p.Activo))
                .ToList(),
            estadoComprobante,
            (int)v.EstadoAprobacionGerencia,
            v.EstadoAprobacionGerencia.ToString(),
            v.OrdenServicio?.NumeroOrden,
            v.SubtotalGratuito,
            v.ReportarAYamaha,
            v.Declarada,
            AjusteNotas: ajusteNotas,
            SubtotalBruto: TotalesBrutosVenta.Redondear(v.Total + v.MontoDescuento),
            SubtotalGravadoBruto: v.SubtotalGravadoBruto,
            TipoDescuento: v.TipoDescuento.ToString(),
            TipoDescuentoId: (int)v.TipoDescuento,
            ValorDescuento: v.ValorDescuento,
            MontoDescuento: v.MontoDescuento,
            MontoDescuentoBase: v.MontoDescuentoBase,
            MontoDescuentoIgv: v.MontoDescuentoIgv,
            FactorDescuentoSunat: v.FactorDescuentoSunat,
            PorcentajeIgvDescuento: v.PorcentajeIgvDescuento,
            CodigoDescuentoSunat: v.CodigoDescuentoSunat,
            MotivoDescuento: v.MotivoDescuento,
            DescuentoAplicadoPorId: v.DescuentoAplicadoPorId,
            DescuentoAplicadoPorNombre: v.DescuentoAplicadoPor?.NombreCompleto,
            FechaDescuento: v.FechaDescuento);
    }

    public async Task<ServiceResult<VentaDetalleResponse>> ActualizarDeclaradaAsync(
        Guid id,
        bool declarada,
        Guid? usuarioId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Servicio)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.MetodoPago)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.Usuario)
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        var valorAnterior = venta.Declarada;
        // Si el valor no cambia, no registrar modificaciones ficticias
        if (valorAnterior == declarada)
        {
            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            venta.Declarada = declarada;
            venta.FechaModificacion = DateTime.UtcNow;
            if (usuarioId.HasValue) venta.ModificadoPorId = usuarioId;

            await _context.SaveChangesAsync();

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                EventoAuditoriaTipo.Modificacion,
                "Venta",
                venta.Id.ToString(),
                new
                {
                    VentaId = venta.Id,
                    Campo = "Declarada",
                    ValorAnterior = valorAnterior,
                    ValorNuevo = declarada,
                    ValoresAnteriores = new { Declarada = valorAnterior },
                    ValoresNuevos = new { Declarada = declarada },
                    Fecha = DateTime.UtcNow
                });

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            venta.Declarada = valorAnterior;
            throw;
        }

        return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
    }

    public async Task<ServiceResult<VentaDetalleResponse>> ActualizarReportarYamahaAsync(
        Guid id,
        bool reportar,
        Guid? usuarioId = null)
    {
        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Servicio)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.MetodoPago)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.Usuario)
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        venta.ReportarAYamaha = reportar;
        venta.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) venta.ModificadoPorId = usuarioId;

        await _context.SaveChangesAsync();
        return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
    }

    public async Task<ServiceResult<VentaDetalleResponse>> AplicarDescuentoAsync(
        Guid id,
        AplicarDescuentoVentaRequest request,
        bool puedeAplicarDescuentos = false,
        Guid? soloClienteId = null,
        Guid? usuarioId = null,
        IReadOnlyCollection<string>? roles = null)
    {
        if (!puedeAplicarDescuentos || soloClienteId.HasValue)
        {
            return ServiceResult<VentaDetalleResponse>.Forbidden(MensajeSinPermisoDescuento);
        }

        var venta = await _context.Ventas
            .Include(v => v.Cliente)
            .Include(v => v.OrdenServicio)
            .Include(v => v.DescuentoAplicadoPor)
            .Include(v => v.Comprobante).ThenInclude(c => c!.Cuotas)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(v => v.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Servicio)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.MetodoPago)
            .Include(v => v.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.Usuario)
            .FirstOrDefaultAsync(v => v.Id == id && v.Activo);

        if (venta is null)
        {
            return ServiceResult<VentaDetalleResponse>.NotFound();
        }

        if (venta.Estado == EstadoVenta.Anulada)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("No se puede aplicar ni modificar el descuento de una venta anulada.");
        }

        if (venta.Comprobante != null)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid(
                "No se puede modificar el descuento de una venta que ya cuenta con comprobante registrado. Descártalo o anúlalo primero.");
        }

        if (!venta.Detalles.Any(d => d.Activo))
        {
            return ServiceResult<VentaDetalleResponse>.Invalid("La venta no tiene detalles activos para calcular el descuento.");
        }

        var parametros = await PrecioLista.ParametrosAsync(_context);
        var brutos = TotalesBrutosVenta.DesdeDetalles(venta.Detalles, venta.PorcentajeIgvDescuento ?? parametros.PorcentajeIgv);
        var solicitud = new SolicitudDescuentoGlobal(request.TipoDescuento, request.ValorDescuento, request.MotivoDescuento);
        var calculo = DescuentoGlobalCalculator.Calcular(brutos, solicitud, _politicaDescuentos, roles);
        if (!calculo.IsSuccess)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid(calculo.Error!);
        }

        var resultado = calculo.Data!;
        var totalPagado = TotalesBrutosVenta.Redondear(venta.Pagos.Where(p => p.Activo).Sum(p => p.Monto));
        if (resultado.TotalNeto < totalPagado)
        {
            return ServiceResult<VentaDetalleResponse>.Invalid(
                $"El total con descuento (S/ {resultado.TotalNeto:0.00}) no puede ser menor al monto ya pagado (S/ {totalPagado:0.00}).");
        }

        var sinCambios = venta.TipoDescuento == resultado.TipoDescuento
            && venta.ValorDescuento == resultado.ValorDescuento
            && string.Equals(venta.MotivoDescuento, resultado.MotivoNormalizado, StringComparison.Ordinal)
            && venta.MontoDescuento == resultado.MontoDescuento
            && venta.Total == resultado.TotalNeto;
        if (sinCambios)
        {
            return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
        }

        var anterior = CapturarSnapshotDescuento(venta);
        var ahora = DateTime.UtcNow;

        await using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            DescuentoGlobalCalculator.AplicarAVenta(venta, resultado, usuarioId, ahora, actualizarAuditoria: true);
            venta.FechaModificacion = ahora;
            if (usuarioId.HasValue) venta.ModificadoPorId = usuarioId;

            await _context.SaveChangesAsync();
            await RegistrarAuditoriaDescuentoAsync(venta.Id, usuarioId, anterior, venta);
            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        await CargarUsuarioDescuentoSiFaltaAsync(venta);
        return ServiceResult<VentaDetalleResponse>.Success(MapToDetalleResponse(venta));
    }

    private sealed record SnapshotDescuento(
        string TipoDescuento,
        decimal? ValorDescuento,
        decimal MontoDescuento,
        decimal MontoDescuentoBase,
        decimal MontoDescuentoIgv,
        string? MotivoDescuento,
        decimal Total);

    private static SnapshotDescuento CapturarSnapshotDescuento(Venta v) => new(
        v.TipoDescuento.ToString(),
        v.ValorDescuento,
        v.MontoDescuento,
        v.MontoDescuentoBase,
        v.MontoDescuentoIgv,
        v.MotivoDescuento,
        v.Total);

    private static ServiceResult<SolicitudDescuentoGlobal> ResolverSolicitudDescuentoCreacion(
        CreateVentaRequest request,
        bool puedeAplicarDescuentos)
    {
        if (request.TipoDescuento.HasValue && !Enum.IsDefined(request.TipoDescuento.Value))
        {
            return ServiceResult<SolicitudDescuentoGlobal>.Invalid("El tipo de descuento indicado no es válido.");
        }

        var tipo = request.TipoDescuento ?? TipoDescuento.Ninguno;
        var intentaAplicar = tipo != TipoDescuento.Ninguno
            || (request.ValorDescuento.HasValue && request.ValorDescuento.Value != 0m)
            || !string.IsNullOrWhiteSpace(request.MotivoDescuento);

        if (intentaAplicar && !puedeAplicarDescuentos)
        {
            return ServiceResult<SolicitudDescuentoGlobal>.Forbidden(MensajeSinPermisoDescuento);
        }

        return ServiceResult<SolicitudDescuentoGlobal>.Success(
            new SolicitudDescuentoGlobal(tipo, request.ValorDescuento, request.MotivoDescuento));
    }

    private static ServiceResult<(SolicitudDescuentoGlobal Solicitud, bool Cambia)> ResolverSolicitudDescuentoEdicion(
        Venta venta,
        ActualizarVentaRequest request,
        bool puedeAplicarDescuentos)
    {
        if (request.TipoDescuento.HasValue && !Enum.IsDefined(request.TipoDescuento.Value))
        {
            return ServiceResult<(SolicitudDescuentoGlobal, bool)>.Invalid("El tipo de descuento indicado no es válido.");
        }

        if (!request.TipoDescuento.HasValue)
        {
            var enviaOtrosCampos = request.ValorDescuento.HasValue || !string.IsNullOrWhiteSpace(request.MotivoDescuento);
            if (enviaOtrosCampos)
            {
                if (!puedeAplicarDescuentos)
                {
                    return ServiceResult<(SolicitudDescuentoGlobal, bool)>.Forbidden(MensajeSinPermisoDescuento);
                }
                return ServiceResult<(SolicitudDescuentoGlobal, bool)>.Invalid(
                    "Indica el tipo de descuento (Ninguno, MontoFijo o Porcentaje) para modificar el descuento global.");
            }

            // Sin campos de descuento en la solicitud: se conserva el descuento actual y se recalcula desde las nuevas líneas brutas.
            var actual = venta.TipoDescuento != TipoDescuento.Ninguno
                ? new SolicitudDescuentoGlobal(venta.TipoDescuento, venta.ValorDescuento, venta.MotivoDescuento)
                : SolicitudDescuentoGlobal.Ninguno;
            return ServiceResult<(SolicitudDescuentoGlobal, bool)>.Success((actual, false));
        }

        var nuevoTipo = request.TipoDescuento.Value;
        var nuevoValor = nuevoTipo == TipoDescuento.Ninguno
            ? (request.ValorDescuento.HasValue && request.ValorDescuento.Value != 0m ? request.ValorDescuento : null)
            : request.ValorDescuento;
        var nuevoMotivo = nuevoTipo == TipoDescuento.Ninguno ? null : request.MotivoDescuento?.Trim();
        var nuevoValorRedondeado = nuevoValor.HasValue ? TotalesBrutosVenta.Redondear(nuevoValor.Value) : (decimal?)null;

        var cambia = venta.TipoDescuento != nuevoTipo
            || venta.ValorDescuento != nuevoValorRedondeado
            || !string.Equals(venta.MotivoDescuento?.Trim(), nuevoMotivo, StringComparison.Ordinal);

        if (cambia && !puedeAplicarDescuentos)
        {
            return ServiceResult<(SolicitudDescuentoGlobal, bool)>.Forbidden(MensajeSinPermisoDescuento);
        }

        return ServiceResult<(SolicitudDescuentoGlobal, bool)>.Success(
            (new SolicitudDescuentoGlobal(nuevoTipo, request.ValorDescuento, request.MotivoDescuento), cambia));
    }

    private Task RegistrarAuditoriaDescuentoAsync(Guid ventaId, Guid? usuarioId, SnapshotDescuento? anterior, Venta actual)
    {
        var accion = actual.TipoDescuento == TipoDescuento.Ninguno ? "QuitarDescuento" : "AplicarDescuento";
        return _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            accion,
            "Venta",
            ventaId.ToString(),
            new
            {
                VentaId = ventaId,
                CodigoDescuentoSunat = actual.CodigoDescuentoSunat,
                ValoresAnteriores = anterior,
                ValoresNuevos = CapturarSnapshotDescuento(actual),
                Fecha = DateTime.UtcNow
            });
    }

    private async Task CargarUsuarioDescuentoSiFaltaAsync(Venta venta)
    {
        if (venta.DescuentoAplicadoPorId is Guid uid && venta.DescuentoAplicadoPor?.Id != uid)
        {
            venta.DescuentoAplicadoPor = await _context.Usuarios
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == uid);
        }
    }

    /// <summary>La base rechazó el número porque ese tipo, serie y número ya existe.</summary>
    private static bool EsNumeroRepetido(DbUpdateException ex) =>
        ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation } pg
        && (pg.ConstraintName?.Contains("Tipo_Serie_Numero", StringComparison.Ordinal) ?? false);

    /// <summary>
    /// Revierte los pagos de una venta al anularla (decisión 25/09): los marca inactivos para que
    /// salgan del saldo y de caja. Es reversible (borrado lógico) y queda en la auditoría.
    /// </summary>
    private static void RevertirPagos(Venta venta)
    {
        foreach (var pago in venta.Pagos.Where(p => p.Activo))
        {
            pago.Activo = false;
            pago.FechaModificacion = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Si el comprobante estaba aceptado por SUNAT, emite la nota de crédito de anulación. Devuelve
    /// el error si no se pudo emitir (la venta ya quedó anulada), o null si se emitió o no aplicaba.
    /// </summary>
    private async Task<string?> EmitirNotaAnulacionSiCorrespondeAsync(Venta venta, bool eraAceptada, Guid? usuarioId)
    {
        if (!eraAceptada || _registroElectronico is null || venta.Comprobante is null)
        {
            return null;
        }

        return await _registroElectronico.EmitirNotaAnulacionAsync(venta.Comprobante.Id, usuarioId);
    }

    private static ComprobanteResponse MapToComprobanteResponse(Comprobante c) => new(
        c.Id,
        c.VentaId ?? Guid.Empty,
        c.Tipo,
        c.Serie,
        c.Numero,
        c.Estado,
        c.FechaCreacion,
        c.Activo,
        c.SubtotalGravado,
        c.SubtotalExonerado,
        c.SubtotalInafecto,
        c.PorcentajeIgv,
        c.MontoIgv,
        c.Total,
        c.MetodoPagoPrincipal,
        c.Observaciones,
        c.OrdenServicioId,
        c.SubtotalGratuito,
        c.EstadoSunat.ToString(),
        c.SunatDescripcionRespuesta,
        c.CondicionPago.ToString(),
        c.TieneDetraccion,
        c.DetraccionMonto,
        c.DetraccionPorcentaje,
        c.DetraccionCuentaBanco,
        c.DetraccionMedioPagoCodigo,
        c.CodigoTipoOperacion,
        c.MontoNetoPendiente,
        c.Cuotas.OrderBy(cuota => cuota.Numero)
            .Select(cuota => new CuotaComprobanteResponse(cuota.Numero, cuota.Monto, cuota.FechaVencimiento)).ToList(),
        SubtotalGravadoBruto: c.SubtotalGravadoBruto,
        MontoDescuentoGlobal: c.MontoDescuentoGlobal,
        MontoDescuentoBase: c.MontoDescuentoBase,
        MontoDescuentoIgv: c.MontoDescuentoIgv,
        FactorDescuentoSunat: c.FactorDescuentoSunat,
        CodigoDescuentoSunat: c.CodigoDescuentoSunat,
        MotivoDescuento: c.MotivoDescuento);
}

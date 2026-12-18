using System.Text.RegularExpressions;
using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Arma el <see cref="DocumentoElectronico"/> de un comprobante con su venta, sus líneas y el
/// emisor, y junta todo lo que impediría que SUNAT lo acepte antes de firmarlo.
/// </summary>
public static partial class MapeadorDocumentoElectronico
{
    private const int LargoMaximoDescripcion = 500;

    public sealed record Resultado(DocumentoElectronico? Documento, IReadOnlyList<string> Errores)
    {
        public bool EsValido => Documento is not null && Errores.Count == 0;
    }

    /// <param name="comprobante">Con <c>Cuotas</c>, <c>Venta.Cliente</c> y <c>Venta.Detalles</c> (con Producto y Servicio) cargados.</param>
    /// <param name="descripcionesOrigen">Descripción escrita en la OS, por <c>DetalleServicioOrigenId</c>.</param>
    /// <param name="seriesPorLinea">Series (VIN) de las motos vendidas, por id de la línea.</param>
    public static Resultado Mapear(
        Comprobante comprobante,
        EmisorElectronico emisor,
        IReadOnlyDictionary<Guid, string>? descripcionesOrigen = null,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>>? seriesPorLinea = null)
    {
        var errores = new List<string>();
        descripcionesOrigen ??= new Dictionary<Guid, string>();
        seriesPorLinea ??= new Dictionary<Guid, IReadOnlyList<string>>();

        ValidarEmisor(emisor, errores);

        if (!Enum.TryParse<TipoComprobante>(comprobante.Tipo, ignoreCase: true, out var tipo) ||
            tipo is not (TipoComprobante.Factura or TipoComprobante.Boleta))
        {
            errores.Add("Solo se emiten facturas y boletas por aquí; las notas de crédito y débito tienen su propio flujo.");
            return new Resultado(null, errores);
        }

        if (comprobante.Venta is null)
        {
            errores.Add("El comprobante no tiene una venta asociada.");
            return new Resultado(null, errores);
        }

        var serie = (comprobante.Serie ?? string.Empty).Trim().ToUpperInvariant();
        var inicialEsperada = tipo == TipoComprobante.Factura ? 'F' : 'B';
        if (serie.Length != SerieComprobanteService.LargoSerie || serie[0] != inicialEsperada)
        {
            errores.Add($"La serie de una {Nombre(tipo)} electrónica debe tener 4 caracteres y empezar con {inicialEsperada} (p. ej. {inicialEsperada}001).");
        }

        if (!int.TryParse(comprobante.Numero?.Trim(), out var correlativo) || correlativo is < 1 or > 99_999_999)
        {
            errores.Add("El número del comprobante debe ser un entero de 1 a 99999999.");
        }

        var moneda = string.IsNullOrWhiteSpace(comprobante.Moneda) ? "PEN" : comprobante.Moneda.Trim().ToUpperInvariant();
        if (moneda is not ("PEN" or "USD"))
        {
            errores.Add($"La moneda {moneda} no está soportada.");
        }

        if (comprobante.TieneDetraccion)
        {
            if (tipo != TipoComprobante.Factura)
            {
                errores.Add("La detracción solo se permite en facturas.");
            }
            if (string.IsNullOrWhiteSpace(comprobante.DetraccionCuentaBanco))
            {
                errores.Add("Falta la cuenta de detracción del Banco de la Nación");
            }
        }

        var fechaEmision = HoraPeru.DesdeUtc(comprobante.FechaCreacion);
        if (comprobante.CondicionPago == CondicionPagoComprobante.Credito)
        {
            if (comprobante.Cuotas.Count == 0)
            {
                errores.Add("El comprobante al crédito necesita al menos una cuota.");
            }
            if (comprobante.Cuotas.Any(c => c.Monto <= 0m))
            {
                errores.Add("El monto de cada cuota debe ser mayor que cero.");
            }
            if (comprobante.Cuotas.Any(c => c.FechaVencimiento <= DateOnly.FromDateTime(fechaEmision)))
            {
                errores.Add("El vencimiento de cada cuota debe ser posterior a la fecha de emisión.");
            }

            var montoNeto = comprobante.MontoNetoPendiente
                ?? (comprobante.Total - (comprobante.TieneDetraccion ? comprobante.DetraccionMonto ?? 0m : 0m));
            if (Math.Abs(comprobante.Cuotas.Sum(c => c.Monto) - montoNeto) > 0.01m)
            {
                errores.Add("La suma de las cuotas no coincide con el monto neto pendiente de pago.");
            }
        }

        var lineas = MapearLineas(comprobante.Venta, descripcionesOrigen, seriesPorLinea, errores);
        var brutos = TotalesDocumento.Calcular(lineas);
        var descuento = MapearDescuentoGlobal(comprobante, brutos, errores);
        var totales = TotalesDocumento.Calcular(lineas, descuento);

        if (descuento is not null && comprobante.SubtotalGravado > 0m)
        {
            if (Math.Abs(totales.Gravadas - comprobante.SubtotalGravado) > 0.01m)
            {
                errores.Add($"La base gravada neta del comprobante ({comprobante.SubtotalGravado:0.00}) no cuadra con el descuento aplicado ({totales.Gravadas:0.00}).");
            }
            if (Math.Abs(totales.Igv - comprobante.MontoIgv) > 0.01m)
            {
                errores.Add($"El IGV neto del comprobante ({comprobante.MontoIgv:0.00}) no cuadra con el descuento aplicado ({totales.Igv:0.00}).");
            }
        }

        if (Math.Abs(totales.ImporteTotal - comprobante.Total) > 0.01m)
        {
            errores.Add($"El total del comprobante ({comprobante.Total:0.00}) no cuadra con la suma de sus líneas ({totales.ImporteTotal:0.00}).");
        }

        var receptor = MapearReceptor(tipo, comprobante.Venta.Cliente, totales.ImporteTotal, errores);

        if (errores.Count > 0)
        {
            return new Resultado(null, errores);
        }

        var documento = new DocumentoElectronico
        {
            Tipo = tipo,
            Serie = serie,
            Correlativo = correlativo,
            FechaEmision = fechaEmision,
            Moneda = moneda,
            Emisor = new EmisorDocumento(
                emisor.Ruc.Trim(),
                emisor.RazonSocial.Trim(),
                string.IsNullOrWhiteSpace(emisor.NombreComercial) ? null : emisor.NombreComercial.Trim(),
                emisor.DireccionFiscal.Trim(),
                emisor.Ubigeo.Trim(),
                emisor.CodigoEstablecimiento.Trim()),
            Receptor = receptor!,
            Lineas = lineas,
            NumeroOrdenServicio = comprobante.Venta.OrdenServicio?.NumeroOrden,
            CodigoTipoOperacion = comprobante.TieneDetraccion ? CatalogosSunat.OperacionSujetaDetraccion
                : comprobante.CodigoTipoOperacion ?? CatalogosSunat.OperacionVentaInterna,
            DescuentoGlobal = descuento,
            Detraccion = comprobante.TieneDetraccion ? new DetraccionDocumento(
                comprobante.DetraccionCodigoBienServicio ?? CatalogosSunat.DetraccionCodigoBienServicioDefecto,
                comprobante.DetraccionPorcentaje ?? CatalogosSunat.DetraccionPorcentajeDefecto,
                comprobante.DetraccionMonto ?? 0m,
                comprobante.DetraccionCuentaBanco ?? string.Empty,
                comprobante.DetraccionMedioPagoCodigo ?? CatalogosSunat.DetraccionMedioPagoDefecto) : null,
            CondicionPago = comprobante.CondicionPago,
            MontoNetoPendiente = comprobante.MontoNetoPendiente,
            Cuotas = comprobante.Cuotas.OrderBy(c => c.Numero)
                .Select(c => new CuotaDocumento(c.Numero, c.Monto, c.FechaVencimiento)).ToList()
        };

        return new Resultado(documento, errores);
    }

    internal static DescuentoGlobalDocumento? MapearDescuentoGlobal(
        Comprobante comprobante, TotalesDocumento brutos, List<string> errores)
    {
        var tieneAlgunDato = comprobante.MontoDescuentoGlobal != 0m
            || comprobante.MontoDescuentoBase != 0m
            || comprobante.MontoDescuentoIgv != 0m
            || !string.IsNullOrWhiteSpace(comprobante.CodigoDescuentoSunat);

        if (!tieneAlgunDato)
        {
            return null;
        }

        var codigo = string.IsNullOrWhiteSpace(comprobante.CodigoDescuentoSunat)
            ? string.Empty
            : comprobante.CodigoDescuentoSunat.Trim();
        if (codigo != CatalogosSunat.DescuentoGlobalAfectaBase)
        {
            errores.Add($"El código de descuento global SUNAT '{(codigo.Length == 0 ? "vacío" : codigo)}' no está soportado. Solo se admite el código {CatalogosSunat.DescuentoGlobalAfectaBase} (catálogo 53).");
            return null;
        }

        var montoConIgv = comprobante.MontoDescuentoGlobal;
        var montoBase = comprobante.MontoDescuentoBase;
        var montoIgv = comprobante.MontoDescuentoIgv;
        var baseBruta = comprobante.SubtotalGravadoBruto ?? brutos.Gravadas;

        if (montoConIgv <= 0m || montoBase <= 0m || montoIgv < 0m)
        {
            errores.Add("Los importes del descuento global deben ser mayores a 0 (con IGV no negativo).");
            return null;
        }

        if (brutos.Gravadas <= 0m)
        {
            errores.Add("El descuento global (SUNAT código 02) requiere al menos una operación gravada.");
            return null;
        }

        if (Math.Abs(baseBruta - brutos.Gravadas) > 0.01m)
        {
            errores.Add($"La base gravada bruta del descuento ({baseBruta:0.00}) no coincide con la suma gravada de las líneas ({brutos.Gravadas:0.00}).");
            return null;
        }

        if (Math.Abs((montoBase + montoIgv) - montoConIgv) > 0.01m)
        {
            errores.Add($"El desglose del descuento global (base {montoBase:0.00} + IGV {montoIgv:0.00}) no cuadra con el descuento total ({montoConIgv:0.00}).");
            return null;
        }

        if (montoBase >= brutos.Gravadas)
        {
            errores.Add("El descuento global sobre la base imponible debe ser menor al subtotal gravado bruto.");
            return null;
        }

        if (montoIgv > brutos.Igv)
        {
            errores.Add("El IGV del descuento global no puede superar el IGV bruto de las líneas gravadas.");
            return null;
        }

        var factor = comprobante.FactorDescuentoSunat
            ?? decimal.Round(montoBase / baseBruta, 5, MidpointRounding.AwayFromZero);
        if (factor <= 0m || factor >= 1m)
        {
            errores.Add("El factor del descuento global SUNAT debe ser mayor a 0 y menor a 1 (hasta 5 decimales).");
            return null;
        }

        var motivo = string.IsNullOrWhiteSpace(comprobante.MotivoDescuento) ? null : comprobante.MotivoDescuento.Trim();
        return new DescuentoGlobalDocumento(codigo, baseBruta, factor, montoBase, montoIgv, montoConIgv, motivo);
    }

    internal static void ValidarEmisor(EmisorElectronico emisor, List<string> errores)
    {
        if (!Ruc().IsMatch(emisor.Ruc?.Trim() ?? string.Empty))
        {
            errores.Add("El RUC del emisor debe tener 11 dígitos.");
        }
        if (string.IsNullOrWhiteSpace(emisor.RazonSocial))
        {
            errores.Add("Falta la razón social del emisor.");
        }
        if (!CuatroDigitos().IsMatch(emisor.CodigoEstablecimiento?.Trim() ?? string.Empty))
        {
            errores.Add("El código de establecimiento del emisor debe tener 4 dígitos (0000 = domicilio fiscal).");
        }
        if (!string.IsNullOrWhiteSpace(emisor.Ubigeo) && !SeisDigitos().IsMatch(emisor.Ubigeo.Trim()))
        {
            errores.Add("El ubigeo del emisor debe tener 6 dígitos.");
        }
    }

    private static List<LineaDocumento> MapearLineas(
        Venta venta,
        IReadOnlyDictionary<Guid, string> descripcionesOrigen,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> seriesPorLinea,
        List<string> errores)
    {
        var detalles = venta.Detalles
            .Where(d => d.Activo)
            .OrderBy(d => d.FechaCreacion)
            .ThenBy(d => d.Id)
            .ToList();

        if (detalles.Count == 0)
        {
            errores.Add("La venta no tiene líneas para el comprobante.");
            return [];
        }

        var lineas = new List<LineaDocumento>(detalles.Count);
        var placa = venta.OrdenServicio?.Vehiculo?.Placa?.Trim();
        foreach (var detalle in detalles)
        {
            if (detalle.Cantidad <= 0)
            {
                errores.Add("Hay una línea con cantidad 0 o negativa.");
                continue;
            }

            var (valorVenta, igv, porcentaje) = Montos(detalle);
            lineas.Add(new LineaDocumento
            {
                Orden = lineas.Count + 1,
                Descripcion = Descripcion(detalle, descripcionesOrigen, seriesPorLinea),
                CodigoInterno = detalle.Producto?.Codigo,
                CodigoProductoSunat = detalle.Producto?.CodigoProductoSunat,
                PlacaVehiculo = detalle.TipoItem == TipoItemServicio.Repuesto ? null : placa,
                CodigoUnidad = EsBien(detalle)
                    ? (string.IsNullOrWhiteSpace(detalle.Producto!.CodigoUnidadSunat) ? CatalogosSunat.UnidadBien : detalle.Producto.CodigoUnidadSunat.Trim())
                    : CatalogosSunat.UnidadServicio,
                Cantidad = detalle.Cantidad,
                Afectacion = detalle.TipoAfectacionIgv,
                ValorVenta = valorVenta,
                Igv = igv,
                PorcentajeIgv = porcentaje
            });
        }

        return lineas;
    }

    /// <summary>
    /// Valor de venta sin IGV, IGV y tasa de la línea, con los mismos montos que guardó la
    /// venta. En una gratuita, los referenciales: lo que se habría cobrado.
    /// </summary>
    internal static (decimal ValorVenta, decimal Igv, decimal Porcentaje) Montos(DetalleVenta detalle)
    {
        if (detalle.TipoAfectacionIgv.EsGratuita())
        {
            var conIgv = detalle.ValorReferencial;
            var baseImponible = detalle.PrecioUnitarioConIgv.HasValue
                ? PrecioLista.QuitarIgv(conIgv, detalle.PorcentajeIgvAplicado)
                : decimal.Round(detalle.Cantidad * detalle.PrecioUnitario, 2, MidpointRounding.AwayFromZero);
            return (baseImponible, conIgv - baseImponible, detalle.PorcentajeIgvAplicado);
        }

        return detalle.TipoAfectacionIgv == TipoAfectacionIgv.Gravado
            ? (detalle.SubtotalGravado, detalle.MontoIgv, detalle.PorcentajeIgvAplicado)
            : (detalle.Total, 0m, 0m);
    }

    internal static bool EsBien(DetalleVenta detalle) =>
        detalle.Producto is not null && detalle.TipoItem == TipoItemServicio.Repuesto;

    private static string Descripcion(
        DetalleVenta detalle,
        IReadOnlyDictionary<Guid, string> descripcionesOrigen,
        IReadOnlyDictionary<Guid, IReadOnlyList<string>> seriesPorLinea)
    {
        string? origen = null;
        if (detalle.DetalleServicioOrigenId is Guid origenId)
        {
            descripcionesOrigen.TryGetValue(origenId, out origen);
        }

        var texto = detalle.Producto?.Nombre
            ?? (string.IsNullOrWhiteSpace(origen) ? null : origen)
            ?? detalle.Servicio?.Nombre
            ?? detalle.TipoItem switch
            {
                TipoItemServicio.ManoDeObra => "MANO DE OBRA",
                TipoItemServicio.Terceros => "SERVICIO DE TERCEROS",
                TipoItemServicio.Servicio => "SERVICIO",
                _ => "REPUESTO"
            };

        if (seriesPorLinea.TryGetValue(detalle.Id, out var series) && series.Count > 0)
        {
            texto = $"{texto} - SERIE: {string.Join(", ", series)}";
        }

        texto = Espacios().Replace(texto.Trim(), " ");
        return texto.Length <= LargoMaximoDescripcion ? texto : texto[..LargoMaximoDescripcion];
    }

    private static ReceptorDocumento? MapearReceptor(TipoComprobante tipo, Cliente cliente, decimal total, List<string> errores)
    {
        var codigo = !string.IsNullOrWhiteSpace(cliente.CodigoTipoDocumentoSunat)
            ? cliente.CodigoTipoDocumentoSunat.Trim()
            : cliente.TipoDocumento switch
            {
                TipoDocumentoCliente.DNI => CatalogosSunat.DocDni,
                TipoDocumentoCliente.RUC => CatalogosSunat.DocRuc,
                _ => null
            };

        var numero = (cliente.NumeroDocumento ?? cliente.DocumentoIdentidad)?.Trim();
        var nombre = (codigo == CatalogosSunat.DocRuc && !string.IsNullOrWhiteSpace(cliente.RazonSocial)
                ? cliente.RazonSocial
                : !string.IsNullOrWhiteSpace(cliente.NombreCompleto) ? cliente.NombreCompleto : cliente.RazonSocial)
            ?.Trim();
        var direccion = string.IsNullOrWhiteSpace(cliente.Direccion) ? null : cliente.Direccion.Trim();

        if (tipo == TipoComprobante.Factura)
        {
            if (codigo != CatalogosSunat.DocRuc || !Ruc().IsMatch(numero ?? string.Empty))
            {
                errores.Add("La factura necesita un cliente con RUC de 11 dígitos; para un DNI corresponde boleta.");
                return null;
            }
        }
        else if (codigo is null || string.IsNullOrWhiteSpace(numero))
        {
            if (total > CatalogosSunat.MontoBoletaSinIdentificar)
            {
                errores.Add($"Una boleta de más de S/ {CatalogosSunat.MontoBoletaSinIdentificar:0} necesita el DNI u otro documento del cliente.");
                return null;
            }

            return new ReceptorDocumento(
                CatalogosSunat.DocVarios,
                CatalogosSunat.NumeroDocVarios,
                string.IsNullOrWhiteSpace(nombre) ? CatalogosSunat.NombreClientesVarios : nombre,
                direccion);
        }

        if (codigo == CatalogosSunat.DocDni && !Dni().IsMatch(numero!))
        {
            errores.Add("El DNI del cliente debe tener 8 dígitos.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(nombre))
        {
            errores.Add("Falta el nombre o la razón social del cliente.");
            return null;
        }

        return new ReceptorDocumento(codigo!, numero!, nombre, direccion);
    }

    private static string Nombre(TipoComprobante tipo) => tipo == TipoComprobante.Factura ? "factura" : "boleta";

    [GeneratedRegex(@"^\d{11}$")]
    private static partial Regex Ruc();

    [GeneratedRegex(@"^\d{8}$")]
    private static partial Regex Dni();

    [GeneratedRegex(@"^\d{4}$")]
    private static partial Regex CuatroDigitos();

    [GeneratedRegex(@"^\d{6}$")]
    private static partial Regex SeisDigitos();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();
}

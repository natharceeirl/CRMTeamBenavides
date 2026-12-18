using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Códigos de los catálogos de SUNAT que usa el XML UBL 2.1.</summary>
public static class CatalogosSunat
{
    // --- Catálogo 01: tipo de documento ---
    public const string TipoFactura = "01";
    public const string TipoBoleta = "03";
    public const string TipoNotaCredito = "07";
    public const string TipoNotaDebito = "08";

    public static string CodigoTipoDocumento(TipoComprobante tipo) => tipo switch
    {
        TipoComprobante.Factura => TipoFactura,
        TipoComprobante.Boleta => TipoBoleta,
        TipoComprobante.NotaCredito => TipoNotaCredito,
        TipoComprobante.NotaDebito => TipoNotaDebito,
        _ => throw new ArgumentOutOfRangeException(nameof(tipo), tipo, null)
    };

    /// <summary>Catálogo 51: venta interna.</summary>
    public const string OperacionVentaInterna = "0101";
    public const string OperacionSujetaDetraccion = "1001";

    /// <summary>Catálogo 53: descuento global que afecta la base imponible del IGV.</summary>
    public const string DescuentoGlobalAfectaBase = DescuentoGlobalCalculator.CodigoSunatAfectaBase;
    public const string UriCatalogo53 = "urn:pe:gob:sunat:cpe:see:gem:catalogos:catalogo53";

    /// <summary>Catálogo 54: mantenimiento y reparación de bienes muebles.</summary>
    public const string DetraccionCodigoBienServicioDefecto = "020";
    public const decimal DetraccionPorcentajeDefecto = 12.00m;

    public sealed record BienServicioDetraccion(string Codigo, string Descripcion, decimal Porcentaje);

    public static IReadOnlyList<BienServicioDetraccion> DetraccionesHabilitadas { get; } = Array.AsReadOnly<BienServicioDetraccion>(
    [
        new("019", "Arrendamiento de bienes", 10m),
        new(DetraccionCodigoBienServicioDefecto, "Mantenimiento y reparación de bienes muebles", DetraccionPorcentajeDefecto),
        new("022", "Otros servicios empresariales", 12m),
        new("037", "Demás servicios gravados con el IGV", 12m)
    ]);

    /// <summary>Catálogo 55: número de placa del vehículo.</summary>
    public const string AtributoNumeroPlaca = "5010";

    /// <summary>Catálogo 59: depósito en cuenta.</summary>
    public const string DetraccionMedioPagoDefecto = "001";

    // Identificadores de las condiciones y los medios de pago del UBL.
    public const string FormaPagoContado = "Contado";
    public const string FormaPagoCredito = "Credito";
    public const string PaymentTermsFormaPago = "FormaPago";
    public const string PaymentTermsDetraccion = "Detraccion";
    public const string PrefijoCuota = "Cuota";

    // --- Catálogo 06: tipo de documento de identidad ---
    public const string DocNoDomiciliadoSinRuc = "0";
    public const string DocDni = "1";
    public const string DocCarneExtranjeria = "4";
    public const string DocRuc = "6";
    public const string DocPasaporte = "7";

    /// <summary>
    /// Boleta a un cliente sin documento (permitido hasta <see cref="MontoBoletaSinIdentificar"/>).
    /// POR VERIFICAR en SUNAT Beta: código «-» (varios) del catálogo 06.
    /// </summary>
    public const string DocVarios = "-";
    public const string NumeroDocVarios = "-";
    public const string NombreClientesVarios = "CLIENTES VARIOS";

    /// <summary>Una boleta por encima de este monto (en soles) tiene que identificar al comprador.</summary>
    public const decimal MontoBoletaSinIdentificar = 700m;

    // --- Catálogo 05: tributos ---
    public sealed record Tributo(string Codigo, string Nombre, string CodigoInternacional);

    public static readonly Tributo Igv = new("1000", "IGV", "VAT");
    public static readonly Tributo Exonerado = new("9997", "EXO", "VAT");
    public static readonly Tributo Inafecto = new("9998", "INA", "FRE");
    public static readonly Tributo Gratuito = new("9996", "GRA", "FRE");

    public static Tributo TributoDe(TipoAfectacionIgv afectacion) => afectacion switch
    {
        TipoAfectacionIgv.Gravado => Igv,
        TipoAfectacionIgv.Exonerado => Exonerado,
        TipoAfectacionIgv.Inafecto => Inafecto,
        _ when afectacion.EsGratuita() => Gratuito,
        _ => throw new ArgumentOutOfRangeException(nameof(afectacion), afectacion, null)
    };

    /// <summary>Catálogo 07: tipo de afectación del IGV.</summary>
    public static string CodigoAfectacion(TipoAfectacionIgv afectacion) => afectacion switch
    {
        TipoAfectacionIgv.Gravado => "10",
        TipoAfectacionIgv.GravadoRetiroPorPremio => "11",
        TipoAfectacionIgv.GravadoRetiroPorDonacion => "12",
        TipoAfectacionIgv.GravadoRetiro => "13",
        TipoAfectacionIgv.GravadoRetiroPorPublicidad => "14",
        TipoAfectacionIgv.GravadoBonificaciones => "15",
        TipoAfectacionIgv.GravadoRetiroPorEntregaATrabajadores => "16",
        TipoAfectacionIgv.Exonerado => "20",
        TipoAfectacionIgv.Inafecto => "30",
        _ => throw new ArgumentOutOfRangeException(nameof(afectacion), afectacion, null)
    };

    // --- Catálogo 09: tipo de nota de crédito (motivos soportados; descuentos 04/05/08/09
    //     y corrección de crédito 13 quedan fuera hasta que el cliente los pida) ---
    public const string NcAnulacionOperacion = "01";
    public const string NcAnulacionPorErrorRuc = "02";
    public const string NcDevolucionTotal = "06";
    public const string NcDevolucionPorItem = "07";

    /// <summary>Motivos de nota de crédito soportados, con su descripción por defecto.</summary>
    public static readonly IReadOnlyDictionary<string, string> MotivosNotaCredito = new Dictionary<string, string>
    {
        [NcAnulacionOperacion] = "ANULACION DE LA OPERACION",
        [NcAnulacionPorErrorRuc] = "ANULACION POR ERROR EN EL RUC",
        [NcDevolucionTotal] = "DEVOLUCION TOTAL",
        [NcDevolucionPorItem] = "DEVOLUCION POR ITEM"
    };

    /// <summary>Motivos de nota de crédito que reponen la operación completa (todas las líneas).</summary>
    public static bool EsNotaCreditoTotal(string codigoMotivo) =>
        codigoMotivo is NcAnulacionOperacion or NcAnulacionPorErrorRuc or NcDevolucionTotal;

    // --- Catálogo 10: tipo de nota de débito (motivos por monto soportados) ---
    public const string NdInteresesPorMora = "01";
    public const string NdAumentoEnElValor = "02";
    public const string NdPenalidades = "03";

    /// <summary>Motivos de nota de débito soportados, con su descripción por defecto.</summary>
    public static readonly IReadOnlyDictionary<string, string> MotivosNotaDebito = new Dictionary<string, string>
    {
        [NdInteresesPorMora] = "INTERESES POR MORA",
        [NdAumentoEnElValor] = "AUMENTO EN EL VALOR",
        [NdPenalidades] = "PENALIDADES"
    };

    /// <summary>Descripción por defecto de un motivo, o null si el código no está soportado.</summary>
    public static string? DescripcionMotivo(TipoComprobante tipoNota, string codigoMotivo)
    {
        var tabla = tipoNota == TipoComprobante.NotaCredito ? MotivosNotaCredito
            : tipoNota == TipoComprobante.NotaDebito ? MotivosNotaDebito
            : null;
        return tabla is not null && tabla.TryGetValue(codigoMotivo, out var texto) ? texto : null;
    }

    // --- Catálogo 16: tipo de precio ---
    public const string PrecioUnitarioConIgv = "01";
    public const string ValorReferencialGratuito = "02";

    // --- Catálogo 52: leyendas ---
    public const string LeyendaMontoEnLetras = "1000";
    public const string LeyendaTransferenciaGratuita = "1002";
    public const string LeyendaDetraccion = "2006";
    public const string TextoDetraccion = "Operación sujeta a detracción";
    public const string TextoTransferenciaGratuita = "TRANSFERENCIA GRATUITA DE UN BIEN Y/O SERVICIO PRESTADO GRATUITAMENTE";

    // --- Catálogo 03 (UN/ECE rec 20): unidad de medida ---
    public const string UnidadBien = "NIU";
    public const string UnidadServicio = "ZZ";
}

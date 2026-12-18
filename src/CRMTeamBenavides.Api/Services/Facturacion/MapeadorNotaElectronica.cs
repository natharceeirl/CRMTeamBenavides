using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Arma el <see cref="DocumentoNota"/> de una nota de crédito/débito ya registrada, a partir de
/// sus líneas congeladas (<see cref="Comprobante.DetallesNota"/>), su motivo y el comprobante
/// afectado. Es una transformación pura y determinista: no recalcula montos, para que refirmar
/// una nota rechazada produzca el mismo XML.
/// </summary>
public static class MapeadorNotaElectronica
{
    public sealed record Resultado(DocumentoNota? Documento, IReadOnlyList<string> Errores)
    {
        public bool EsValido => Documento is not null && Errores.Count == 0;
    }

    /// <param name="nota">La nota, con <c>DetallesNota</c> y <c>ComprobanteAfectado</c> cargados.</param>
    public static Resultado Mapear(Comprobante nota, EmisorElectronico emisor)
    {
        var errores = new List<string>();
        MapeadorDocumentoElectronico.ValidarEmisor(emisor, errores);

        if (!Enum.TryParse<TipoComprobante>(nota.Tipo, ignoreCase: true, out var tipo) ||
            tipo is not (TipoComprobante.NotaCredito or TipoComprobante.NotaDebito))
        {
            errores.Add("El comprobante no es una nota de crédito ni de débito.");
            return new Resultado(null, errores);
        }

        var afectado = nota.ComprobanteAfectado;
        if (afectado is null)
        {
            errores.Add("La nota no tiene un comprobante afectado.");
            return new Resultado(null, errores);
        }

        if (!Enum.TryParse<TipoComprobante>(afectado.Tipo, ignoreCase: true, out var tipoAfectado) ||
            tipoAfectado is not (TipoComprobante.Factura or TipoComprobante.Boleta))
        {
            errores.Add("Una nota solo puede afectar a una factura o a una boleta.");
        }

        var serie = (nota.Serie ?? string.Empty).Trim().ToUpperInvariant();
        if (serie.Length != SerieComprobanteService.LargoSerie || serie[0] is not ('F' or 'B'))
        {
            errores.Add("La serie de una nota debe tener 4 caracteres y empezar con F (afecta facturas) o B (afecta boletas).");
        }

        if (!int.TryParse(nota.Numero?.Trim(), out var correlativo) || correlativo is < 1 or > 99_999_999)
        {
            errores.Add("El número de la nota debe ser un entero de 1 a 99999999.");
        }

        if (!int.TryParse(afectado.Numero?.Trim(), out var numeroAfectado) || string.IsNullOrWhiteSpace(afectado.Serie))
        {
            errores.Add("El comprobante afectado no tiene serie y número válidos.");
        }

        var codigoMotivo = (nota.CodigoMotivoNota ?? string.Empty).Trim();
        var tabla = tipo == TipoComprobante.NotaCredito ? CatalogosSunat.MotivosNotaCredito : CatalogosSunat.MotivosNotaDebito;
        if (!tabla.ContainsKey(codigoMotivo))
        {
            errores.Add($"El motivo {codigoMotivo} no está soportado para una {(tipo == TipoComprobante.NotaCredito ? "nota de crédito" : "nota de débito")}.");
        }

        var moneda = string.IsNullOrWhiteSpace(nota.Moneda) ? "PEN" : nota.Moneda.Trim().ToUpperInvariant();
        if (moneda is not ("PEN" or "USD"))
        {
            errores.Add($"La moneda {moneda} no está soportada.");
        }

        var receptor = MapearReceptor(nota, errores);
        var lineas = MapearLineas(nota, errores);
        var tieneDescuentoNota = nota.MontoDescuentoGlobal != 0m
            || nota.MontoDescuentoBase != 0m
            || nota.MontoDescuentoIgv != 0m
            || !string.IsNullOrWhiteSpace(nota.CodigoDescuentoSunat);
        if (tieneDescuentoNota)
        {
            errores.Add("Las notas de crédito y débito UBL 2.1 no admiten descuento global en cabecera (SUNAT 3277); las líneas deben venir con los importes netos prorrateados.");
        }

        var totales = TotalesDocumento.Calcular(lineas);

        if (lineas.Count > 0 && Math.Abs(totales.ImporteTotal - nota.Total) > 0.01m)
        {
            errores.Add($"El total de la nota ({nota.Total:0.00}) no cuadra con la suma de sus líneas ({totales.ImporteTotal:0.00}).");
        }

        if (errores.Count > 0)
        {
            return new Resultado(null, errores);
        }

        var documento = new DocumentoNota
        {
            Tipo = tipo,
            Serie = serie,
            Correlativo = correlativo,
            FechaEmision = HoraPeru.DesdeUtc(nota.FechaCreacion),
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
            CodigoMotivo = codigoMotivo,
            DescripcionMotivo = string.IsNullOrWhiteSpace(nota.MotivoNota)
                ? tabla[codigoMotivo]
                : nota.MotivoNota.Trim(),
            TipoDocumentoAfectado = CatalogosSunat.CodigoTipoDocumento(tipoAfectado),
            NumeracionAfectada = $"{afectado.Serie!.Trim().ToUpperInvariant()}-{numeroAfectado}"
        };

        return new Resultado(documento, errores);
    }

    private static ReceptorDocumento? MapearReceptor(Comprobante nota, List<string> errores)
    {
        if (string.IsNullOrWhiteSpace(nota.ReceptorTipoDocumento) ||
            string.IsNullOrWhiteSpace(nota.ReceptorNumeroDocumento) ||
            string.IsNullOrWhiteSpace(nota.ReceptorRazonSocial))
        {
            errores.Add("Faltan los datos del cliente en la nota (se copian del comprobante afectado).");
            return null;
        }

        return new ReceptorDocumento(
            nota.ReceptorTipoDocumento.Trim(),
            nota.ReceptorNumeroDocumento.Trim(),
            nota.ReceptorRazonSocial.Trim(),
            string.IsNullOrWhiteSpace(nota.ReceptorDireccion) ? null : nota.ReceptorDireccion.Trim());
    }

    private static List<LineaDocumento> MapearLineas(Comprobante nota, List<string> errores)
    {
        var detalles = nota.DetallesNota.Where(d => d.Activo).OrderBy(d => d.Orden).ToList();
        if (detalles.Count == 0)
        {
            errores.Add("La nota no tiene líneas.");
            return [];
        }

        return detalles.Select(d => new LineaDocumento
        {
            Orden = d.Orden,
            Descripcion = d.Descripcion,
            CodigoInterno = d.CodigoInterno,
            CodigoProductoSunat = d.CodigoProductoSunat,
            CodigoUnidad = d.CodigoUnidad,
            Cantidad = d.Cantidad,
            Afectacion = d.TipoAfectacionIgv,
            ValorVenta = d.ValorVenta,
            Igv = d.Igv,
            PorcentajeIgv = d.PorcentajeIgv
        }).ToList();
    }
}

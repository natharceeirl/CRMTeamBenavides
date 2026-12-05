using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public sealed record ResultadoEmision(
    Guid ComprobanteId,
    string NombreArchivo,
    EstadoSunat EstadoSunat,
    string? HashFirma,
    string? CodigoRespuesta,
    string? DescripcionRespuesta,
    IReadOnlyList<string> Observaciones);

/// <summary>
/// Emisión electrónica de un comprobante ya registrado: genera y firma el XML UBL 2.1, lo
/// guarda en disco con su SHA-256 y lo envía a SUNAT por <c>sendBill</c>. Todavía no está
/// conectado al registro del comprobante ni a la cola de envío (Paso 4).
/// </summary>
public interface IEmisionElectronicaService
{
    /// <summary>
    /// Genera y firma el XML. Se puede repetir mientras SUNAT no lo haya aceptado: un
    /// rechazado se corrige y se vuelve a firmar con el mismo serie-número.
    /// </summary>
    Task<ServiceResult<ResultadoEmision>> GenerarYFirmarAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default);

    /// <summary>
    /// Envía un comprobante firmado por <c>sendBill</c>: facturas siempre; boletas solo en Beta,
    /// para validar su XML (en producción van por Resumen Diario). Si SUNAT responde 1033,
    /// el comprobante queda pendiente de conciliación manual por una posible colisión de numeración.
    /// </summary>
    Task<ServiceResult<ResultadoEmision>> EnviarComprobanteAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default);

    /// <summary>Firma si hace falta (sin firmar o rechazado) y envía.</summary>
    Task<ServiceResult<ResultadoEmision>> EmitirAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default);
}

public sealed class EmisionElectronicaService : IEmisionElectronicaService
{
    private static readonly EstadoSunat[] EstadosQuePermitenFirmar =
        [EstadoSunat.NoEnviado, EstadoSunat.Firmado, EstadoSunat.Rechazado];

    private static readonly EstadoSunat[] EstadosQuePermitenEnviar =
        [EstadoSunat.Firmado, EstadoSunat.EnColaEnvio];

    private readonly ApplicationDbContext _context;
    private readonly IAlmacenamientoComprobantes _almacenamiento;
    private readonly ICertificadoDigitalProvider _certificados;
    private readonly ISunatProvider _sunat;
    private readonly IAuditoriaService _auditoria;
    private readonly FacturacionSettings _settings;
    private readonly ILogger<EmisionElectronicaService> _logger;

    public EmisionElectronicaService(
        ApplicationDbContext context,
        IAlmacenamientoComprobantes almacenamiento,
        ICertificadoDigitalProvider certificados,
        ISunatProvider sunat,
        IAuditoriaService auditoria,
        IOptions<FacturacionSettings> settings,
        ILogger<EmisionElectronicaService> logger)
    {
        _context = context;
        _almacenamiento = almacenamiento;
        _certificados = certificados;
        _sunat = sunat;
        _auditoria = auditoria;
        _settings = settings.Value;
        _logger = logger;
    }

    /// <summary>Tipos que se envían por <c>sendBill</c> (CDR síncrono): factura y notas.</summary>
    internal static bool EsNota(string? tipo) =>
        string.Equals(tipo, nameof(TipoComprobante.NotaCredito), StringComparison.OrdinalIgnoreCase)
        || string.Equals(tipo, nameof(TipoComprobante.NotaDebito), StringComparison.OrdinalIgnoreCase);

    public async Task<ServiceResult<ResultadoEmision>> GenerarYFirmarAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default)
    {
        var tipo = await _context.Comprobantes
            .Where(c => c.Id == comprobanteId && c.Activo)
            .Select(c => c.Tipo)
            .FirstOrDefaultAsync(ct);
        if (tipo is null)
        {
            return ServiceResult<ResultadoEmision>.NotFound();
        }
        if (EsNota(tipo))
        {
            return await GenerarYFirmarNotaAsync(comprobanteId, usuarioId, ct);
        }

        var comprobante = await _context.Comprobantes
            .Include(c => c.Cuotas)
            .Include(c => c.Venta).ThenInclude(v => v!.Cliente)
            .Include(c => c.Venta).ThenInclude(v => v!.OrdenServicio).ThenInclude(o => o!.Vehiculo)
            .Include(c => c.Venta).ThenInclude(v => v!.Detalles).ThenInclude(d => d.Producto)
            .Include(c => c.Venta).ThenInclude(v => v!.Detalles).ThenInclude(d => d.Servicio)
            .FirstOrDefaultAsync(c => c.Id == comprobanteId && c.Activo, ct);

        if (comprobante is null)
        {
            return ServiceResult<ResultadoEmision>.NotFound();
        }

        if (comprobante.Venta is null)
        {
            return ServiceResult<ResultadoEmision>.Invalid("El comprobante no tiene una venta asociada.");
        }

        if (comprobante.Estado == "Anulado")
        {
            return ServiceResult<ResultadoEmision>.Invalid("El comprobante está anulado.");
        }

        if (!EstadosQuePermitenFirmar.Contains(comprobante.EstadoSunat))
        {
            return ServiceResult<ResultadoEmision>.Invalid(
                $"El comprobante ya está en estado {comprobante.EstadoSunat} ante SUNAT y no se vuelve a firmar.");
        }

        var emisor = await _context.EmisoresElectronicos.FirstOrDefaultAsync(e => e.Activo, ct);
        if (emisor is null)
        {
            return ServiceResult<ResultadoEmision>.Invalid("Falta configurar el emisor electrónico (RUC, dirección y certificado).");
        }

        var mapeo = MapeadorDocumentoElectronico.Mapear(
            comprobante, emisor,
            await DescripcionesOrigenAsync(comprobante.Venta!, ct),
            await SeriesPorLineaAsync(comprobante.Venta!, ct));

        if (!mapeo.EsValido)
        {
            return ServiceResult<ResultadoEmision>.Invalid(string.Join(" ", mapeo.Errores));
        }

        var documento = mapeo.Documento!;
        XmlFirmado firmado;
        try
        {
            using var certificado = _certificados.Obtener(emisor);
            firmado = FirmadorXml.Firmar(GeneradorUbl.GenerarInvoice(documento), certificado, _settings.AlgoritmoFirma);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<ResultadoEmision>.Invalid(ex.Message);
        }

        var nombre = PaqueteSunat.NombreArchivo(documento);
        var carpeta = $"{documento.Emisor.Ruc}/{documento.FechaEmision:yyyy}/{documento.FechaEmision:MM}";
        var archivo = await _almacenamiento.GuardarAsync($"{carpeta}/{nombre}.xml", firmado.Contenido, ct);

        // El receptor queda congelado como salió en el XML firmado.
        comprobante.Moneda = documento.Moneda;
        comprobante.ReceptorTipoDocumento = documento.Receptor.TipoDocumento;
        comprobante.ReceptorNumeroDocumento = documento.Receptor.NumeroDocumento;
        comprobante.ReceptorRazonSocial = documento.Receptor.RazonSocial;
        comprobante.ReceptorDireccion = documento.Receptor.Direccion;
        comprobante.XmlRutaRelativa = archivo.RutaRelativa;
        comprobante.XmlHashSha256 = archivo.HashSha256;
        comprobante.HashFirma = firmado.DigestValue;
        comprobante.EstadoSunat = EstadoSunat.Firmado;
        comprobante.SunatCodigoRespuesta = null;
        comprobante.SunatDescripcionRespuesta = null;
        comprobante.CdrRutaRelativa = null;
        comprobante.CdrHashSha256 = null;
        comprobante.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) comprobante.ModificadoPorId = usuarioId;

        _auditoria.EncolarEventoEnTransaccion(usuarioId, EventoAuditoriaTipo.Modificacion, "Comprobante", comprobante.Id.ToString(), new
        {
            Accion = "FirmarComprobanteElectronico",
            Numeracion = documento.Numeracion,
            Archivo = archivo.RutaRelativa,
            archivo.HashSha256,
            Total = documento.Totales.ImporteTotal
        });
        await _context.SaveChangesAsync(ct);

        return ServiceResult<ResultadoEmision>.Success(new ResultadoEmision(
            comprobante.Id, nombre, comprobante.EstadoSunat, comprobante.HashFirma, null, null, []));
    }

    /// <summary>
    /// Firma una nota de crédito o débito a partir de sus líneas congeladas y su comprobante
    /// afectado. Se puede repetir mientras SUNAT no la haya aceptado (mismo serie-número).
    /// </summary>
    private async Task<ServiceResult<ResultadoEmision>> GenerarYFirmarNotaAsync(Guid comprobanteId, Guid? usuarioId, CancellationToken ct)
    {
        var nota = await _context.Comprobantes
            .Include(c => c.ComprobanteAfectado)
            .Include(c => c.DetallesNota)
            .FirstOrDefaultAsync(c => c.Id == comprobanteId && c.Activo, ct);

        if (nota is null)
        {
            return ServiceResult<ResultadoEmision>.NotFound();
        }

        if (!EstadosQuePermitenFirmar.Contains(nota.EstadoSunat))
        {
            return ServiceResult<ResultadoEmision>.Invalid(
                $"La nota ya está en estado {nota.EstadoSunat} ante SUNAT y no se vuelve a firmar.");
        }

        var emisor = await _context.EmisoresElectronicos.FirstOrDefaultAsync(e => e.Activo, ct);
        if (emisor is null)
        {
            return ServiceResult<ResultadoEmision>.Invalid("Falta configurar el emisor electrónico (RUC, dirección y certificado).");
        }

        var mapeo = MapeadorNotaElectronica.Mapear(nota, emisor);
        if (!mapeo.EsValido)
        {
            return ServiceResult<ResultadoEmision>.Invalid(string.Join(" ", mapeo.Errores));
        }

        var documento = mapeo.Documento!;
        XmlFirmado firmado;
        try
        {
            using var certificado = _certificados.Obtener(emisor);
            firmado = FirmadorXml.Firmar(GeneradorNota.Generar(documento), certificado, _settings.AlgoritmoFirma);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<ResultadoEmision>.Invalid(ex.Message);
        }

        var nombre = PaqueteSunat.NombreArchivo(documento.Emisor.Ruc, documento.CodigoTipoDocumento, documento.Serie, documento.Correlativo);
        var carpeta = $"{documento.Emisor.Ruc}/{documento.FechaEmision:yyyy}/{documento.FechaEmision:MM}";
        var archivo = await _almacenamiento.GuardarAsync($"{carpeta}/{nombre}.xml", firmado.Contenido, ct);

        nota.Moneda = documento.Moneda;
        nota.XmlRutaRelativa = archivo.RutaRelativa;
        nota.XmlHashSha256 = archivo.HashSha256;
        nota.HashFirma = firmado.DigestValue;
        nota.EstadoSunat = EstadoSunat.Firmado;
        nota.SunatCodigoRespuesta = null;
        nota.SunatDescripcionRespuesta = null;
        nota.CdrRutaRelativa = null;
        nota.CdrHashSha256 = null;
        nota.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) nota.ModificadoPorId = usuarioId;

        _auditoria.EncolarEventoEnTransaccion(usuarioId, EventoAuditoriaTipo.Modificacion, "Comprobante", nota.Id.ToString(), new
        {
            Accion = "FirmarNotaElectronica",
            Numeracion = documento.Numeracion,
            Motivo = documento.CodigoMotivo,
            Afecta = documento.NumeracionAfectada,
            Archivo = archivo.RutaRelativa,
            archivo.HashSha256,
            Total = documento.Totales.ImporteTotal
        });
        await _context.SaveChangesAsync(ct);

        return ServiceResult<ResultadoEmision>.Success(new ResultadoEmision(
            nota.Id, nombre, nota.EstadoSunat, nota.HashFirma, null, null, []));
    }

    public async Task<ServiceResult<ResultadoEmision>> EmitirAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default)
    {
        var actual = await _context.Comprobantes
            .Where(c => c.Id == comprobanteId && c.Activo)
            .Select(c => new { c.EstadoSunat, c.Tipo })
            .FirstOrDefaultAsync(ct);

        if (actual is null)
        {
            return ServiceResult<ResultadoEmision>.NotFound();
        }

        ServiceResult<ResultadoEmision>? firma = null;
        if (actual.EstadoSunat is EstadoSunat.NoEnviado or EstadoSunat.Rechazado)
        {
            firma = await GenerarYFirmarAsync(comprobanteId, usuarioId, ct);
            if (!firma.IsSuccess)
            {
                return firma;
            }
        }

        // Fuera de Beta, una boleta no se envía sola: queda firmada para el próximo Resumen Diario.
        var esBoleta = string.Equals(actual.Tipo, nameof(TipoComprobante.Boleta), StringComparison.OrdinalIgnoreCase);
        if (esBoleta && !string.Equals(_settings.Modo, FacturacionSettings.ModoBeta, StringComparison.OrdinalIgnoreCase))
        {
            if (firma is not null)
            {
                return ServiceResult<ResultadoEmision>.Success(firma.Data! with
                {
                    DescripcionRespuesta = "Firmada: irá en el próximo Resumen Diario."
                });
            }

            return ServiceResult<ResultadoEmision>.Invalid(
                $"La boleta está en estado {actual.EstadoSunat}: las boletas se informan en el Resumen Diario.");
        }

        return await EnviarComprobanteAsync(comprobanteId, usuarioId, ct);
    }

    public async Task<ServiceResult<ResultadoEmision>> EnviarComprobanteAsync(Guid comprobanteId, Guid? usuarioId = null, CancellationToken ct = default)
    {
        var comprobante = await _context.Comprobantes
            .Include(c => c.Venta)
            .FirstOrDefaultAsync(c => c.Id == comprobanteId && c.Activo, ct);

        if (comprobante is null)
        {
            return ServiceResult<ResultadoEmision>.NotFound();
        }

        // Factura y notas de crédito/débito van por sendBill (CDR síncrono) en cualquier modo.
        var esSendBill = string.Equals(comprobante.Tipo, nameof(TipoComprobante.Factura), StringComparison.OrdinalIgnoreCase)
            || EsNota(comprobante.Tipo);
        var esBoletaEnBeta = string.Equals(comprobante.Tipo, nameof(TipoComprobante.Boleta), StringComparison.OrdinalIgnoreCase)
            && string.Equals(_settings.Modo, FacturacionSettings.ModoBeta, StringComparison.OrdinalIgnoreCase);
        if (!esSendBill && !esBoletaEnBeta)
        {
            return ServiceResult<ResultadoEmision>.Invalid(
                "Solo las facturas y las notas se envían una por una; las boletas van en el Resumen Diario.");
        }

        if (!EstadosQuePermitenEnviar.Contains(comprobante.EstadoSunat) || string.IsNullOrEmpty(comprobante.XmlRutaRelativa))
        {
            return ServiceResult<ResultadoEmision>.Invalid(
                $"El comprobante está en estado {comprobante.EstadoSunat}: solo se envía uno firmado que SUNAT no haya aceptado.");
        }

        var xml = await _almacenamiento.LeerAsync(comprobante.XmlRutaRelativa, ct);
        if (xml is null)
        {
            return ServiceResult<ResultadoEmision>.Invalid("No se encontró el XML firmado en el servidor; vuelve a firmarlo.");
        }

        if (!string.Equals(AlmacenamientoComprobantesLocal.Sha256(xml), comprobante.XmlHashSha256, StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<ResultadoEmision>.Invalid("El XML firmado cambió en el servidor desde que se firmó; vuelve a firmarlo.");
        }

        var nombre = Path.GetFileNameWithoutExtension(comprobante.XmlRutaRelativa);
        var zip = PaqueteSunat.Comprimir(nombre, xml);

        RespuestaSunat respuesta;
        try
        {
            respuesta = await _sunat.EnviarComprobanteAsync($"{nombre}.zip", zip, ct);
        }
        catch (ConfiguracionFacturacionException ex)
        {
            // No salió nada: falta configuración o el ambiente del emisor no coincide con el modo.
            return ServiceResult<ResultadoEmision>.Invalid(ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Incluye el timeout de HttpClient, que llega como TaskCanceledException.
            // Resultado incierto: se puede reintentar. Si SUNAT responde 1033, toca conciliar a mano.
            _logger.LogWarning(ex, "Sin respuesta de SUNAT ({Modo}) al enviar {Archivo}", _sunat.Modo, nombre);
            const string mensaje = "No hubo respuesta de SUNAT. Se puede reintentar. Si SUNAT responde 1033, el comprobante queda pendiente de conciliación manual.";
            if (comprobante.SunatCodigoRespuesta != InterpretacionRespuestaSunat.CodigoYaRegistrado)
            {
                comprobante.SunatDescripcionRespuesta = mensaje;
            }
            comprobante.FechaModificacion = DateTime.UtcNow;
            await _context.SaveChangesAsync(ct);
            return ServiceResult<ResultadoEmision>.Invalid(mensaje);
        }

        var conciliacion = InterpretacionRespuestaSunat.EsYaRegistrado(respuesta)
            ? InterpretacionRespuestaSunat.MensajeConciliacionYaRegistrado(comprobante.Serie, comprobante.Numero, respuesta.Descripcion)
            : null;
        comprobante.SunatCodigoRespuesta = Recortar(respuesta.Codigo, 10);
        comprobante.SunatDescripcionRespuesta = conciliacion ?? Recortar(respuesta.Descripcion, 1000);
        comprobante.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) comprobante.ModificadoPorId = usuarioId;

        if (conciliacion is not null)
        {
            AuditarEnvio(comprobante, nombre, respuesta, usuarioId);
            await _context.SaveChangesAsync(ct);
            return ServiceResult<ResultadoEmision>.Invalid(conciliacion);
        }

        var resultado = InterpretacionRespuestaSunat.Interpretar(respuesta);
        var estado = InterpretacionRespuestaSunat.Estado(resultado);
        if (estado is null || resultado == ResultadoSunat.EnProceso)
        {
            // Sin respuesta concluyente, conserva el estado para corregir el envío o reintentarlo.
            await _context.SaveChangesAsync(ct);
            return ServiceResult<ResultadoEmision>.Invalid(
                $"SUNAT no procesó la factura ({respuesta.Codigo}): {respuesta.Descripcion}");
        }

        // La aceptación exige un CDR legible. Se guarda antes de cambiar el estado o declarar la venta.
        if (respuesta.CdrZip is not null)
        {
            var carpeta = Path.GetDirectoryName(comprobante.XmlRutaRelativa)!.Replace('\\', '/');
            var cdr = await _almacenamiento.GuardarAsync($"{carpeta}/R-{nombre}.zip", respuesta.CdrZip, ct);
            comprobante.CdrRutaRelativa = cdr.RutaRelativa;
            comprobante.CdrHashSha256 = cdr.HashSha256;
        }

        comprobante.EstadoSunat = estado.Value;

        // D9: lo que SUNAT aceptó queda declarado. Una nota no tiene venta: no declara nada.
        if (InterpretacionRespuestaSunat.EsAceptado(resultado) && comprobante.Venta is not null && !comprobante.Venta.Declarada)
        {
            comprobante.Venta.Declarada = true;
            comprobante.Venta.FechaModificacion = DateTime.UtcNow;
            _auditoria.EncolarEventoEnTransaccion(usuarioId, EventoAuditoriaTipo.Modificacion, "Venta", comprobante.VentaId!.Value.ToString(), new
            {
                VentaId = comprobante.VentaId,
                Campo = "Declarada",
                ValorAnterior = false,
                ValorNuevo = true,
                Origen = "SUNAT",
                ComprobanteId = comprobante.Id
            });
        }

        AuditarEnvio(comprobante, nombre, respuesta, usuarioId);
        await _context.SaveChangesAsync(ct);

        return ServiceResult<ResultadoEmision>.Success(new ResultadoEmision(
            comprobante.Id, nombre, comprobante.EstadoSunat, comprobante.HashFirma,
            comprobante.SunatCodigoRespuesta, comprobante.SunatDescripcionRespuesta, respuesta.Observaciones));
    }

    private void AuditarEnvio(Comprobante comprobante, string nombre, RespuestaSunat respuesta, Guid? usuarioId)
    {
        _auditoria.EncolarEventoEnTransaccion(usuarioId, EventoAuditoriaTipo.Modificacion, "Comprobante", comprobante.Id.ToString(), new
        {
            Accion = "EnviarComprobanteSunat",
            Modo = _sunat.Modo,
            Archivo = nombre,
            respuesta.Codigo,
            Estado = comprobante.EstadoSunat.ToString(),
            respuesta.Observaciones
        });
    }

    private async Task<IReadOnlyDictionary<Guid, string>> DescripcionesOrigenAsync(Venta venta, CancellationToken ct)
    {
        var ids = venta.Detalles
            .Where(d => d.Activo && d.DetalleServicioOrigenId.HasValue)
            .Select(d => d.DetalleServicioOrigenId!.Value)
            .Distinct()
            .ToList();

        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        return await _context.DetallesServicio
            .Where(d => ids.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, d => d.Descripcion, ct);
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> SeriesPorLineaAsync(Venta venta, CancellationToken ct)
    {
        var lineas = venta.Detalles
            .Where(d => d.Activo && d.UnidadesInventarioIds.Count > 0)
            .ToList();

        if (lineas.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<string>>();
        }

        var ids = lineas.SelectMany(d => d.UnidadesInventarioIds).Distinct().ToList();
        var series = await _context.UnidadesInventario
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.NumeroSerieVIN, ct);

        return lineas.ToDictionary(
            d => d.Id,
            d => (IReadOnlyList<string>)d.UnidadesInventarioIds
                .Where(series.ContainsKey)
                .Select(id => series[id])
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList());
    }

    private static string? Recortar(string? texto, int largo) =>
        texto is null || texto.Length <= largo ? texto : texto[..largo];
}

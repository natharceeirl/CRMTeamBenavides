using System.Text.Json;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Cola de envío a SUNAT (<see cref="OutboxComprobante"/>). Cada trabajo se reserva con
/// <c>FOR UPDATE SKIP LOCKED</c> y <c>ReservadoHastaUtc</c>; si falla, se reprograma con espera
/// creciente (1, 2, 4, 8, 16 y 32 minutos) hasta <see cref="FacturacionSettings.MaxIntentosEnvio"/>
/// y después queda fallido con aviso a Gerencia. Si SUNAT responde 1033, queda fallido de
/// inmediato con un aviso para conciliar la posible colisión de serie y número.
/// </summary>
public interface IColaComprobantesService
{
    /// <summary>Encola el envío de una factura firmada. No guarda: va en la transacción de quien llama.</summary>
    Task EncolarFacturaAsync(Guid comprobanteId, CancellationToken ct = default);

    /// <summary>Reserva y procesa hasta <paramref name="maximo"/> trabajos vencidos. Devuelve cuántos tomó.</summary>
    Task<int> ProcesarLoteAsync(CancellationToken ct = default, int maximo = 10);
}

public sealed class ColaComprobantesService(
    ApplicationDbContext context,
    IEmisionElectronicaService emision,
    ISunatProvider sunat,
    IAlmacenamientoComprobantes almacenamiento,
    IAvisosFacturacion avisos,
    IAuditoriaService auditoria,
    IOptions<FacturacionSettings> opciones,
    ILogger<ColaComprobantesService> logger) : IColaComprobantesService
{
    private static readonly TimeSpan Reserva = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan PrimeraConsultaTicket = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan EsperaTicketEnProceso = TimeSpan.FromMinutes(1);

    private readonly FacturacionSettings _settings = opciones.Value;

    public static TimeSpan Espera(int intentos) => TimeSpan.FromMinutes(Math.Min(32, Math.Pow(2, Math.Max(0, intentos - 1))));

    public Task EncolarFacturaAsync(Guid comprobanteId, CancellationToken ct = default) =>
        EncolarAsync($"factura:{comprobanteId}", OperacionSunat.EnviarFactura, comprobanteId, null, null, null, null, _settings.MaxIntentosEnvio, ct);

    public async Task<int> ProcesarLoteAsync(CancellationToken ct = default, int maximo = 10)
    {
        var trabajos = await ReservarAsync(DateTime.UtcNow, maximo, ct);
        foreach (var trabajo in trabajos)
        {
            try
            {
                trabajo.Intentos++;
                await ProcesarAsync(trabajo, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Cola SUNAT: falló el trabajo {Operacion} {Clave}", trabajo.Operacion, trabajo.IdempotencyKey);
                await ReprogramarAsync(trabajo, ex.Message, ct);
            }

            await context.SaveChangesAsync(ct);
        }

        return trabajos.Count;
    }

    private Task ProcesarAsync(OutboxComprobante trabajo, CancellationToken ct) => trabajo.Operacion switch
    {
        // Factura y notas de crédito/débito van por sendBill (ProcesarFacturaAsync).
        OperacionSunat.EnviarFactura => ProcesarFacturaAsync(trabajo, ct),
        // Resumen Diario de boletas (RC) y comunicación de baja (RA) van por sendSummary.
        OperacionSunat.EnviarResumenBoletas or OperacionSunat.ComunicacionBaja => ProcesarEnvioResumenAsync(trabajo, ct),
        OperacionSunat.ConsultarTicket => ProcesarTicketAsync(trabajo, ct),
        OperacionSunat.ConsultarCdr => ProcesarCdrAsync(trabajo, ct),
        _ => FallarAsync(trabajo, $"Operación {trabajo.Operacion} no soportada.", ct)
    };

    // --- Factura (sendBill) ---

    private async Task ProcesarFacturaAsync(OutboxComprobante trabajo, CancellationToken ct)
    {
        var comprobante = await context.Comprobantes.Include(c => c.Venta).FirstOrDefaultAsync(c => c.Id == trabajo.ComprobanteId, ct);
        if (comprobante is null || !comprobante.Activo || comprobante.Estado == "Anulado")
        {
            Cancelar(trabajo);
            return;
        }

        if (comprobante.EstadoSunat is EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones or EstadoSunat.Rechazado)
        {
            Completar(trabajo, "Ya tenía respuesta de SUNAT.");
            return;
        }

        const string codigoYaRegistrado = InterpretacionRespuestaSunat.CodigoYaRegistrado;
        // El envío guarda la respuesta antes de que la cola cierre el trabajo. Si quedó pendiente
        // entre ambos pasos, se vuelve a intentar el aviso sin repetir el envío a SUNAT.
        var resultado = comprobante.SunatCodigoRespuesta == codigoYaRegistrado
            ? null
            : await emision.EnviarComprobanteAsync(comprobante.Id, null, ct);
        var etiqueta = EmisionElectronicaService.EsNota(comprobante.Tipo) ? "Nota" : "Factura";

        switch (comprobante.EstadoSunat)
        {
            case EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones:
                Completar(trabajo, $"{comprobante.SunatCodigoRespuesta}: {comprobante.SunatDescripcionRespuesta}");
                break;

            case EstadoSunat.Rechazado:
                Completar(trabajo, $"{comprobante.SunatCodigoRespuesta}: {comprobante.SunatDescripcionRespuesta}");
                await avisos.AvisarGerenciaAsync(
                    $"{etiqueta} {comprobante.Serie}-{comprobante.Numero} rechazada",
                    $"SUNAT la rechazó ({comprobante.SunatCodigoRespuesta}): {comprobante.SunatDescripcionRespuesta}. Corrígela y vuelve a emitirla con el mismo número.",
                    nameof(Comprobante), comprobante.Id, $"sunat:rechazo:{comprobante.Id}:{comprobante.XmlHashSha256}", ct);
                break;

            case var _ when comprobante.SunatCodigoRespuesta == codigoYaRegistrado:
                var mensaje = comprobante.SunatDescripcionRespuesta
                    ?? InterpretacionRespuestaSunat.MensajeConciliacionYaRegistrado(comprobante.Serie, comprobante.Numero);
                MarcarFallido(trabajo, mensaje);
                trabajo.ProximoIntentoUtc = null;
                await avisos.AvisarGerenciaAsync(
                    $"{etiqueta} {comprobante.Serie}-{comprobante.Numero}: conciliar con SUNAT ({codigoYaRegistrado})",
                    mensaje, nameof(Comprobante), comprobante.Id, $"sunat:{codigoYaRegistrado}:{comprobante.Id}", ct);
                break;

            default:
                await ReprogramarAsync(trabajo, resultado?.Error ?? "SUNAT no procesó la factura.", ct);
                if (trabajo.Estado == EstadoOutboxComprobante.Fallido && sunat.ConsultaCdrDisponible)
                {
                    // Antes de darla por perdida se pregunta si SUNAT la tiene: la respuesta pudo perderse.
                    await EncolarAsync($"cdr:{comprobante.Id}", OperacionSunat.ConsultarCdr, comprobante.Id, null, null, null,
                        DateTime.UtcNow, 3, ct);
                }
                break;
        }
    }

    // --- Resumen Diario (sendSummary) ---

    private async Task ProcesarEnvioResumenAsync(OutboxComprobante trabajo, CancellationToken ct)
    {
        var resumen = await context.ResumenesDiarios
            .Include(r => r.Detalles).ThenInclude(d => d.Comprobante)
            .FirstOrDefaultAsync(r => r.Id == trabajo.ResumenDiarioId, ct);
        if (resumen is null)
        {
            Cancelar(trabajo);
            return;
        }

        if (resumen.Estado is not (EstadoSunat.Firmado or EstadoSunat.EnColaEnvio))
        {
            Completar(trabajo, $"El resumen ya estaba en {resumen.Estado}.");
            return;
        }

        var ruc = await RucEmisorAsync(ct);
        var xml = resumen.XmlRutaRelativa is null ? null : await almacenamiento.LeerAsync(resumen.XmlRutaRelativa, ct);
        if (xml is null || !string.Equals(AlmacenamientoComprobantesLocal.Sha256(xml), resumen.XmlHashSha256, StringComparison.OrdinalIgnoreCase))
        {
            await FallarAsync(trabajo, $"El XML de {resumen.Identificador} no está o cambió desde que se firmó.", ct);
            return;
        }

        var nombre = $"{ruc}-{resumen.Identificador}";
        RespuestaTicketSunat respuesta;
        try
        {
            respuesta = await sunat.EnviarResumenAsync($"{nombre}.zip", PaqueteSunat.Comprimir(nombre, xml), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            await ReprogramarAsync(trabajo, ex is ConfiguracionFacturacionException ? ex.Message : "Sin respuesta de SUNAT.", ct);
            return;
        }

        if (!string.IsNullOrWhiteSpace(respuesta.Ticket))
        {
            resumen.Ticket = respuesta.Ticket;
            resumen.Estado = EstadoSunat.TicketPendiente;
            resumen.FechaModificacion = DateTime.UtcNow;
            foreach (var detalle in resumen.Detalles)
            {
                detalle.Comprobante.EstadoSunat = EstadoSunat.TicketPendiente;
                detalle.Comprobante.SunatTicket = respuesta.Ticket;
                detalle.Comprobante.FechaModificacion = DateTime.UtcNow;
            }

            Completar(trabajo, $"Ticket {respuesta.Ticket}");
            await EncolarAsync($"ticket:{resumen.Identificador}", OperacionSunat.ConsultarTicket, null, resumen.Id, resumen.Identificador,
                respuesta.Ticket, DateTime.UtcNow.Add(PrimeraConsultaTicket), _settings.MaxConsultasTicket, ct);
            return;
        }

        var falta = RespuestaSunat.Excepcion(respuesta.Codigo ?? "SOAP", respuesta.Descripcion ?? string.Empty);
        if (InterpretacionRespuestaSunat.Interpretar(falta) == ResultadoSunat.Rechazado)
        {
            await RechazarResumenAsync(resumen, falta, ct);
            Completar(trabajo, $"{falta.Codigo}: {falta.Descripcion}");
            return;
        }

        await ReprogramarAsync(trabajo, $"{falta.Codigo}: {falta.Descripcion}", ct);
    }

    // --- Ticket del Resumen Diario (getStatus) ---

    private async Task ProcesarTicketAsync(OutboxComprobante trabajo, CancellationToken ct)
    {
        var resumen = await context.ResumenesDiarios
            .Include(r => r.Detalles).ThenInclude(d => d.Comprobante).ThenInclude(c => c.Venta)
            .FirstOrDefaultAsync(r => r.Id == trabajo.ResumenDiarioId, ct);
        if (resumen is null || string.IsNullOrWhiteSpace(trabajo.Ticket))
        {
            Cancelar(trabajo);
            return;
        }

        RespuestaSunat respuesta;
        try
        {
            respuesta = await sunat.ConsultarTicketAsync(trabajo.Ticket, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            await ReprogramarAsync(trabajo, ex is ConfiguracionFacturacionException ? ex.Message : "Sin respuesta de SUNAT.", ct);
            return;
        }

        var resultado = InterpretacionRespuestaSunat.Interpretar(respuesta);
        switch (resultado)
        {
            case ResultadoSunat.EnProceso:
                await ReprogramarAsync(trabajo, "El ticket sigue en proceso.", ct, EsperaTicketEnProceso);
                return;

            case ResultadoSunat.Aceptado or ResultadoSunat.AceptadoConObservaciones:
                if (!await GuardarCdrResumenAsync(resumen, respuesta, ct))
                {
                    await ReprogramarAsync(trabajo, $"No se pudo guardar el CDR de {resumen.Identificador}. Se volverá a consultar.", ct);
                    return;
                }

                resumen.SunatCodigoRespuesta = Recortar(respuesta.Codigo, 10);
                resumen.SunatDescripcionRespuesta = Recortar(respuesta.Descripcion, 1000);
                resumen.FechaModificacion = DateTime.UtcNow;
                resumen.Estado = InterpretacionRespuestaSunat.Estado(resultado)!.Value;
                foreach (var detalle in resumen.Detalles)
                {
                    AplicarAceptacion(detalle, resumen, resultado);
                }
                Completar(trabajo, $"{respuesta.Codigo}: {respuesta.Descripcion}");
                return;

            case ResultadoSunat.Rechazado:
                await GuardarCdrResumenAsync(resumen, respuesta, ct);
                await RechazarResumenAsync(resumen, respuesta, ct);
                Completar(trabajo, $"{respuesta.Codigo}: {respuesta.Descripcion}");
                return;

            default:
                await ReprogramarAsync(trabajo, $"{respuesta.Codigo}: {respuesta.Descripcion}", ct);
                return;
        }
    }

    private void AplicarAceptacion(ResumenDiarioDetalle detalle, ResumenDiario resumen, ResultadoSunat resultado)
    {
        var comprobante = detalle.Comprobante;
        var esBaja = detalle.Condicion == CondicionResumen.Anular;
        comprobante.EstadoSunat = esBaja
            ? EstadoSunat.DadoDeBaja
            : InterpretacionRespuestaSunat.Estado(resultado)!.Value;
        comprobante.SunatCodigoRespuesta = resumen.SunatCodigoRespuesta;
        comprobante.SunatDescripcionRespuesta = resumen.SunatDescripcionRespuesta;
        comprobante.FechaModificacion = DateTime.UtcNow;

        if (esBaja)
        {
            // Una factura dada de baja queda también anulada en el sistema. Su CDR original (el de
            // la factura) se conserva; el de la baja queda guardado en el resumen RA.
            comprobante.Estado = "Anulado";
        }
        else
        {
            // En un Resumen Diario (RC) el CDR del resumen vale como CDR de cada boleta.
            comprobante.CdrRutaRelativa = resumen.CdrRutaRelativa;
            comprobante.CdrHashSha256 = resumen.CdrHashSha256;
            Declarar(comprobante, resumen.Identificador);
        }
    }

    /// <summary>D9: lo que SUNAT aceptó queda declarado. Una nota no tiene venta: no declara nada.</summary>
    private void Declarar(Comprobante comprobante, string resumen)
    {
        if (comprobante.Venta is null || comprobante.Venta.Declarada)
        {
            return;
        }

        comprobante.Venta.Declarada = true;
        comprobante.Venta.FechaModificacion = DateTime.UtcNow;
        auditoria.EncolarEventoEnTransaccion(null, EventoAuditoriaTipo.Modificacion, "Venta", comprobante.VentaId!.Value.ToString(), new
        {
            VentaId = comprobante.VentaId,
            Campo = "Declarada",
            ValorAnterior = false,
            ValorNuevo = true,
            Origen = "SUNAT",
            ComprobanteId = comprobante.Id,
            Resumen = resumen
        });
    }

    private async Task<bool> GuardarCdrResumenAsync(ResumenDiario resumen, RespuestaSunat respuesta, CancellationToken ct)
    {
        if (respuesta.CdrZip is null || string.IsNullOrWhiteSpace(resumen.XmlRutaRelativa))
        {
            return false;
        }

        var carpeta = Path.GetDirectoryName(resumen.XmlRutaRelativa)!.Replace('\\', '/');
        var nombre = Path.GetFileNameWithoutExtension(resumen.XmlRutaRelativa);
        var cdr = await almacenamiento.GuardarAsync($"{carpeta}/R-{nombre}.zip", respuesta.CdrZip, ct);
        resumen.CdrRutaRelativa = cdr.RutaRelativa;
        resumen.CdrHashSha256 = cdr.HashSha256;
        return true;
    }

    /// <summary>
    /// Un Resumen Diario (RC) rechazado deja todas sus boletas rechazadas; vuelven a un resumen al
    /// corregirlas y reemitirlas. Una comunicación de baja (RA) rechazada NO invalida la factura:
    /// sigue vigente ante SUNAT (vuelve a Aceptado) y Gerencia decide si emite una nota de crédito.
    /// </summary>
    private async Task RechazarResumenAsync(ResumenDiario resumen, RespuestaSunat respuesta, CancellationToken ct)
    {
        var esBaja = resumen.Tipo == TipoLoteResumen.ComunicacionBaja;
        resumen.Estado = EstadoSunat.Rechazado;
        resumen.SunatCodigoRespuesta = Recortar(respuesta.Codigo, 10);
        resumen.SunatDescripcionRespuesta = Recortar(respuesta.Descripcion, 1000);
        resumen.FechaModificacion = DateTime.UtcNow;

        foreach (var detalle in resumen.Detalles)
        {
            detalle.Comprobante.EstadoSunat = esBaja ? EstadoSunat.Aceptado : EstadoSunat.Rechazado;
            detalle.Comprobante.SunatCodigoRespuesta = resumen.SunatCodigoRespuesta;
            detalle.Comprobante.SunatDescripcionRespuesta = esBaja
                ? Recortar($"Baja {resumen.Identificador} rechazada: {respuesta.Descripcion}. La factura sigue vigente.", 1000)
                : Recortar($"Resumen {resumen.Identificador}: {respuesta.Descripcion}", 1000);
            detalle.Comprobante.FechaModificacion = DateTime.UtcNow;
        }

        if (esBaja)
        {
            await avisos.AvisarGerenciaAsync(
                $"Comunicación de baja {resumen.Identificador} rechazada",
                $"SUNAT rechazó la baja ({respuesta.Codigo}): {respuesta.Descripcion}. La(s) factura(s) siguen vigentes ante SUNAT; emite una nota de crédito si corresponde.",
                nameof(ResumenDiario), resumen.Id, $"sunat:rechazo-ra:{resumen.Id}", ct);
        }
        else
        {
            await avisos.AvisarGerenciaAsync(
                $"Resumen {resumen.Identificador} rechazado",
                $"SUNAT rechazó el resumen de {resumen.CantidadLineas} boletas ({respuesta.Codigo}): {respuesta.Descripcion}. Corrígelas y vuelve a emitirlas.",
                nameof(ResumenDiario), resumen.Id, $"sunat:rechazo-rc:{resumen.Id}", ct);
        }
    }

    // --- Consulta por serie y número para conciliación (getStatusCdr) ---

    private async Task ProcesarCdrAsync(OutboxComprobante trabajo, CancellationToken ct)
    {
        var comprobante = await context.Comprobantes.FirstOrDefaultAsync(c => c.Id == trabajo.ComprobanteId, ct);
        if (comprobante is null || comprobante.CdrRutaRelativa is not null)
        {
            Completar(trabajo, "Sin CDR que recuperar.");
            return;
        }

        var tipo = Enum.Parse<TipoComprobante>(comprobante.Tipo, ignoreCase: true);
        var respuesta = await sunat.ConsultarCdrAsync(
            await RucEmisorAsync(ct), CatalogosSunat.CodigoTipoDocumento(tipo), comprobante.Serie!, int.Parse(comprobante.Numero!), ct);

        var cdr = respuesta.CdrZip is null ? null : LectorCdr.Leer(respuesta.CdrZip);
        if (cdr is null)
        {
            await ReprogramarAsync(trabajo, $"{respuesta.Codigo}: {respuesta.Descripcion}", ct);
            return;
        }

        var referencia = $"{comprobante.Serie}-{comprobante.Numero}";
        var mensaje = Recortar($"SUNAT tiene registrado {referencia} (código {cdr.Codigo}). " +
            "Puede ser este comprobante con la respuesta perdida o uno anterior con la misma serie y número. " +
            $"Concílialo a mano en SUNAT. Descripción del CDR: {cdr.Descripcion}", 1000);
        comprobante.SunatDescripcionRespuesta = mensaje;
        comprobante.FechaModificacion = DateTime.UtcNow;

        var etiqueta = EmisionElectronicaService.EsNota(comprobante.Tipo) ? "Nota" : "Factura";
        await avisos.AvisarGerenciaAsync($"{etiqueta} {referencia}: conciliar CDR con SUNAT", mensaje,
            nameof(Comprobante), comprobante.Id, $"sunat:conciliar-cdr:{comprobante.Id}", ct);
        Completar(trabajo, mensaje);
    }

    // --- Reserva, reprogramación y estados ---

    private async Task<List<OutboxComprobante>> ReservarAsync(DateTime ahora, int maximo, CancellationToken ct)
    {
        List<OutboxComprobante> trabajos;
        if (context.Database.IsNpgsql())
        {
            await using var transaccion = await context.Database.BeginTransactionAsync(ct);
            trabajos = await context.OutboxComprobantes
                .FromSqlInterpolated($"""
                    SELECT * FROM "OutboxComprobantes"
                    WHERE "Activo" = true
                      AND (("Estado" IN ({(int)EstadoOutboxComprobante.Pendiente}, {(int)EstadoOutboxComprobante.Indeterminado})
                            AND ("ProximoIntentoUtc" IS NULL OR "ProximoIntentoUtc" <= {ahora}))
                        OR ("Estado" = {(int)EstadoOutboxComprobante.Procesando} AND "ReservadoHastaUtc" <= {ahora}))
                    ORDER BY COALESCE("ProximoIntentoUtc", "FechaCreacion")
                    LIMIT {maximo}
                    FOR UPDATE SKIP LOCKED
                    """)
                .ToListAsync(ct);

            foreach (var trabajo in trabajos)
            {
                await context.Entry(trabajo).ReloadAsync(ct);
                Reservar(trabajo, ahora);
            }
            await context.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);
            return trabajos;
        }

        // Proveedor en memoria (pruebas): sin bloqueo real.
        trabajos = await context.OutboxComprobantes
            .Where(o => o.Activo
                && (((o.Estado == EstadoOutboxComprobante.Pendiente || o.Estado == EstadoOutboxComprobante.Indeterminado)
                        && (o.ProximoIntentoUtc == null || o.ProximoIntentoUtc <= ahora))
                    || (o.Estado == EstadoOutboxComprobante.Procesando && o.ReservadoHastaUtc <= ahora)))
            .OrderBy(o => o.ProximoIntentoUtc ?? o.FechaCreacion)
            .Take(maximo)
            .ToListAsync(ct);
        foreach (var trabajo in trabajos)
        {
            Reservar(trabajo, ahora);
        }
        await context.SaveChangesAsync(ct);
        return trabajos;
    }

    private static void Reservar(OutboxComprobante trabajo, DateTime ahora)
    {
        trabajo.Estado = EstadoOutboxComprobante.Procesando;
        trabajo.ReservadoHastaUtc = ahora.Add(Reserva);
        trabajo.FechaModificacion = ahora;
    }

    private async Task EncolarAsync(
        string clave, OperacionSunat operacion, Guid? comprobanteId, Guid? resumenId, string? referencia, string? ticket,
        DateTime? proximoIntento, int maxIntentos, CancellationToken ct)
    {
        var trabajo = context.OutboxComprobantes.Local.FirstOrDefault(o => o.IdempotencyKey == clave)
            ?? await context.OutboxComprobantes.FirstOrDefaultAsync(o => o.IdempotencyKey == clave, ct);

        if (trabajo is null)
        {
            trabajo = new OutboxComprobante { IdempotencyKey = clave, Activo = true, FechaCreacion = DateTime.UtcNow };
            context.OutboxComprobantes.Add(trabajo);
        }

        // Un trabajo con la misma clave (p. ej. la factura corregida tras un rechazo) se reinicia.
        trabajo.Operacion = operacion;
        trabajo.ComprobanteId = comprobanteId;
        trabajo.ResumenDiarioId = resumenId;
        trabajo.ReferenciaLote = referencia;
        trabajo.Ticket = ticket;
        trabajo.Estado = EstadoOutboxComprobante.Pendiente;
        trabajo.Intentos = 0;
        trabajo.MaxIntentos = Math.Max(1, maxIntentos);
        trabajo.ProximoIntentoUtc = proximoIntento;
        trabajo.ReservadoHastaUtc = null;
        trabajo.UltimoError = null;
        trabajo.FechaModificacion = DateTime.UtcNow;
    }

    private async Task ReprogramarAsync(OutboxComprobante trabajo, string error, CancellationToken ct, TimeSpan? espera = null)
    {
        if (trabajo.Intentos >= trabajo.MaxIntentos)
        {
            await FallarAsync(trabajo, error, ct);
            return;
        }

        trabajo.Estado = EstadoOutboxComprobante.Pendiente;
        trabajo.ProximoIntentoUtc = DateTime.UtcNow.Add(espera ?? Espera(trabajo.Intentos));
        trabajo.ReservadoHastaUtc = null;
        trabajo.UltimoError = Recortar(error, 500);
        trabajo.FechaModificacion = DateTime.UtcNow;
        Anotar(trabajo, "reintento", error);
    }

    private static void MarcarFallido(OutboxComprobante trabajo, string error)
    {
        trabajo.Estado = EstadoOutboxComprobante.Fallido;
        trabajo.ReservadoHastaUtc = null;
        trabajo.UltimoError = Recortar(error, 500);
        trabajo.FechaProcesadoUtc = DateTime.UtcNow;
        trabajo.FechaModificacion = DateTime.UtcNow;
        Anotar(trabajo, "fallido", error);
    }

    private async Task FallarAsync(OutboxComprobante trabajo, string error, CancellationToken ct)
    {
        MarcarFallido(trabajo, error);
        var (titulo, entidad, entidadId) = trabajo.Operacion switch
        {
            OperacionSunat.EnviarResumenBoletas or OperacionSunat.ComunicacionBaja or OperacionSunat.ConsultarTicket =>
                ($"Lote {trabajo.ReferenciaLote} sin respuesta de SUNAT", nameof(ResumenDiario), trabajo.ResumenDiarioId),
            OperacionSunat.ConsultarCdr => ("CDR de SUNAT sin recuperar", nameof(Comprobante), trabajo.ComprobanteId),
            _ => ("Comprobante sin respuesta de SUNAT", nameof(Comprobante), trabajo.ComprobanteId)
        };
        await avisos.AvisarGerenciaAsync(titulo,
            $"Se agotaron los {trabajo.Intentos} intentos: {error}. Se puede reintentar desde «emitir».",
            entidad, entidadId, $"sunat:fallido:{trabajo.Id}:{trabajo.Intentos}", ct);
    }

    private static void Completar(OutboxComprobante trabajo, string detalle)
    {
        trabajo.Estado = EstadoOutboxComprobante.Enviado;
        trabajo.ReservadoHastaUtc = null;
        trabajo.UltimoError = null;
        trabajo.FechaProcesadoUtc = DateTime.UtcNow;
        trabajo.FechaModificacion = DateTime.UtcNow;
        Anotar(trabajo, "hecho", detalle);
    }

    private static void Cancelar(OutboxComprobante trabajo)
    {
        trabajo.Estado = EstadoOutboxComprobante.Cancelado;
        trabajo.ReservadoHastaUtc = null;
        trabajo.FechaProcesadoUtc = DateTime.UtcNow;
        trabajo.FechaModificacion = DateTime.UtcNow;
        Anotar(trabajo, "cancelado", "El comprobante ya no existe o está anulado.");
    }

    /// <summary>Bitácora corta de intentos (los últimos 15), sin datos sensibles.</summary>
    private static void Anotar(OutboxComprobante trabajo, string resultado, string detalle)
    {
        var historial = new List<Dictionary<string, object?>>();
        if (!string.IsNullOrWhiteSpace(trabajo.HistorialIntentosJson))
        {
            try
            {
                historial = JsonSerializer.Deserialize<List<Dictionary<string, object?>>>(trabajo.HistorialIntentosJson) ?? [];
            }
            catch (JsonException)
            {
                historial = [];
            }
        }

        historial.Add(new Dictionary<string, object?>
        {
            ["fechaUtc"] = DateTime.UtcNow,
            ["intento"] = trabajo.Intentos,
            ["resultado"] = resultado,
            ["detalle"] = Recortar(detalle, 200)
        });

        var json = JsonSerializer.Serialize(historial.TakeLast(15));
        while (json.Length > 4000 && historial.Count > 1)
        {
            historial.RemoveAt(0);
            json = JsonSerializer.Serialize(historial.TakeLast(15));
        }
        trabajo.HistorialIntentosJson = json;
    }

    private async Task<string> RucEmisorAsync(CancellationToken ct) =>
        await context.EmisoresElectronicos.AsNoTracking().Where(e => e.Activo).Select(e => e.Ruc).FirstOrDefaultAsync(ct)
            ?? throw new ConfiguracionFacturacionException("Falta configurar el emisor electrónico.");

    private static string Recortar(string? texto, int largo) =>
        string.IsNullOrEmpty(texto) ? string.Empty : texto.Length <= largo ? texto : texto[..largo];
}

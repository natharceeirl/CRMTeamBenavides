using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public sealed record ResultadoBaja(
    Guid ResumenDiarioId,
    string Identificador,
    Guid ComprobanteId,
    EstadoSunat EstadoSunat);

/// <summary>
/// Comunicación de baja (RA-AAAAMMDD-n) de una factura ya aceptada por SUNAT, dentro de los 7
/// días calendario de su emisión. Genera el XML <c>VoidedDocuments</c>, lo firma y lo encola por
/// <c>sendSummary</c> (devuelve ticket). Reutiliza <see cref="ResumenDiario"/> con el
/// discriminador <see cref="TipoLoteResumen.ComunicacionBaja"/>. Las boletas no se dan de baja:
/// se anulan con una nota de crédito (decisión del 27/11).
/// </summary>
public interface IComunicacionBajaService
{
    Task<ServiceResult<ResultadoBaja>> DarDeBajaAsync(
        Guid comprobanteId, string motivo, Guid? usuarioId = null, CancellationToken ct = default);
}

public sealed class ComunicacionBajaService(
    ApplicationDbContext context,
    IAlmacenamientoComprobantes almacenamiento,
    ICertificadoDigitalProvider certificados,
    IAuditoriaService auditoria,
    IOptions<FacturacionSettings> opciones) : IComunicacionBajaService
{
    /// <summary>Plazo de SUNAT para comunicar la baja de una factura: 7 días calendario.</summary>
    public const int DiasPlazoBaja = 7;

    private readonly FacturacionSettings _settings = opciones.Value;

    public async Task<ServiceResult<ResultadoBaja>> DarDeBajaAsync(
        Guid comprobanteId, string motivo, Guid? usuarioId = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(motivo))
        {
            return ServiceResult<ResultadoBaja>.Invalid("La comunicación de baja necesita un motivo.");
        }

        var factura = await context.Comprobantes.FirstOrDefaultAsync(c => c.Id == comprobanteId && c.Activo, ct);
        if (factura is null)
        {
            return ServiceResult<ResultadoBaja>.NotFound();
        }

        if (!string.Equals(factura.Tipo, nameof(TipoComprobante.Factura), StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<ResultadoBaja>.Invalid(
                "La comunicación de baja es solo para facturas; una boleta se anula con una nota de crédito.");
        }

        if (factura.EstadoSunat is not (EstadoSunat.Aceptado or EstadoSunat.AceptadoConObservaciones))
        {
            return ServiceResult<ResultadoBaja>.Invalid(
                "Solo se da de baja una factura que SUNAT ya aceptó.");
        }

        if (!int.TryParse(factura.Numero?.Trim(), out var numeroFactura) || string.IsNullOrWhiteSpace(factura.Serie))
        {
            return ServiceResult<ResultadoBaja>.Invalid("La factura no tiene serie y número válidos.");
        }

        var fechaEmision = DateOnly.FromDateTime(HoraPeru.DesdeUtc(factura.FechaCreacion));
        var hoy = HoraPeru.Hoy();
        if (hoy.DayNumber - fechaEmision.DayNumber > DiasPlazoBaja)
        {
            return ServiceResult<ResultadoBaja>.Invalid(
                $"La factura se emitió el {fechaEmision:dd/MM/yyyy}: pasaron más de {DiasPlazoBaja} días. Anúlala con una nota de crédito.");
        }

        var emisor = await context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo, ct);
        if (emisor is null)
        {
            return ServiceResult<ResultadoBaja>.Invalid("Falta configurar el emisor electrónico para dar de baja.");
        }

        var motivoLimpio = motivo.Trim();
        if (motivoLimpio.Length > 500)
        {
            motivoLimpio = motivoLimpio[..500];
        }

        await using var transaccion = await context.Database.BeginTransactionAsync(ct);
        try
        {
            var correlativo = await ReservarCorrelativoAsync(TipoLoteResumen.ComunicacionBaja, hoy, ct);
            var identificador = $"{TipoLoteResumen.ComunicacionBaja}-{hoy:yyyyMMdd}-{correlativo}";

            var emisorDocumento = new EmisorDocumento(emisor.Ruc, emisor.RazonSocial, emisor.NombreComercial,
                emisor.DireccionFiscal, emisor.Ubigeo, emisor.CodigoEstablecimiento);
            var lineaBaja = new LineaBaja(CatalogosSunat.TipoFactura, factura.Serie!.Trim().ToUpperInvariant(), numeroFactura, motivoLimpio);

            XmlFirmado firmado;
            try
            {
                using var certificado = certificados.Obtener(emisor);
                firmado = FirmadorXml.Firmar(
                    GeneradorComunicacionBaja.Generar(emisorDocumento, identificador, fechaEmision, hoy, [lineaBaja]),
                    certificado, _settings.AlgoritmoFirma);
            }
            catch (InvalidOperationException ex)
            {
                await transaccion.RollbackAsync(ct);
                return ServiceResult<ResultadoBaja>.Invalid(ex.Message);
            }

            var nombre = $"{emisor.Ruc}-{identificador}";
            var archivo = await almacenamiento.GuardarAsync($"{emisor.Ruc}/{hoy:yyyy}/{hoy:MM}/{nombre}.xml", firmado.Contenido, ct);

            var resumen = new ResumenDiario
            {
                Tipo = TipoLoteResumen.ComunicacionBaja,
                Identificador = identificador,
                FechaGeneracion = hoy,
                Correlativo = correlativo,
                FechaReferencia = fechaEmision,
                Estado = EstadoSunat.EnColaEnvio,
                CantidadLineas = 1,
                XmlRutaRelativa = archivo.RutaRelativa,
                XmlHashSha256 = archivo.HashSha256,
                Activo = true,
                FechaCreacion = DateTime.UtcNow
            };
            resumen.Detalles.Add(new ResumenDiarioDetalle
            {
                ComprobanteId = factura.Id,
                Linea = 1,
                Condicion = CondicionResumen.Anular,
                MotivoBaja = motivoLimpio,
                Activo = true,
                FechaCreacion = DateTime.UtcNow
            });
            context.ResumenesDiarios.Add(resumen);

            context.OutboxComprobantes.Add(new OutboxComprobante
            {
                Operacion = OperacionSunat.ComunicacionBaja,
                ResumenDiario = resumen,
                ReferenciaLote = identificador,
                IdempotencyKey = $"ra:{identificador}",
                Estado = EstadoOutboxComprobante.Pendiente,
                MaxIntentos = Math.Max(1, _settings.MaxIntentosEnvio),
                Activo = true,
                FechaCreacion = DateTime.UtcNow
            });

            factura.EstadoSunat = EstadoSunat.BajaSolicitada;
            factura.FechaModificacion = DateTime.UtcNow;
            if (usuarioId.HasValue) factura.ModificadoPorId = usuarioId;

            await context.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);

            await auditoria.RegistrarEventoAsync(usuarioId, "Anular", "Comprobante", factura.Id.ToString(), new
            {
                Accion = "ComunicacionBaja",
                Identificador = identificador,
                Factura = $"{factura.Serie}-{factura.Numero}",
                Motivo = motivoLimpio
            }, ct);

            return ServiceResult<ResultadoBaja>.Success(new ResultadoBaja(
                resumen.Id, identificador, factura.Id, factura.EstadoSunat));
        }
        catch
        {
            await transaccion.RollbackAsync(ct);
            throw;
        }
    }

    /// <summary>La n del día para RA-AAAAMMDD-n, con bloqueo de fila sobre <see cref="CorrelativoDiario"/>.</summary>
    private async Task<int> ReservarCorrelativoAsync(string tipo, DateOnly fecha, CancellationToken ct)
    {
        if (context.Database.IsNpgsql())
        {
            var clave = $"correlativo_diario_{tipo}_{fecha:yyyyMMdd}";
            await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({clave}))", ct);
        }

        var contador = await context.CorrelativosDiarios.FirstOrDefaultAsync(c => c.Activo && c.Tipo == tipo && c.Fecha == fecha, ct);
        if (contador is null)
        {
            contador = new CorrelativoDiario { Tipo = tipo, Fecha = fecha, Ultimo = 0, Activo = true, FechaCreacion = DateTime.UtcNow };
            context.CorrelativosDiarios.Add(contador);
            await context.SaveChangesAsync(ct);
        }

        if (context.Database.IsNpgsql())
        {
            var filas = await context.CorrelativosDiarios
                .FromSqlInterpolated($"""SELECT * FROM "CorrelativosDiarios" WHERE "Id" = {contador.Id} FOR UPDATE""")
                .ToListAsync(ct);
            await context.Entry(filas[0]).ReloadAsync(ct);
        }

        contador.Ultimo++;
        contador.FechaModificacion = DateTime.UtcNow;
        await context.SaveChangesAsync(ct);
        return contador.Ultimo;
    }
}

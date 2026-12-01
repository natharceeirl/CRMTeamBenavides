using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Arma los Resúmenes Diarios de boletas: toma las boletas firmadas que todavía no están en
/// un resumen, las agrupa por fecha de emisión en lotes de hasta
/// <see cref="FacturacionSettings.LineasMaximasResumen"/>, firma cada RC-AAAAMMDD-n y lo deja en
/// la cola de envío. También avisa a Gerencia de las boletas que llevan días sin aceptarse.
/// </summary>
public interface IResumenDiarioService
{
    /// <summary>Arma y encola los resúmenes pendientes. Devuelve los creados.</summary>
    Task<IReadOnlyList<ResumenDiario>> ArmarPendientesAsync(CancellationToken ct = default);

    /// <summary>Un aviso por día a Gerencia si hay boletas con 2 días o más sin aceptarse (el plazo de SUNAT es de 7).</summary>
    Task<int> AvisarBoletasAtrasadasAsync(CancellationToken ct = default);
}

public sealed class ResumenDiarioService(
    ApplicationDbContext context,
    IAlmacenamientoComprobantes almacenamiento,
    ICertificadoDigitalProvider certificados,
    IAvisosFacturacion avisos,
    IOptions<FacturacionSettings> opciones,
    ILogger<ResumenDiarioService> logger) : IResumenDiarioService
{
    private const string TipoBoleta = nameof(TipoComprobante.Boleta);
    private const int DiasParaAviso = 2;

    private readonly FacturacionSettings _settings = opciones.Value;

    public async Task<IReadOnlyList<ResumenDiario>> ArmarPendientesAsync(CancellationToken ct = default)
    {
        var creados = new List<ResumenDiario>();
        var emisor = await context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo, ct);
        if (emisor is null)
        {
            if (await HayBoletasPendientesAsync(ct))
            {
                logger.LogWarning("Resumen Diario: hay boletas firmadas pero falta configurar el emisor electrónico.");
            }
            return creados;
        }

        if (!await HayBoletasPendientesAsync(ct))
        {
            return creados;
        }

        try
        {
            using var prueba = certificados.Obtener(emisor);
        }
        catch (InvalidOperationException ex)
        {
            await avisos.AvisarGerenciaAsync("Resumen Diario detenido", $"No se pudo firmar: {ex.Message}",
                null, null, $"sunat:certificado:{HoraPeru.Hoy():yyyyMMdd}", ct);
            await context.SaveChangesAsync(ct);
            logger.LogWarning("Resumen Diario: {Error}", ex.Message);
            return creados;
        }

        // Cada vuelta toma al menos una boleta (al resumen o fuera por XML faltante); si no
        // puede tomar ninguna (bloqueadas por otra transacción), se detiene hasta la próxima.
        while (!ct.IsCancellationRequested)
        {
            var masAntigua = await PendientesQuery()
                .OrderBy(c => c.FechaCreacion)
                .Select(c => (DateTime?)c.FechaCreacion)
                .FirstOrDefaultAsync(ct);
            if (masAntigua is null)
            {
                break;
            }

            var fechaEmision = DateOnly.FromDateTime(HoraPeru.DesdeUtc(masAntigua.Value));
            var (resumen, tomadas) = await ArmarUnoAsync(emisor, fechaEmision, ct);
            if (resumen is not null)
            {
                creados.Add(resumen);
            }
            if (tomadas == 0)
            {
                break;
            }
        }

        return creados;
    }

    private async Task<(ResumenDiario? Resumen, int Tomadas)> ArmarUnoAsync(EmisorElectronico emisor, DateOnly fechaEmision, CancellationToken ct)
    {
        var desde = HoraPeru.InicioDelDiaUtc(fechaEmision.ToDateTime(TimeOnly.MinValue));
        var hasta = desde.AddDays(1);
        var maximo = Math.Clamp(_settings.LineasMaximasResumen, 1, 500);

        await using var transaccion = await context.Database.BeginTransactionAsync(ct);
        var boletas = await BloquearBoletasAsync(desde, hasta, maximo, ct);

        var lineas = new List<(Comprobante Boleta, LineaResumen Linea)>();
        foreach (var boleta in boletas)
        {
            var xml = await almacenamiento.LeerAsync(boleta.XmlRutaRelativa!, ct);
            if (xml is null || !string.Equals(AlmacenamientoComprobantesLocal.Sha256(xml), boleta.XmlHashSha256, StringComparison.OrdinalIgnoreCase))
            {
                // Sin su XML firmado no se puede informar: vuelve a «sin enviar» para reemitirla.
                boleta.EstadoSunat = EstadoSunat.NoEnviado;
                boleta.SunatDescripcionRespuesta = "No se encontró su XML firmado o cambió: vuelve a emitirla.";
                boleta.FechaModificacion = DateTime.UtcNow;
                await avisos.AvisarGerenciaAsync($"Boleta {boleta.Serie}-{boleta.Numero} sin XML",
                    "No entró al Resumen Diario porque su XML firmado no está o cambió. Vuelve a emitirla.",
                    nameof(Comprobante), boleta.Id, $"sunat:sin-xml:{boleta.Id}", ct);
                continue;
            }

            lineas.Add((boleta, LectorInvoice.LineaResumen(xml, CondicionResumen.Adicionar)));
        }

        if (lineas.Count == 0)
        {
            await context.SaveChangesAsync(ct);
            await transaccion.CommitAsync(ct);
            return (null, boletas.Count);
        }

        var hoy = HoraPeru.Hoy();
        var correlativo = await ReservarCorrelativoAsync("RC", hoy, ct);
        var identificador = $"RC-{hoy:yyyyMMdd}-{correlativo}";
        var emisorDocumento = new EmisorDocumento(emisor.Ruc, emisor.RazonSocial, emisor.NombreComercial,
            emisor.DireccionFiscal, emisor.Ubigeo, emisor.CodigoEstablecimiento);

        XmlFirmado firmado;
        using (var certificado = certificados.Obtener(emisor))
        {
            firmado = FirmadorXml.Firmar(
                GeneradorResumenDiario.Generar(emisorDocumento, identificador, fechaEmision, hoy, lineas.Select(l => l.Linea).ToList()),
                certificado, _settings.AlgoritmoFirma);
        }

        var nombre = $"{emisor.Ruc}-{identificador}";
        var archivo = await almacenamiento.GuardarAsync($"{emisor.Ruc}/{hoy:yyyy}/{hoy:MM}/{nombre}.xml", firmado.Contenido, ct);

        var resumen = new ResumenDiario
        {
            Identificador = identificador,
            FechaGeneracion = hoy,
            Correlativo = correlativo,
            FechaReferencia = fechaEmision,
            Estado = EstadoSunat.EnColaEnvio,
            CantidadLineas = lineas.Count,
            XmlRutaRelativa = archivo.RutaRelativa,
            XmlHashSha256 = archivo.HashSha256,
            Activo = true,
            FechaCreacion = DateTime.UtcNow
        };
        for (var i = 0; i < lineas.Count; i++)
        {
            resumen.Detalles.Add(new ResumenDiarioDetalle
            {
                ComprobanteId = lineas[i].Boleta.Id,
                Linea = i + 1,
                Condicion = CondicionResumen.Adicionar,
                Activo = true,
                FechaCreacion = DateTime.UtcNow
            });
            lineas[i].Boleta.EstadoSunat = EstadoSunat.EnColaEnvio;
            lineas[i].Boleta.FechaModificacion = DateTime.UtcNow;
        }
        context.ResumenesDiarios.Add(resumen);

        context.OutboxComprobantes.Add(new OutboxComprobante
        {
            Operacion = OperacionSunat.EnviarResumenBoletas,
            ResumenDiario = resumen,
            ReferenciaLote = identificador,
            IdempotencyKey = $"rc:{identificador}",
            Estado = EstadoOutboxComprobante.Pendiente,
            MaxIntentos = Math.Max(1, _settings.MaxIntentosEnvio),
            Activo = true,
            FechaCreacion = DateTime.UtcNow
        });

        await context.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);
        logger.LogInformation("Resumen Diario {Identificador} armado con {Lineas} boletas del {Fecha}", identificador, lineas.Count, fechaEmision);
        return (resumen, boletas.Count);
    }

    public async Task<int> AvisarBoletasAtrasadasAsync(CancellationToken ct = default)
    {
        var limite = DateTime.UtcNow.AddDays(-DiasParaAviso);
        var atrasadas = await context.Comprobantes.AsNoTracking()
            .Where(c => c.Activo && c.Tipo == TipoBoleta && c.Estado != "Anulado"
                && (c.EstadoSunat == EstadoSunat.Firmado || c.EstadoSunat == EstadoSunat.EnColaEnvio
                    || c.EstadoSunat == EstadoSunat.TicketPendiente || c.EstadoSunat == EstadoSunat.Rechazado)
                && c.FechaCreacion <= limite)
            .OrderBy(c => c.FechaCreacion)
            .Select(c => new { c.Serie, c.Numero, c.FechaCreacion })
            .ToListAsync(ct);

        if (atrasadas.Count == 0)
        {
            return 0;
        }

        var primera = atrasadas[0];
        await avisos.AvisarGerenciaAsync(
            $"{atrasadas.Count} boleta(s) sin aceptar por SUNAT",
            $"La más antigua es {primera.Serie}-{primera.Numero}, del {HoraPeru.Texto(primera.FechaCreacion)}. SUNAT da 7 días para informarlas.",
            null, null, $"sunat:plazo:{HoraPeru.Hoy():yyyyMMdd}", ct);
        await context.SaveChangesAsync(ct);
        return atrasadas.Count;
    }

    private IQueryable<Comprobante> PendientesQuery() =>
        context.Comprobantes.Where(c => c.Activo && c.Tipo == TipoBoleta && c.EstadoSunat == EstadoSunat.Firmado
            && c.Estado != "Anulado" && c.XmlRutaRelativa != null);

    private Task<bool> HayBoletasPendientesAsync(CancellationToken ct) => PendientesQuery().AnyAsync(ct);

    private async Task<List<Comprobante>> BloquearBoletasAsync(DateTime desde, DateTime hasta, int maximo, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql())
        {
            return await PendientesQuery()
                .Where(c => c.FechaCreacion >= desde && c.FechaCreacion < hasta)
                .OrderBy(c => c.FechaCreacion).ThenBy(c => c.Id)
                .Take(maximo)
                .ToListAsync(ct);
        }

        var firmado = nameof(EstadoSunat.Firmado);
        var boletas = await context.Comprobantes
            .FromSqlInterpolated($"""
                SELECT * FROM "Comprobantes"
                WHERE "Activo" = true AND "Tipo" = {TipoBoleta} AND "EstadoSunat" = {firmado}
                  AND "Estado" <> 'Anulado' AND "XmlRutaRelativa" IS NOT NULL
                  AND "FechaCreacion" >= {desde} AND "FechaCreacion" < {hasta}
                ORDER BY "FechaCreacion", "Id"
                LIMIT {maximo}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        foreach (var boleta in boletas)
        {
            await context.Entry(boleta).ReloadAsync(ct);
        }
        return boletas;
    }

    /// <summary>La n del día para RC-AAAAMMDD-n, con bloqueo de fila sobre <see cref="CorrelativoDiario"/>.</summary>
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

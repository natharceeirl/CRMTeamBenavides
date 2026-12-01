using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Cuándo toca armar el Resumen Diario: una vez por hora y otra a las 23:30 (hora de Perú),
/// el cierre del día. Al arrancar la API toca de inmediato, para recoger lo pendiente.
/// </summary>
public static class ProgramadorResumen
{
    /// <summary>La franja de la hora: «2026113014» o «2026113023b» desde las 23:30.</summary>
    public static string Franja(DateTime horaPeru) =>
        horaPeru.ToString("yyyyMMddHH") + (horaPeru is { Hour: 23, Minute: >= 30 } ? "b" : string.Empty);

    public static bool Toca(string? ultimaFranja, DateTime horaPeru) => ultimaFranja != Franja(horaPeru);
}

/// <summary>
/// Proceso de fondo del facturador, sin Hangfire: cada <see cref="FacturacionSettings.IntervaloColaSegundos"/>
/// procesa la cola de envío y, con la emisión automática encendida, arma el Resumen Diario
/// según <see cref="ProgramadorResumen"/>. Una sola instancia de la API, pero la cola se
/// reserva con SKIP LOCKED igual.
/// </summary>
public sealed class ColaComprobantesBackgroundService(
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<FacturacionSettings> settings,
    ILogger<ColaComprobantesBackgroundService> logger) : BackgroundService
{
    private string? _ultimaFranja;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var actual = settings.CurrentValue;
            try
            {
                using var scope = scopeFactory.CreateScope();

                var ahoraPeru = HoraPeru.DesdeUtc(DateTime.UtcNow);
                if (actual.EmisionAutomatica && ProgramadorResumen.Toca(_ultimaFranja, ahoraPeru))
                {
                    var resumenes = scope.ServiceProvider.GetRequiredService<IResumenDiarioService>();
                    await resumenes.ArmarPendientesAsync(stoppingToken);
                    await resumenes.AvisarBoletasAtrasadasAsync(stoppingToken);
                    _ultimaFranja = ProgramadorResumen.Franja(ahoraPeru);
                }

                // La cola se procesa siempre: lo encolado antes de apagar la emisión no queda colgado.
                var cola = scope.ServiceProvider.GetRequiredService<IColaComprobantesService>();
                while (!stoppingToken.IsCancellationRequested && await cola.ProcesarLoteAsync(stoppingToken) > 0)
                {
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Facturación: falló una vuelta de la cola; se reintenta en la siguiente.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(actual.IntervaloColaSegundos, 2, 300)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}

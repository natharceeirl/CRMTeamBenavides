using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public static class FacturacionServiceCollectionExtensions
{
    /// <summary>
    /// Registra el facturador. El proveedor de envío sale de <c>Facturacion:Modo</c>: Mock (por
    /// defecto, no sale a la red), Beta o Produccion (cliente SOAP de SUNAT). Un modo
    /// desconocido falla al resolver el servicio, no al arrancar la API.
    /// </summary>
    public static IServiceCollection AddFacturacionElectronica(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<FacturacionSettings>()
            .Bind(configuration.GetSection(FacturacionSettings.SectionName));

        services.AddSingleton<SunatProviderMock>();
        services.AddScoped<ICredencialesSunat, CredencialesSunatEmisor>();
        services.AddHttpClient<SunatProviderSoap>((sp, cliente) =>
        {
            var settings = sp.GetRequiredService<IOptions<FacturacionSettings>>().Value;
            cliente.Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSegundos, 10, 300));
        });

        services.AddScoped<ISunatProvider>(sp =>
        {
            var modo = sp.GetRequiredService<IOptions<FacturacionSettings>>().Value.Modo;
            if (string.Equals(modo, FacturacionSettings.ModoMock, StringComparison.OrdinalIgnoreCase))
            {
                return sp.GetRequiredService<SunatProviderMock>();
            }

            if (string.Equals(modo, FacturacionSettings.ModoBeta, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(modo, FacturacionSettings.ModoProduccion, StringComparison.OrdinalIgnoreCase))
            {
                return sp.GetRequiredService<SunatProviderSoap>();
            }

            throw new ConfiguracionFacturacionException(
                $"Facturacion:Modo={modo} no es válido: usa Mock, Beta o Produccion.");
        });

        services.AddSingleton<IAlmacenamientoComprobantes, AlmacenamientoComprobantesLocal>();
        services.AddScoped<ArchivosDistribucionComprobante>();
        services.AddSingleton<ITransporteSmtp, TransporteSmtpMailKit>();
        services.AddScoped<IEnviadorCorreoComprobante>(sp => new EnviadorCorreoComprobante(
            configuration, sp.GetRequiredService<ITransporteSmtp>(),
            sp.GetRequiredService<ILogger<EnviadorCorreoComprobante>>()));
        services.AddSingleton<ICertificadoDigitalProvider, CertificadoDigitalArchivo>();
        services.AddScoped<IEmisionElectronicaService, EmisionElectronicaService>();
        services.AddScoped<ConfiguracionEmisorService>();

        // Paso 4: emisión automática, Resumen Diario y cola de envío.
        services.AddScoped<IAvisosFacturacion, AvisosFacturacion>();
        services.AddScoped<IColaComprobantesService, ColaComprobantesService>();
        services.AddScoped<IResumenDiarioService, ResumenDiarioService>();
        services.AddScoped<IRegistroComprobanteElectronico, RegistroComprobanteElectronico>();

        // Paso 5: notas de crédito/débito y comunicación de baja.
        services.AddScoped<INotaElectronicaService, NotaElectronicaService>();
        services.AddScoped<IComunicacionBajaService, ComunicacionBajaService>();
        services.AddHostedService<ColaComprobantesBackgroundService>();
        return services;
    }
}

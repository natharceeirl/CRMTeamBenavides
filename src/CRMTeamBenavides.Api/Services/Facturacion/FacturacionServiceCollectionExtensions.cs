using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public static class FacturacionServiceCollectionExtensions
{
    /// <summary>
    /// Registra el facturador. El proveedor de envío sale de <c>Facturacion:Modo</c> (Mock por
    /// defecto); el envío real (Beta / Produccion) llega en el Paso 3 y hasta entonces pedirlo
    /// falla al resolver el servicio, no al arrancar la API.
    /// </summary>
    public static IServiceCollection AddFacturacionElectronica(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<FacturacionSettings>()
            .Bind(configuration.GetSection(FacturacionSettings.SectionName));

        services.AddSingleton<SunatProviderMock>();
        services.AddScoped<ISunatProvider>(sp =>
        {
            var modo = sp.GetRequiredService<IOptions<FacturacionSettings>>().Value.Modo;
            return string.Equals(modo, FacturacionSettings.ModoMock, StringComparison.OrdinalIgnoreCase)
                ? sp.GetRequiredService<SunatProviderMock>()
                : throw new InvalidOperationException(
                    $"Facturacion:Modo={modo} todavía no tiene proveedor: el envío real a SUNAT llega en el Paso 3. Usa Mock.");
        });

        services.AddSingleton<IAlmacenamientoComprobantes, AlmacenamientoComprobantesLocal>();
        services.AddSingleton<ICertificadoDigitalProvider, CertificadoDigitalArchivo>();
        services.AddScoped<IEmisionElectronicaService, EmisionElectronicaService>();
        return services;
    }
}

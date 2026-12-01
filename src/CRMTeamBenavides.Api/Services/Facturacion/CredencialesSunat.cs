using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>Falta o choca la configuración del facturador: no es un problema de conexión con SUNAT.</summary>
public sealed class ConfiguracionFacturacionException(string mensaje) : InvalidOperationException(mensaje);

/// <summary>Usuario y clave del WS-Security UsernameToken.</summary>
public sealed record CredencialesSunat(string Usuario, string Clave);

public interface ICredencialesSunat
{
    /// <summary>
    /// Credenciales para el modo configurado. Lanza <see cref="ConfiguracionFacturacionException"/>
    /// si falta el emisor, la clave o si el ambiente del emisor no coincide con el modo.
    /// </summary>
    Task<CredencialesSunat> ObtenerAsync(CancellationToken ct = default);
}

/// <summary>
/// En Beta: RUC + MODDATOS y clave MODDATOS, como indica SUNAT. En producción: RUC + usuario
/// SOL del emisor y la clave de <c>Facturacion:ClaveSol</c>. El ambiente del emisor tiene que
/// coincidir con el modo, para que nada firmado como prueba salga a producción ni al revés.
/// </summary>
public sealed class CredencialesSunatEmisor(ApplicationDbContext context, IOptions<FacturacionSettings> opciones) : ICredencialesSunat
{
    public async Task<CredencialesSunat> ObtenerAsync(CancellationToken ct = default)
    {
        var settings = opciones.Value;
        var emisor = await context.EmisoresElectronicos.AsNoTracking().FirstOrDefaultAsync(e => e.Activo, ct)
            ?? throw new ConfiguracionFacturacionException("Falta configurar el emisor electrónico.");

        var ruc = emisor.Ruc.Trim();

        if (string.Equals(settings.Modo, FacturacionSettings.ModoBeta, StringComparison.OrdinalIgnoreCase))
        {
            ExigirAmbiente(emisor, AmbienteSunat.Beta, settings.Modo);
            return new CredencialesSunat(ruc + FacturacionSettings.CredencialBeta, FacturacionSettings.CredencialBeta);
        }

        if (string.Equals(settings.Modo, FacturacionSettings.ModoProduccion, StringComparison.OrdinalIgnoreCase))
        {
            ExigirAmbiente(emisor, AmbienteSunat.Produccion, settings.Modo);

            if (string.IsNullOrWhiteSpace(emisor.UsuarioSolPrincipal))
            {
                throw new ConfiguracionFacturacionException("Falta el usuario SOL del emisor para enviar a producción.");
            }
            if (string.IsNullOrWhiteSpace(settings.ClaveSol))
            {
                throw new ConfiguracionFacturacionException("Falta la clave SOL (Facturacion__ClaveSol) para enviar a producción.");
            }

            return new CredencialesSunat(ruc + emisor.UsuarioSolPrincipal.Trim(), settings.ClaveSol);
        }

        throw new ConfiguracionFacturacionException($"Facturacion:Modo={settings.Modo} no envía a SUNAT.");
    }

    private static void ExigirAmbiente(EmisorElectronico emisor, AmbienteSunat esperado, string modo)
    {
        if (emisor.Ambiente != esperado)
        {
            throw new ConfiguracionFacturacionException(
                $"El emisor está configurado para {emisor.Ambiente} y Facturacion:Modo es {modo}: no se envía para no mezclar ambientes.");
        }
    }
}

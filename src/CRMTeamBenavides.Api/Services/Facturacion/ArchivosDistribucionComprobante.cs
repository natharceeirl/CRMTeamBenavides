using CRMTeamBenavides.Domain.Entities;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public sealed record ArchivoDistribucionComprobante(string Nombre, string TipoContenido, byte[] Contenido);

internal sealed class ArchivosDistribucionComprobante(IAlmacenamientoComprobantes almacenamiento)
{
    // Los CDR individuales llevan el mismo identificador que su XML firmado. Los de RC
    // identifican el lote, aunque varias boletas guarden la misma ruta en Comprobantes.
    internal static bool TieneCdrIndividual(Comprobante comprobante)
    {
        if (string.IsNullOrWhiteSpace(comprobante.XmlRutaRelativa) || string.IsNullOrWhiteSpace(comprobante.CdrRutaRelativa))
        {
            return false;
        }

        var nombreXml = Nombre(comprobante.XmlRutaRelativa);
        return string.Equals(Nombre(comprobante.CdrRutaRelativa),
            $"R-{Path.GetFileNameWithoutExtension(nombreXml)}.zip", StringComparison.OrdinalIgnoreCase)
            && !nombreXml.Contains("-RC-", StringComparison.OrdinalIgnoreCase)
            && !nombreXml.Contains("-RA-", StringComparison.OrdinalIgnoreCase);
    }

    internal Task<ArchivoDistribucionComprobante?> LeerXmlAsync(Comprobante comprobante, CancellationToken ct) =>
        LeerAsync(comprobante.XmlRutaRelativa, comprobante.XmlHashSha256, "application/xml", ct);

    internal Task<ArchivoDistribucionComprobante?> LeerCdrAsync(
        Comprobante comprobante, CancellationToken ct, bool accesoAdministrativo = false) =>
        accesoAdministrativo || TieneCdrIndividual(comprobante)
            ? LeerAsync(comprobante.CdrRutaRelativa, comprobante.CdrHashSha256, "application/zip", ct)
            : Task.FromResult<ArchivoDistribucionComprobante?>(null);

    private async Task<ArchivoDistribucionComprobante?> LeerAsync(
        string? ruta, string? hash, string tipoContenido, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ruta))
        {
            return null;
        }

        var bytes = await almacenamiento.LeerAsync(ruta, ct);
        return bytes is null || (!string.IsNullOrEmpty(hash)
            && !string.Equals(AlmacenamientoComprobantesLocal.Sha256(bytes), hash, StringComparison.OrdinalIgnoreCase))
            ? null
            : new ArchivoDistribucionComprobante(Nombre(ruta), tipoContenido, bytes);
    }

    private static string Nombre(string ruta) => Path.GetFileName(ruta.Replace('\\', '/'));
}

using System.IO.Compression;
using System.Xml.Linq;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Nombres de archivo y ZIP que pide SUNAT: <c>{RUC}-{tipo}-{serie}-{correlativo}.zip</c> con
/// un único <c>.xml</c> del mismo nombre. El CDR vuelve como <c>R-{nombre}.zip</c>.
/// </summary>
public static class PaqueteSunat
{
    /// <summary>Tope al descomprimir lo que devuelve SUNAT, contra un ZIP malformado.</summary>
    private const long TamanioMaximoEntradaBytes = 10 * 1024 * 1024;

    public static string NombreArchivo(string ruc, string codigoTipoDocumento, string serie, int correlativo) =>
        $"{ruc}-{codigoTipoDocumento}-{serie}-{correlativo}";

    public static string NombreArchivo(DocumentoElectronico doc) =>
        NombreArchivo(doc.Emisor.Ruc, doc.CodigoTipoDocumento, doc.Serie, doc.Correlativo);

    /// <summary>Comprime el XML como <c>{nombre}.xml</c>.</summary>
    public static byte[] Comprimir(string nombreSinExtension, byte[] xml)
    {
        using var memoria = new MemoryStream();
        using (var zip = new ZipArchive(memoria, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entrada = zip.CreateEntry($"{nombreSinExtension}.xml", CompressionLevel.Optimal);
            using var destino = entrada.Open();
            destino.Write(xml);
        }

        return memoria.ToArray();
    }

    /// <summary>Primer <c>.xml</c> del ZIP con su nombre, o null si no hay o el ZIP no se puede leer.</summary>
    public static (string Nombre, byte[] Contenido)? ExtraerXml(byte[] zip)
    {
        try
        {
            using var memoria = new MemoryStream(zip, writable: false);
            using var archivo = new ZipArchive(memoria, ZipArchiveMode.Read);
            var entrada = archivo.Entries.FirstOrDefault(e =>
                e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
            if (entrada is null || entrada.Length > TamanioMaximoEntradaBytes)
            {
                return null;
            }

            using var origen = entrada.Open();
            using var destino = new MemoryStream();
            origen.CopyTo(destino);
            return (entrada.FullName, destino.ToArray());
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}

/// <summary>Lo que dice un CDR (ApplicationResponse) de SUNAT.</summary>
public sealed record CdrSunat(
    string Codigo,
    string Descripcion,
    IReadOnlyList<string> Observaciones,
    string? ReferenciaDocumento);

public static class LectorCdr
{
    private static readonly XNamespace Cac = GeneradorUbl.Cac;
    private static readonly XNamespace Cbc = GeneradorUbl.Cbc;

    /// <summary>Lee el CDR comprimido. Null si no trae un ApplicationResponse legible.</summary>
    public static CdrSunat? Leer(byte[] cdrZip)
    {
        var xml = PaqueteSunat.ExtraerXml(cdrZip);
        return xml is null ? null : LeerXml(xml.Value.Contenido);
    }

    public static CdrSunat? LeerXml(byte[] xml)
    {
        XDocument documento;
        try
        {
            using var memoria = new MemoryStream(xml, writable: false);
            using var lector = System.Xml.XmlReader.Create(memoria, new System.Xml.XmlReaderSettings
            {
                DtdProcessing = System.Xml.DtdProcessing.Prohibit,
                XmlResolver = null
            });
            documento = XDocument.Load(lector);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        var respuesta = documento.Descendants(Cac + "DocumentResponse").FirstOrDefault();
        var codigo = respuesta?.Element(Cac + "Response")?.Element(Cbc + "ResponseCode")?.Value.Trim();
        if (string.IsNullOrEmpty(codigo))
        {
            return null;
        }

        var descripcion = respuesta!.Element(Cac + "Response")?.Element(Cbc + "Description")?.Value.Trim() ?? string.Empty;
        var referencia = respuesta.Element(Cac + "DocumentReference")?.Element(Cbc + "ID")?.Value.Trim();

        // Las observaciones (códigos 4000+) llegan como cbc:Note en la raíz: «4252 - texto».
        var observaciones = documento.Root!
            .Elements(Cbc + "Note")
            .Select(n => n.Value.Trim())
            .Where(n => n.Length > 0)
            .ToList();

        return new CdrSunat(codigo, descripcion, observaciones, referencia);
    }
}

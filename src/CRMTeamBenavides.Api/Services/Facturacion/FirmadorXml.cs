using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>XML firmado listo para guardar y su DigestValue (el «valor resumen» del QR).</summary>
public sealed record XmlFirmado(byte[] Contenido, string DigestValue);

/// <summary>
/// Firma XML-DSig enveloped con el certificado del emisor (.pfx), dentro de
/// <c>ext:UBLExtensions/ext:UBLExtension/ext:ExtensionContent</c>, como pide SUNAT.
/// </summary>
public static class FirmadorXml
{
    public static XmlFirmado Firmar(XmlDocument documento, X509Certificate2 certificado, string algoritmo = FacturacionSettings.FirmaSha256)
    {
        var clave = certificado.GetRSAPrivateKey()
            ?? throw new InvalidOperationException("El certificado digital no tiene una clave privada RSA.");

        var contenedor = documento.GetElementsByTagName("ExtensionContent", GeneradorUbl.Ext.NamespaceName)
            .OfType<XmlElement>()
            .FirstOrDefault()
            ?? throw new InvalidOperationException("El XML no tiene ext:ExtensionContent para la firma.");

        if (contenedor.HasChildNodes)
        {
            throw new InvalidOperationException("El XML ya está firmado.");
        }

        var sha1 = string.Equals(algoritmo, FacturacionSettings.FirmaSha1, StringComparison.OrdinalIgnoreCase);

        var firma = new SignedXml(documento) { SigningKey = clave };
        firma.Signature.Id = GeneradorUbl.IdFirma;
        firma.SignedInfo!.CanonicalizationMethod = SignedXml.XmlDsigC14NTransformUrl;
        firma.SignedInfo.SignatureMethod = sha1 ? SignedXml.XmlDsigRSASHA1Url : SignedXml.XmlDsigRSASHA256Url;

        var referencia = new Reference(string.Empty)
        {
            DigestMethod = sha1 ? SignedXml.XmlDsigSHA1Url : SignedXml.XmlDsigSHA256Url
        };
        referencia.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        firma.AddReference(referencia);

        var datosCertificado = new KeyInfoX509Data(certificado);
        datosCertificado.AddSubjectName(certificado.Subject);
        var infoClave = new KeyInfo();
        infoClave.AddClause(datosCertificado);
        firma.KeyInfo = infoClave;

        firma.ComputeSignature();
        contenedor.AppendChild(documento.ImportNode(firma.GetXml(), deep: true));

        return new XmlFirmado(Serializar(documento), Convert.ToBase64String(referencia.DigestValue!));
    }

    /// <summary>
    /// Comprueba la firma con el certificado que trae el propio XML. No valida la cadena de
    /// confianza: eso lo hace SUNAT con el certificado registrado en SOL.
    /// </summary>
    public static bool VerificarFirma(byte[] xml)
    {
        XmlDocument documento;
        try
        {
            documento = XmlSeguro.Cargar(xml);
        }
        catch (XmlException)
        {
            return false;
        }

        var nodos = documento.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl);
        if (nodos.Count != 1 || nodos[0] is not XmlElement elementoFirma)
        {
            return false;
        }

        var firma = new SignedXml(documento);
        try
        {
            firma.LoadXml(elementoFirma);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return false;
        }

        var certificado = firma.KeyInfo
            .OfType<KeyInfoX509Data>()
            .SelectMany(d => d.Certificates?.OfType<X509Certificate2>() ?? [])
            .FirstOrDefault();

        return certificado is not null && firma.CheckSignature(certificado, verifySignatureOnly: true);
    }

    /// <summary>DigestValue de un XML ya firmado, o null si no tiene firma.</summary>
    public static string? LeerDigestValue(byte[] xml)
    {
        var documento = XmlSeguro.Cargar(xml);
        return documento.GetElementsByTagName("DigestValue", SignedXml.XmlDsigNamespaceUrl)
            .OfType<XmlElement>()
            .FirstOrDefault()?.InnerText;
    }

    private static byte[] Serializar(XmlDocument documento)
    {
        using var memoria = new MemoryStream();
        var ajustes = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            NewLineHandling = NewLineHandling.None
        };
        using (var escritor = XmlWriter.Create(memoria, ajustes))
        {
            documento.Save(escritor);
        }

        return memoria.ToArray();
    }
}

/// <summary>Carga de XML sin DTD ni resolución de entidades externas, conservando espacios.</summary>
public static class XmlSeguro
{
    public static XmlDocument Cargar(byte[] contenido)
    {
        using var memoria = new MemoryStream(contenido, writable: false);
        return Cargar(memoria);
    }

    public static XmlDocument Cargar(Stream contenido)
    {
        var ajustes = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null
        };
        var documento = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var lector = XmlReader.Create(contenido, ajustes);
        documento.Load(lector);
        return documento;
    }
}

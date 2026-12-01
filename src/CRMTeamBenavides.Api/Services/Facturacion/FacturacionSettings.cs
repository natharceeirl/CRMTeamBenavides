namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Configuración del facturador electrónico (sección <c>Facturacion</c>). La contraseña del
/// certificado y la clave SOL son secretos: van en <c>dotnet user-secrets</c> o en variables
/// de entorno (<c>Facturacion__CertificadoPassword</c>, <c>Facturacion__ClaveSol</c>), nunca
/// en <c>appsettings.json</c> ni en la base.
/// </summary>
public sealed class FacturacionSettings
{
    public const string SectionName = "Facturacion";

    public const string ModoMock = "Mock";
    public const string ModoBeta = "Beta";
    public const string ModoProduccion = "Produccion";

    public const string FirmaSha256 = "Sha256";
    public const string FirmaSha1 = "Sha1";

    /// <summary>Usuario y clave fijos del ambiente Beta de SUNAT: el usuario es el RUC seguido de esto.</summary>
    public const string CredencialBeta = "MODDATOS";

    /// <summary>
    /// Proveedor de envío: <c>Mock</c> (por defecto, no llama a SUNAT), <c>Beta</c> (pruebas de
    /// SUNAT, sin validez tributaria) o <c>Produccion</c>. Tiene que coincidir con el ambiente
    /// del emisor: si no, no se envía.
    /// </summary>
    public string Modo { get; set; } = ModoMock;

    /// <summary>billService del ambiente Beta (facturas, boletas, notas, resúmenes y bajas).</summary>
    public string UrlBeta { get; set; } = "https://e-beta.sunat.gob.pe/ol-ti-itcpfegem-beta/billService";

    /// <summary>billService de producción.</summary>
    public string UrlProduccion { get; set; } = "https://e-factura.sunat.gob.pe/ol-ti-itcpfegem/billService";

    /// <summary>
    /// Tiempo máximo de espera de una llamada a SUNAT, en segundos. SUNAT a veces tarda unos
    /// 63 s en devolver su propio error (p. ej. «Failed to establish a backside connection»):
    /// con 75 se guarda ese motivo en vez de «sin respuesta».
    /// </summary>
    public int TimeoutSegundos { get; set; } = 75;

    /// <summary>
    /// Emisión automática: al registrar una factura o boleta de serie electrónica se firma y
    /// se encola (factura) o queda para el Resumen Diario (boleta). Apagada hasta el Go Live.
    /// </summary>
    public bool EmisionAutomatica { get; set; }

    /// <summary>Cada cuántos segundos revisa la cola el proceso de fondo.</summary>
    public int IntervaloColaSegundos { get; set; } = 10;

    /// <summary>Intentos de envío antes de marcar un trabajo como fallido.</summary>
    public int MaxIntentosEnvio { get; set; } = 8;

    /// <summary>Consultas de un ticket que sigue «en proceso» antes de darlo por fallido.</summary>
    public int MaxConsultasTicket { get; set; } = 60;

    /// <summary>Líneas por Resumen Diario: con más boletas se arma RC-AAAAMMDD-2, -3…</summary>
    public int LineasMaximasResumen { get; set; } = 500;

    /// <summary>Servicio de consulta de CDR (getStatusCdr). Solo existe en producción.</summary>
    public string UrlConsultaCdr { get; set; } = "https://e-factura.sunat.gob.pe/ol-it-wsconscpegem/billConsultService";

    /// <summary>Carpeta del XML firmado y del CDR. En el servidor: <c>/datos/comprobantes</c>.</summary>
    public string RutaArchivos { get; set; } = "comprobantes-electronicos";

    /// <summary>
    /// Carpeta del certificado digital; <see cref="Domain.Entities.EmisorElectronico.CertificadoRutaRelativa"/>
    /// es relativa a ella. En el servidor: <c>/datos/certificados</c>.
    /// </summary>
    public string RutaCertificados { get; set; } = "certificados";

    /// <summary>Contraseña del .pfx (secreto).</summary>
    public string CertificadoPassword { get; set; } = string.Empty;

    /// <summary>
    /// Clave SOL del usuario de <see cref="Domain.Entities.EmisorElectronico.UsuarioSolPrincipal"/>
    /// (secreto). Solo se usa en producción; en Beta la clave es <see cref="CredencialBeta"/>.
    /// </summary>
    public string ClaveSol { get; set; } = string.Empty;

    /// <summary>
    /// <c>Sha256</c> (por defecto) o <c>Sha1</c>: algoritmo de la firma y del digest. Se
    /// confirma contra SUNAT Beta en el Paso 3.
    /// </summary>
    public string AlgoritmoFirma { get; set; } = FirmaSha256;
}

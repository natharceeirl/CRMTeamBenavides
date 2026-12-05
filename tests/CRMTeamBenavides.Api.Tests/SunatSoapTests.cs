using System.Net;
using System.Text;
using System.Xml.Linq;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Paso 3: cliente SOAP del billService (sin salir a la red), credenciales por ambiente y
/// alta del emisor con su certificado.
/// </summary>
public class SunatSoapTests : IDisposable
{
    private const string Ruc = "20455687765";
    private static readonly XNamespace SoapEnv = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";

    private readonly ApplicationDbContext _context = new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private readonly string _carpeta = FacturacionElectronicaTests.CarpetaTemporal();

    public void Dispose()
    {
        _context.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); }
        catch (IOException) { /* Un archivo tomado por el antivirus: queda en %TEMP%. */ }
    }

    // --- Cliente SOAP ---

    private sealed class ManejadorFalso(Func<string, (HttpStatusCode Estado, string Cuerpo)> responder) : HttpMessageHandler
    {
        public List<(Uri Url, string SoapAction, string Cuerpo)> Recibidas { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var cuerpo = await request.Content!.ReadAsStringAsync(ct);
            Recibidas.Add((request.RequestUri!, string.Join(",", request.Headers.GetValues("SOAPAction")), cuerpo));
            var (estado, texto) = responder(cuerpo);
            return new HttpResponseMessage(estado) { Content = new StringContent(texto, Encoding.UTF8, "text/xml") };
        }
    }

    private sealed class CredencialesFijas : ICredencialesSunat
    {
        public Task<CredencialesSunat> ObtenerAsync(CancellationToken ct = default) =>
            Task.FromResult(new CredencialesSunat(Ruc + "MODDATOS", "MODDATOS"));
    }

    private static SunatProviderSoap Proveedor(ManejadorFalso manejador, string modo = FacturacionSettings.ModoBeta) =>
        new(new HttpClient(manejador), new CredencialesFijas(),
            Options.Create(new FacturacionSettings { Modo = modo }), NullLogger<SunatProviderSoap>.Instance);

    private static string Sobre(string contenido) =>
        $"""<soap-env:Envelope xmlns:soap-env="http://schemas.xmlsoap.org/soap/envelope/"><soap-env:Header/><soap-env:Body>{contenido}</soap-env:Body></soap-env:Envelope>""";

    private static string Falta(string codigo, string mensaje) =>
        Sobre($"<soap-env:Fault><faultcode>{codigo}</faultcode><faultstring>{mensaje}</faultstring></soap-env:Fault>");

    internal static byte[] CdrZip(string codigo = "0", string descripcion = "La Factura numero F001-1, ha sido aceptada") =>
        PaqueteSunat.Comprimir($"R-{Ruc}-01-F001-1", Encoding.UTF8.GetBytes($"""
            <ar:ApplicationResponse xmlns:ar="urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2"
                xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cac:DocumentResponse>
                <cac:Response><cbc:ResponseCode>{codigo}</cbc:ResponseCode><cbc:Description>{descripcion}</cbc:Description></cac:Response>
                <cac:DocumentReference><cbc:ID>F001-1</cbc:ID></cac:DocumentReference>
              </cac:DocumentResponse>
            </ar:ApplicationResponse>
            """));

    [Fact]
    public async Task SendBill_ArmaElSobreConWsSecurity_YLeeElCdr()
    {
        var manejador = new ManejadorFalso(_ => (HttpStatusCode.OK, Sobre(
            $"<br:sendBillResponse xmlns:br=\"http://service.sunat.gob.pe\"><applicationResponse>{Convert.ToBase64String(CdrZip())}</applicationResponse></br:sendBillResponse>")));
        var zip = new byte[] { 1, 2, 3, 4 };

        var respuesta = await Proveedor(manejador).EnviarComprobanteAsync($"{Ruc}-01-F001-1.zip", zip);

        Assert.Equal("0", respuesta.Codigo);
        Assert.NotNull(respuesta.CdrZip);
        var (url, accion, cuerpo) = Assert.Single(manejador.Recibidas);
        Assert.Equal(new FacturacionSettings().UrlBeta, url.ToString());
        Assert.Equal("\"urn:sendBill\"", accion);

        var sobre = XDocument.Parse(cuerpo);
        Assert.Equal(Ruc + "MODDATOS", sobre.Descendants(Wsse + "Username").Single().Value);
        Assert.Equal("MODDATOS", sobre.Descendants(Wsse + "Password").Single().Value);
        var envio = sobre.Root!.Element(SoapEnv + "Body")!.Elements().Single();
        Assert.Equal("sendBill", envio.Name.LocalName);
        Assert.Equal($"{Ruc}-01-F001-1.zip", envio.Element("fileName")!.Value);
        Assert.Equal(Convert.ToBase64String(zip), envio.Element("contentFile")!.Value);
    }

    [Fact]
    public async Task Produccion_UsaElEndpointDeProduccion()
    {
        var manejador = new ManejadorFalso(_ => (HttpStatusCode.OK, Sobre(
            $"<br:sendBillResponse xmlns:br=\"http://service.sunat.gob.pe\"><applicationResponse>{Convert.ToBase64String(CdrZip())}</applicationResponse></br:sendBillResponse>")));

        await Proveedor(manejador, FacturacionSettings.ModoProduccion).EnviarComprobanteAsync("x.zip", [1]);

        Assert.Equal(new FacturacionSettings().UrlProduccion, manejador.Recibidas.Single().Url.ToString());
    }

    [Theory]
    [InlineData("soap-env:Client.1033", "El comprobante fue registrado previamente con otros datos", "1033", ResultadoSunat.Excepcion)]
    [InlineData("soap-env:Client.0111", "No tiene el perfil para enviar comprobantes electronicos", "0111", ResultadoSunat.Excepcion)]
    [InlineData("soap-env:Server", "0130 - El sistema no puede responder su solicitud", "0130", ResultadoSunat.Excepcion)]
    [InlineData("soap-env:Client.2335", "El documento electrónico ingresado ha sido alterado", "2335", ResultadoSunat.Rechazado)]
    public async Task Falta_SeLeeSuCodigo(string faultcode, string faultstring, string codigo, ResultadoSunat resultado)
    {
        var manejador = new ManejadorFalso(_ => (HttpStatusCode.InternalServerError, Falta(faultcode, faultstring)));

        var respuesta = await Proveedor(manejador).EnviarComprobanteAsync("x.zip", [1]);

        Assert.Equal(codigo, respuesta.Codigo);
        Assert.Equal(faultstring, respuesta.Descripcion);
        Assert.Equal(resultado, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Theory]
    [InlineData("**base64 inválido**")]
    [InlineData("AQID")]
    public async Task SendBill_ConCdrCorrupto_DevuelveExcepcion(string contenido)
    {
        var manejador = new ManejadorFalso(_ => (HttpStatusCode.OK, Sobre(
            $"<sendBillResponse><applicationResponse>{contenido}</applicationResponse></sendBillResponse>")));

        var respuesta = await Proveedor(manejador).EnviarComprobanteAsync("x.zip", [1]);

        Assert.Equal("CDR", respuesta.Codigo);
        Assert.Null(respuesta.CdrZip);
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Fact]
    public async Task GetStatusCdr_ConBase64Invalido_DevuelveExcepcion()
    {
        var manejador = new ManejadorFalso(_ => (HttpStatusCode.OK, Sobre(
            "<getStatusCdrResponse><statusCode>0</statusCode><content>**base64 inválido**</content></getStatusCdrResponse>")));

        var respuesta = await Proveedor(manejador, FacturacionSettings.ModoProduccion).ConsultarCdrAsync(Ruc, "01", "F001", 1);

        Assert.Equal("CDR", respuesta.Codigo);
        Assert.Null(respuesta.CdrZip);
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Fact]
    public async Task RespuestaQueNoEsSoap_EsExcepcionConElEstadoHttp()
    {
        var manejador = new ManejadorFalso(_ => (HttpStatusCode.ServiceUnavailable, "<html><body>Mantenimiento</body"));

        var respuesta = await Proveedor(manejador).EnviarComprobanteAsync("x.zip", [1]);

        Assert.Equal("HTTP503", respuesta.Codigo);
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(respuesta));
    }

    [Fact]
    public async Task SendSummaryYGetStatus_TicketEnProcesoYLuegoCdr()
    {
        var consultas = 0;
        var manejador = new ManejadorFalso(cuerpo =>
        {
            if (cuerpo.Contains("sendSummary"))
            {
                return (HttpStatusCode.OK, Sobre("<br:sendSummaryResponse xmlns:br=\"http://service.sunat.gob.pe\"><ticket>1732912345678</ticket></br:sendSummaryResponse>"));
            }

            consultas++;
            var estado = consultas == 1
                ? "<statusCode>98</statusCode>"
                : $"<content>{Convert.ToBase64String(CdrZip())}</content><statusCode>0</statusCode>";
            return (HttpStatusCode.OK, Sobre($"<br:getStatusResponse xmlns:br=\"http://service.sunat.gob.pe\"><status>{estado}</status></br:getStatusResponse>"));
        });
        var proveedor = Proveedor(manejador);

        var envio = await proveedor.EnviarResumenAsync($"{Ruc}-RC-20261130-1.zip", [1]);
        var enProceso = await proveedor.ConsultarTicketAsync(envio.Ticket!);
        var terminado = await proveedor.ConsultarTicketAsync(envio.Ticket!);

        Assert.Equal("1732912345678", envio.Ticket);
        Assert.Equal(ResultadoSunat.EnProceso, InterpretacionRespuestaSunat.Interpretar(enProceso));
        Assert.Equal(ResultadoSunat.Aceptado, InterpretacionRespuestaSunat.Interpretar(terminado));
        Assert.Equal("\"urn:getStatus\"", manejador.Recibidas[1].SoapAction);
    }

    internal static SunatProviderSoap ProveedorConEstadoDeTicket(string codigo, string? contenido)
    {
        var elementoContenido = contenido is null ? string.Empty : $"<content>{contenido}</content>";
        return Proveedor(new ManejadorFalso(_ => (HttpStatusCode.OK, Sobre(
            $"<getStatusResponse><status><statusCode>{codigo}</statusCode>{elementoContenido}</status></getStatusResponse>"))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("**base64 inválido**")]
    [InlineData("AQID")]
    public async Task GetStatus_CodigoCeroSinCdrLegible_DevuelveExcepcion(string? contenido)
    {
        var proveedor = ProveedorConEstadoDeTicket("0", contenido);

        var respuesta = await proveedor.ConsultarTicketAsync("123");

        Assert.Equal("CDR", respuesta.Codigo);
        Assert.Null(respuesta.CdrZip);
        Assert.Equal(ResultadoSunat.Excepcion, InterpretacionRespuestaSunat.Interpretar(respuesta));
        if (string.IsNullOrEmpty(contenido))
        {
            Assert.Contains("statusCode 0", respuesta.Descripcion);
            Assert.Contains("volverá a consultar", respuesta.Descripcion);
        }
    }

    // --- Credenciales por ambiente ---

    private async Task<EmisorElectronico> EmisorAsync(AmbienteSunat ambiente, string? usuarioSol = null)
    {
        var emisor = new EmisorElectronico
        {
            Ruc = Ruc, RazonSocial = "TEAM BENAVIDES S.R.L.", DireccionFiscal = "CAL. VILLA HERMOZA NRO. 128",
            Ubigeo = "040104", Ambiente = ambiente, UsuarioSolPrincipal = usuarioSol, Activo = true
        };
        _context.EmisoresElectronicos.Add(emisor);
        await _context.SaveChangesAsync();
        return emisor;
    }

    private CredencialesSunatEmisor Credenciales(string modo, string claveSol = "") =>
        new(_context, Options.Create(new FacturacionSettings { Modo = modo, ClaveSol = claveSol }));

    [Fact]
    public async Task Credenciales_Beta_RucMasModdatos()
    {
        await EmisorAsync(AmbienteSunat.Beta);

        var credenciales = await Credenciales(FacturacionSettings.ModoBeta).ObtenerAsync();

        Assert.Equal(new CredencialesSunat("20455687765MODDATOS", "MODDATOS"), credenciales);
    }

    [Fact]
    public async Task Credenciales_Produccion_UsuarioSolDelEmisorYClaveDeLaConfiguracion()
    {
        await EmisorAsync(AmbienteSunat.Produccion, "USUARIO1");

        var credenciales = await Credenciales(FacturacionSettings.ModoProduccion, "clave-secreta").ObtenerAsync();

        Assert.Equal(new CredencialesSunat("20455687765USUARIO1", "clave-secreta"), credenciales);
    }

    [Fact]
    public async Task Credenciales_AmbientesQueNoCoinciden_NoSeEnvia()
    {
        await EmisorAsync(AmbienteSunat.Produccion, "USUARIO1");

        var error = await Assert.ThrowsAsync<ConfiguracionFacturacionException>(
            () => Credenciales(FacturacionSettings.ModoBeta).ObtenerAsync());

        Assert.Contains("no mezclar ambientes", error.Message);
    }

    [Fact]
    public async Task Credenciales_ProduccionSinClaveOSinEmisor_Fallan()
    {
        await Assert.ThrowsAsync<ConfiguracionFacturacionException>(
            () => Credenciales(FacturacionSettings.ModoBeta).ObtenerAsync());

        await EmisorAsync(AmbienteSunat.Produccion, "USUARIO1");
        var sinClave = await Assert.ThrowsAsync<ConfiguracionFacturacionException>(
            () => Credenciales(FacturacionSettings.ModoProduccion).ObtenerAsync());
        Assert.Contains("Facturacion__ClaveSol", sinClave.Message);
    }

    // --- Alta del emisor ---

    private ConfiguracionEmisorService Configuracion(string password = CertificadoDePrueba.Password) =>
        new(_context,
            Options.Create(new FacturacionSettings { RutaCertificados = _carpeta, CertificadoPassword = password }),
            new EmisionElectronicaServiceTests.EntornoDePrueba(_carpeta));

    private static DatosEmisor Datos(AmbienteSunat ambiente = AmbienteSunat.Beta, string? usuarioSol = null) => new(
        Ruc, "TEAM BENAVIDES S.R.L.", null,
        "CAL. VILLA HERMOZA NRO. 128 BAR. CERRITO LOS ALVAREZ, CERRO COLORADO - AREQUIPA - AREQUIPA",
        "040104", "0000", ambiente, usuarioSol);

    [Fact]
    public async Task Emisor_BetaConCertificadoDePrueba_QuedaListoParaFirmar()
    {
        var resultado = await Configuracion().ConfigurarAsync(Datos(), null, generarCertificadoPrueba: true);

        Assert.True(resultado.IsSuccess, resultado.Error);
        var emisor = resultado.Data!;
        Assert.Equal("20455687765-beta.pfx", emisor.CertificadoRutaRelativa);
        Assert.Equal(AmbienteSunat.Beta, emisor.Ambiente);
        Assert.Null(emisor.NombreComercial);
        Assert.Contains("20455687765", emisor.CertificadoTitular);
        Assert.True(emisor.CertificadoVigenciaHasta > DateTime.UtcNow.AddMonths(11));

        using var certificado = new CertificadoDigitalArchivo(_carpeta, CertificadoDePrueba.Password).Obtener(emisor);
        Assert.True(certificado.HasPrivateKey);
    }

    [Fact]
    public async Task Emisor_ActualizarSinCertificado_ConservaElAnterior()
    {
        var servicio = Configuracion();
        var primero = (await servicio.ConfigurarAsync(Datos(), null, generarCertificadoPrueba: true)).Data!;
        var huella = primero.CertificadoThumbprint;

        var segundo = await servicio.ConfigurarAsync(Datos() with { CodigoEstablecimiento = "0001" }, null, generarCertificadoPrueba: false);

        Assert.True(segundo.IsSuccess, segundo.Error);
        Assert.Equal("0001", segundo.Data!.CodigoEstablecimiento);
        Assert.Equal(huella, segundo.Data.CertificadoThumbprint);
        Assert.Single(_context.EmisoresElectronicos);
    }

    [Fact]
    public async Task Emisor_ActualizarDetraccion_GuardaCuentaYMedioYConservaElResto()
    {
        var servicio = Configuracion();
        await servicio.ConfigurarAsync(Datos(), null, generarCertificadoPrueba: true);

        // Actualización parcial: solo cuenta y medio de detracción, sin reenviar razón social, dirección ni ubigeo.
        var actualizado = await servicio.ConfigurarAsync(
            new DatosEmisor(Ruc, "", null, "", "", "", AmbienteSunat.Beta, null,
                CuentaDetracciones: "00101221911", MedioPagoDetraccion: "001"),
            null, generarCertificadoPrueba: false);

        Assert.True(actualizado.IsSuccess, actualizado.Error);
        Assert.Equal("00101221911", actualizado.Data!.CuentaDetracciones);
        Assert.Equal("001", actualizado.Data.MedioPagoDetraccionCodigo);
        Assert.Equal("TEAM BENAVIDES S.R.L.", actualizado.Data.RazonSocial);
        Assert.Equal("040104", actualizado.Data.Ubigeo);
        Assert.Single(_context.EmisoresElectronicos);
    }

    [Fact]
    public async Task Emisor_CuentaDetraccionNoNumerica_SeRechaza()
    {
        var servicio = Configuracion();
        await servicio.ConfigurarAsync(Datos(), null, generarCertificadoPrueba: true);

        var resultado = await servicio.ConfigurarAsync(
            new DatosEmisor(Ruc, "", null, "", "", "", AmbienteSunat.Beta, null, CuentaDetracciones: "ABC-123"),
            null, generarCertificadoPrueba: false);

        Assert.False(resultado.IsSuccess);
    }

    [Fact]
    public async Task Emisor_ReglasDeProduccionYDelCertificado()
    {
        var servicio = Configuracion();

        Assert.False((await servicio.ConfigurarAsync(Datos(AmbienteSunat.Produccion, "USUARIO1"), null, generarCertificadoPrueba: true)).IsSuccess);
        Assert.False((await servicio.ConfigurarAsync(Datos(AmbienteSunat.Produccion), CertificadoDePrueba.Pfx(), false)).IsSuccess);
        Assert.False((await servicio.ConfigurarAsync(Datos(), null, generarCertificadoPrueba: false)).IsSuccess);

        var otraClave = await Configuracion("otra-clave").ConfigurarAsync(Datos(), CertificadoDePrueba.Pfx(), false);
        Assert.False(otraClave.IsSuccess);
        Assert.Contains("contraseña", otraClave.Error);

        var produccion = await servicio.ConfigurarAsync(Datos(AmbienteSunat.Produccion, "USUARIO1"), CertificadoDePrueba.Pfx(), false);
        Assert.True(produccion.IsSuccess, produccion.Error);
        Assert.Equal("20455687765-produccion.pfx", produccion.Data!.CertificadoRutaRelativa);
        Assert.Equal("USUARIO1", produccion.Data.UsuarioSolPrincipal);
    }

    [Fact]
    public async Task Emisor_OtroRucActivo_QuedaInactivo()
    {
        _context.EmisoresElectronicos.Add(new EmisorElectronico
        {
            Ruc = "20123456789", RazonSocial = "OTRO", DireccionFiscal = "X", Ubigeo = "040101", Activo = true
        });
        await _context.SaveChangesAsync();

        await Configuracion().ConfigurarAsync(Datos(), null, generarCertificadoPrueba: true);

        var activo = Assert.Single(_context.EmisoresElectronicos.Where(e => e.Activo));
        Assert.Equal(Ruc, activo.Ruc);
    }
}

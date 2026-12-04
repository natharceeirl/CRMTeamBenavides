using System.Globalization;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace CRMTeamBenavides.Api.Services.Facturacion;

public sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string ModoSeguridad { get; set; } = "StartTls";
    public string User { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = "ventas@teambenavides.com";
    public string FromName { get; set; } = "TEAM BENAVIDES S.R.L.";
    public string PortalUrl { get; set; } = string.Empty;

    internal SecureSocketOptions? Seguridad => (Port, ModoSeguridad?.Trim().ToUpperInvariant()) switch
    {
        (587, "STARTTLS") => SecureSocketOptions.StartTls,
        (465, "TLSIMPLICITO") => SecureSocketOptions.SslOnConnect,
        _ => null
    };
}

public sealed record CorreoComprobante(
    string Destino, string Emisor, string Tipo, string Numeracion, string FechaEmision, string Moneda, string Total,
    ArchivoDistribucionComprobante Xml, ArchivoDistribucionComprobante? CdrIndividual);

public enum ResultadoCorreoComprobante
{
    Enviado,
    SinConfiguracion,
    ConfiguracionInvalida,
    NoDisponible
}

public interface IEnviadorCorreoComprobante
{
    Task<ResultadoCorreoComprobante> EnviarAsync(CorreoComprobante correo, CancellationToken ct = default);
}

internal interface ITransporteSmtp
{
    Task EnviarAsync(SmtpOptions opciones, SecureSocketOptions seguridad, MimeMessage mensaje, CancellationToken ct);
}

internal sealed class TransporteSmtpMailKit : ITransporteSmtp
{
    public async Task EnviarAsync(SmtpOptions opciones, SecureSocketOptions seguridad, MimeMessage mensaje, CancellationToken ct)
    {
        using var smtp = new SmtpClient();
        await smtp.ConnectAsync(opciones.Host.Trim(), opciones.Port, seguridad, ct);
        if (!string.IsNullOrWhiteSpace(opciones.User))
        {
            await smtp.AuthenticateAsync(opciones.User, opciones.Password, ct);
        }
        await smtp.SendAsync(new SmtpSendRequest(mensaje), ct);
    }
}

internal sealed class EnviadorCorreoComprobante(
    IConfiguration configuracion, ITransporteSmtp transporte, ILogger<EnviadorCorreoComprobante> logger)
    : IEnviadorCorreoComprobante
{
    internal static bool EsCorreoSimple(string? correo) =>
        !string.IsNullOrWhiteSpace(correo) && correo.Length <= 254 && correo.Contains('@') && !correo.Any(char.IsControl)
        && MailboxAddress.TryParse(correo, out var direccion)
        && string.Equals(correo, direccion.Address, StringComparison.Ordinal);

    public async Task<ResultadoCorreoComprobante> EnviarAsync(CorreoComprobante correo, CancellationToken ct = default)
    {
        var seccion = configuracion.GetSection("Smtp");
        if (string.IsNullOrWhiteSpace(seccion["Host"]))
        {
            return ResultadoCorreoComprobante.SinConfiguracion;
        }

        SmtpOptions opciones;
        try
        {
            opciones = seccion.Get<SmtpOptions>() ?? new SmtpOptions();
        }
        catch (InvalidOperationException)
        {
            return ResultadoCorreoComprobante.ConfiguracionInvalida;
        }

        if (opciones.Seguridad is not { } seguridad || !EsCorreoSimple(opciones.FromEmail)
            || string.IsNullOrWhiteSpace(opciones.User) != string.IsNullOrEmpty(opciones.Password))
        {
            return ResultadoCorreoComprobante.ConfiguracionInvalida;
        }

        using var tiempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        tiempo.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var mensaje = CrearMensaje(correo, opciones);
            await transporte.EnviarAsync(opciones, seguridad, mensaje, tiempo.Token);
            return ResultadoCorreoComprobante.Enviado;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is
            (IOException or System.Net.Sockets.SocketException or TimeoutException or OperationCanceledException
             or MailKit.CommandException or MailKit.ProtocolException or MailKit.ServiceNotAuthenticatedException
             or MailKit.Security.AuthenticationException or System.Security.Authentication.AuthenticationException
             or NotSupportedException or ArgumentException))
        {
            // Las excepciones SMTP pueden incluir destinatarios. Solo registramos el tipo de fallo.
            logger.LogWarning("Falló el envío SMTP de un comprobante ({TipoError}).", ex.GetType().Name);
            return ResultadoCorreoComprobante.NoDisponible;
        }
    }

    private static MimeMessage CrearMensaje(CorreoComprobante correo, SmtpOptions opciones)
    {
        var fecha = DateOnly.TryParseExact(correo.FechaEmision, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var fechaFiscal) ? fechaFiscal.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : correo.FechaEmision;
        var cuerpo = new BodyBuilder
        {
            TextBody = $"""
                {correo.Emisor}

                Adjuntamos el comprobante electrónico {correo.Tipo} {correo.Numeracion}.
                Fecha de emisión: {fecha}
                Importe total: {correo.Moneda} {correo.Total}
                """
        };
        if (Uri.TryCreate(opciones.PortalUrl, UriKind.Absolute, out var portal) && portal.Scheme is "https" or "http")
        {
            cuerpo.TextBody += $"\n\nPortal del cliente: {portal.AbsoluteUri}";
        }
        cuerpo.Attachments.Add(correo.Xml.Nombre, correo.Xml.Contenido, ContentType.Parse(correo.Xml.TipoContenido));
        if (correo.CdrIndividual is { } cdr)
        {
            cuerpo.Attachments.Add(cdr.Nombre, cdr.Contenido, ContentType.Parse(cdr.TipoContenido));
        }

        var mensaje = new MimeMessage { Subject = $"{correo.Tipo} {correo.Numeracion}", Body = cuerpo.ToMessageBody() };
        mensaje.From.Add(new MailboxAddress(opciones.FromName, opciones.FromEmail));
        mensaje.To.Add(new MailboxAddress(string.Empty, correo.Destino));
        return mensaje;
    }
}

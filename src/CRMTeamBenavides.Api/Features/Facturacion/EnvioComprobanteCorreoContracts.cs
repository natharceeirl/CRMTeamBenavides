namespace CRMTeamBenavides.Api.Features.Facturacion;

public sealed record EnviarCorreoComprobanteRequest(string? CorreoDestino);

public sealed record EnvioComprobanteCorreoResponse(string CorreoDestino, bool AdjuntoCdr);

public sealed record DistribucionComprobanteResponse(
    string? CorreoCliente, bool TieneXmlFirmado, bool TieneCdrIndividual, bool TieneCdrAdministrativo);

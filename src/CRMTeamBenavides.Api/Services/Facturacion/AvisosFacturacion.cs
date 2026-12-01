using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Services.Facturacion;

/// <summary>
/// Avisos a Gerencia en la campanita (y al teléfono, por la cola de notificaciones) cuando
/// SUNAT rechaza un comprobante, no responde tras los reintentos o una boleta se acerca al
/// plazo. Agrega las notificaciones al contexto; quien llama las guarda.
/// </summary>
public interface IAvisosFacturacion
{
    /// <param name="clave">Un mismo aviso (misma clave) no se repite a quien ya lo recibió.</param>
    Task AvisarGerenciaAsync(string titulo, string mensaje, string? entidad, Guid? entidadId, string clave, CancellationToken ct = default);
}

public sealed class AvisosFacturacion(ApplicationDbContext context) : IAvisosFacturacion
{
    public async Task AvisarGerenciaAsync(string titulo, string mensaje, string? entidad, Guid? entidadId, string clave, CancellationToken ct = default)
    {
        // Gerencia y quien tenga configuracion.editar, el permiso del endpoint de emisión.
        var destinatarios = await context.UsuarioRoles.AsNoTracking()
            .Where(ur => ur.Rol.Activo && ur.Usuario.Activo
                && (ur.Rol.Nombre == RolesDefinidos.GerenciaAdmin
                    || ur.Rol.RolPermisos.Any(rp => rp.Permiso.Activo && rp.Permiso.Codigo == PermisosDefinidos.ConfiguracionEditar)))
            .Select(ur => ur.UsuarioId)
            .Distinct()
            .ToListAsync(ct);

        if (destinatarios.Count == 0)
        {
            return;
        }

        var yaAvisados = await context.Notificaciones.AsNoTracking()
            .Where(n => n.Activo && n.ClaveAgrupacion == clave)
            .Select(n => n.UsuarioId)
            .ToListAsync(ct);
        yaAvisados.AddRange(context.Notificaciones.Local.Where(n => n.ClaveAgrupacion == clave).Select(n => n.UsuarioId));

        foreach (var usuarioId in destinatarios.Except(yaAvisados))
        {
            context.Notificaciones.Add(new Notificacion
            {
                UsuarioId = usuarioId,
                Tipo = TipoNotificacion.ComprobanteSunat,
                Titulo = Recortar(titulo, 120),
                Mensaje = Recortar(mensaje, 300),
                Entidad = entidad,
                EntidadId = entidadId,
                ClaveAgrupacion = Recortar(clave, 150),
                EstadoEnvio = EstadoEnvioNotificacion.Pendiente,
                FechaCreacion = DateTime.UtcNow,
                Activo = true
            });
        }
    }

    private static string Recortar(string texto, int largo) => texto.Length <= largo ? texto : texto[..largo];
}

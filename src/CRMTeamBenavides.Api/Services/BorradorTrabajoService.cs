using System.Text.Json;
using CRMTeamBenavides.Api.Features.BorradoresTrabajo;
using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CRMTeamBenavides.Api.Services;

/// <summary>
/// Gestiona el ciclo de vida completo de los Borradores y notas del técnico:
/// captura aislada sin afectar stock/precios/totales, revisión exclusiva de Gerencia/Admin
/// y pase a limpio transaccional reutilizando IOrdenServicioService.AgregarDetalleAsync.
/// </summary>
public class BorradorTrabajoService : IBorradorTrabajoService
{
    private const int CantidadCandadosSecuencia = 64;
    private static readonly SemaphoreSlim[] CandadosSecuenciaPorOrden =
        Enumerable.Range(0, CantidadCandadosSecuencia).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private static readonly SemaphoreSlim[] CandadosProductos =
        Enumerable.Range(0, CantidadCandadosSecuencia).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private readonly ApplicationDbContext _context;
    private readonly IOrdenServicioService _ordenServicioService;
    private readonly IAuditoriaService _auditoriaService;

    private static int IndiceCandado(Guid id) => (id.GetHashCode() & int.MaxValue) % CantidadCandadosSecuencia;

    private static SemaphoreSlim ObtenerCandadoSecuencia(Guid ordenServicioId) =>
        CandadosSecuenciaPorOrden[IndiceCandado(ordenServicioId)];

    internal static List<Guid> OrdenarIdsParaBloqueo(IEnumerable<Guid> ids) =>
        ids.Distinct().OrderBy(id => id).ToList();

    public BorradorTrabajoService(
        ApplicationDbContext context,
        IOrdenServicioService ordenServicioService,
        IAuditoriaService auditoriaService)
    {
        _context = context;
        _ordenServicioService = ordenServicioService;
        _auditoriaService = auditoriaService;
    }

    public async Task<ServiceResult<List<BorradorTrabajoDetalleResponse>>> ListarPorOrdenAsync(
        Guid ordenServicioId,
        Guid? soloAutorId = null,
        CancellationToken ct = default)
    {
        var orden = await _context.OrdenesServicio
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == ordenServicioId && o.Activo, ct);

        if (orden is null)
        {
            return ServiceResult<List<BorradorTrabajoDetalleResponse>>.NotFound("Orden de servicio no encontrada.");
        }

        if (soloAutorId.HasValue && orden.TecnicoAsignadoId != soloAutorId.Value)
        {
            return ServiceResult<List<BorradorTrabajoDetalleResponse>>.Forbidden(
                "No tiene autorización para consultar borradores de órdenes asignadas a otro técnico.");
        }

        var query = QueryDetalle()
            .Where(b => b.OrdenServicioId == ordenServicioId && b.Activo);

        if (soloAutorId.HasValue)
        {
            query = query.Where(b => b.TecnicoAutorId == soloAutorId.Value);
        }

        var lista = await query
            .OrderByDescending(b => b.NumeroSecuencia)
            .ToListAsync(ct);

        var parametros = await PrecioLista.ParametrosAsync(_context);
        return ServiceResult<List<BorradorTrabajoDetalleResponse>>.Success(
            lista.Select(b => MapToDetalle(b, parametros)).ToList());
    }

    public async Task<List<BorradorTrabajoResumenResponse>> ListarBandejaAsync(
        EstadoBorradorTrabajo? estado = null,
        Guid? ordenServicioId = null,
        Guid? tecnicoId = null,
        bool? soloConAlertaPrecio = null,
        string? busqueda = null,
        DateTime? fechaDesde = null,
        DateTime? fechaHasta = null,
        CancellationToken ct = default)
    {
        var query = _context.BorradoresTrabajoOrden
            .AsNoTracking()
            .Include(b => b.OrdenServicio)
                .ThenInclude(o => o.Cliente)
            .Include(b => b.OrdenServicio)
                .ThenInclude(o => o.Vehiculo)
            .Include(b => b.OrdenServicio)
                .ThenInclude(o => o.Ventas.Where(v => v.Activo))
            .Include(b => b.TecnicoAutor)
            .Include(b => b.UsuarioRevisor)
            .Include(b => b.Items.Where(i => i.Activo))
            .Where(b => b.Activo && b.OrdenServicio.Activo);

        if (estado.HasValue)
        {
            query = query.Where(b => b.Estado == estado.Value);
        }

        if (ordenServicioId.HasValue)
        {
            query = query.Where(b => b.OrdenServicioId == ordenServicioId.Value);
        }

        if (tecnicoId.HasValue)
        {
            query = query.Where(b => b.TecnicoAutorId == tecnicoId.Value);
        }

        if (soloConAlertaPrecio == true)
        {
            query = query.Where(b => b.Items.Any(i => i.Activo && i.RequiereRevisionPrecio));
        }

        if (fechaDesde.HasValue)
        {
            var desdeUtc = HoraPeru.InicioDelDiaUtc(fechaDesde.Value);
            query = query.Where(b => (b.FechaEnvioRevision ?? b.FechaCreacion) >= desdeUtc);
        }

        if (fechaHasta.HasValue)
        {
            var hastaExclusivoUtc = HoraPeru.InicioDelDiaUtc(fechaHasta.Value.Date.AddDays(1));
            query = query.Where(b => (b.FechaEnvioRevision ?? b.FechaCreacion) < hastaExclusivoUtc);
        }

        var borradores = await query
            .OrderByDescending(b => b.Estado == EstadoBorradorTrabajo.EnviadoRevision)
            .ThenByDescending(b => b.FechaEnvioRevision ?? b.FechaCreacion)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var term = busqueda.Trim().ToLowerInvariant();
            borradores = borradores.Where(b =>
                (b.OrdenServicio.NumeroOrden?.ToLowerInvariant().Contains(term) ?? false)
                || (b.TecnicoAutor.NombreCompleto?.ToLowerInvariant().Contains(term) ?? false)
                || (b.OrdenServicio.Cliente?.NombreCompleto?.ToLowerInvariant().Contains(term) ?? false)
                || (b.OrdenServicio.Vehiculo?.Placa?.ToLowerInvariant().Contains(term) ?? false)
                || (b.Titulo?.ToLowerInvariant().Contains(term) ?? false)
                || (b.ObservacionesTecnicas?.ToLowerInvariant().Contains(term) ?? false)
                || b.Items.Any(i => i.Activo && i.Descripcion.ToLowerInvariant().Contains(term)))
                .ToList();
        }

        return borradores.Select(MapToResumen).ToList();
    }

    public async Task<ServiceResult<BorradorTrabajoDetalleResponse>> ObtenerPorIdAsync(
        Guid borradorId,
        Guid? soloAutorId = null,
        CancellationToken ct = default)
    {
        var borrador = await QueryDetalle()
            .FirstOrDefaultAsync(b => b.Id == borradorId && b.Activo, ct);

        if (borrador is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Borrador técnico no encontrado.");
        }

        if (soloAutorId.HasValue
            && (borrador.TecnicoAutorId != soloAutorId.Value || borrador.OrdenServicio.TecnicoAsignadoId != soloAutorId.Value))
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Forbidden(
                "No tiene autorización para consultar borradores de otros técnicos o de órdenes no asignadas.");
        }

        var parametros = await PrecioLista.ParametrosAsync(_context);
        return ServiceResult<BorradorTrabajoDetalleResponse>.Success(MapToDetalle(borrador, parametros));
    }

    public async Task<ServiceResult<BorradorTrabajoDetalleResponse>> CrearAsync(
        Guid ordenServicioId,
        CrearBorradorTrabajoRequest request,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default)
    {
        var orden = await _context.OrdenesServicio
            .FirstOrDefaultAsync(o => o.Id == ordenServicioId && o.Activo, ct);

        if (orden is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Orden de servicio no encontrada.");
        }

        if (soloOrdenAsignada && orden.TecnicoAsignadoId != usuarioId)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Forbidden(
                "Solo puede crear borradores en órdenes de servicio asignadas a su cargo.");
        }

        if (orden.Estado == EstadoOrdenServicio.Cancelada || orden.Estado == EstadoOrdenServicio.Entregada)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"No se pueden crear borradores en una orden en estado '{orden.Estado}'.");
        }

        var parametros = await PrecioLista.ParametrosAsync(_context);
        var (itemsValidados, errorItems) = await ConstruirItemsAsync(request.Items ?? [], usuarioId, parametros, ct);
        if (errorItems is not null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(errorItems);
        }

        var observaciones = NormalizarTexto(request.ObservacionesTecnicas, 2000);
        if (request.EnviarARevision && itemsValidados.Count == 0 && string.IsNullOrWhiteSpace(observaciones))
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                "Para enviar el borrador a revisión debe registrar al menos un concepto o una observación técnica.");
        }

        var candado = ObtenerCandadoSecuencia(ordenServicioId);
        await candado.WaitAsync(ct);
        BorradorTrabajoOrden borrador;
        try
        {
            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                if (_context.Database.IsRelational())
                {
                    // Serializa en BD la generación de NumeroSecuencia por OS entre instancias concurrentes
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"OrdenesServicio\" WHERE \"Id\" = {ordenServicioId} FOR UPDATE", ct);
                }

                var ultimaSecuencia = await _context.BorradoresTrabajoOrden
                    .Where(b => b.OrdenServicioId == ordenServicioId)
                    .Select(b => (int?)b.NumeroSecuencia)
                    .MaxAsync(ct) ?? 0;

                var ahora = DateTime.UtcNow;
                var estadoInicial = request.EnviarARevision
                    ? EstadoBorradorTrabajo.EnviadoRevision
                    : EstadoBorradorTrabajo.Borrador;

                borrador = new BorradorTrabajoOrden
                {
                    Id = Guid.NewGuid(),
                    OrdenServicioId = ordenServicioId,
                    TecnicoAutorId = usuarioId,
                    NumeroSecuencia = ultimaSecuencia + 1,
                    Titulo = NormalizarTexto(request.Titulo, 200),
                    ObservacionesTecnicas = observaciones,
                    Estado = estadoInicial,
                    FechaEnvioRevision = request.EnviarARevision ? ahora : null,
                    UsuarioEnvioId = request.EnviarARevision ? usuarioId : null,
                    FechaCreacion = ahora,
                    CreadoPorId = usuarioId,
                    Activo = true
                };

                foreach (var item in itemsValidados)
                {
                    item.BorradorTrabajoOrdenId = borrador.Id;
                    borrador.Items.Add(item);
                }

                borrador.Historial.Add(new HistorialBorradorTrabajoOrden
                {
                    Id = Guid.NewGuid(),
                    BorradorTrabajoOrdenId = borrador.Id,
                    Accion = request.EnviarARevision ? "CreadoYEnviado" : "Creado",
                    EstadoAnterior = null,
                    EstadoNuevo = estadoInicial,
                    UsuarioId = usuarioId,
                    Fecha = ahora,
                    Observaciones = request.EnviarARevision
                        ? "Borrador técnico creado y enviado a revisión de Gerencia/Admin."
                        : "Borrador técnico creado.",
                    FechaCreacion = ahora,
                    CreadoPorId = usuarioId,
                    Activo = true
                });

                _context.BorradoresTrabajoOrden.Add(borrador);

                _auditoriaService.EncolarEventoEnTransaccion(
                    usuarioId,
                    request.EnviarARevision ? "BorradorTrabajoCreadoYEnviado" : "BorradorTrabajoCreado",
                    "OrdenServicio",
                    ordenServicioId.ToString(),
                    new
                    {
                        BorradorId = borrador.Id,
                        borrador.NumeroSecuencia,
                        Estado = estadoInicial.ToString(),
                        CantidadItems = itemsValidados.Count,
                        AlertasPrecio = itemsValidados.Count(i => i.RequiereRevisionPrecio)
                    },
                    ahora);

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(ct);
                return ServiceResult<BorradorTrabajoDetalleResponse>.Conflict(
                    "Otro borrador se registró simultáneamente para esta orden. Intente nuevamente.");
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        }
        finally
        {
            candado.Release();
        }

        return await ObtenerPorIdAsync(borrador.Id, soloAutorId: null, ct);
    }

    public async Task<ServiceResult<BorradorTrabajoDetalleResponse>> ActualizarAsync(
        Guid ordenServicioId,
        Guid borradorId,
        ActualizarBorradorTrabajoRequest request,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default)
    {
        var borrador = await _context.BorradoresTrabajoOrden
            .Include(b => b.OrdenServicio)
            .Include(b => b.Items.Where(i => i.Activo))
            .FirstOrDefaultAsync(b => b.Id == borradorId && b.OrdenServicioId == ordenServicioId && b.Activo, ct);

        if (borrador is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Borrador técnico no encontrado.");
        }

        if (borrador.TecnicoAutorId != usuarioId)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Forbidden(
                "Solo el técnico autor puede modificar su borrador.");
        }

        if (soloOrdenAsignada && borrador.OrdenServicio.TecnicoAsignadoId != usuarioId)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Forbidden(
                "No tiene autorización para editar borradores de órdenes asignadas a otro técnico.");
        }

        if (borrador.Estado != EstadoBorradorTrabajo.Borrador && borrador.Estado != EstadoBorradorTrabajo.Observado)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"No se puede editar un borrador en estado '{NombreEstado(borrador.Estado)}'. Solo se editan borradores en estado Borrador u Observado.");
        }

        if (borrador.OrdenServicio.Estado == EstadoOrdenServicio.Cancelada || borrador.OrdenServicio.Estado == EstadoOrdenServicio.Entregada)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"No se pueden editar borradores en una orden en estado '{borrador.OrdenServicio.Estado}'.");
        }

        var parametros = await PrecioLista.ParametrosAsync(_context);
        var (itemsNuevos, errorItems) = await ConstruirItemsAsync(request.Items ?? [], usuarioId, parametros, ct);
        if (errorItems is not null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(errorItems);
        }

        var observaciones = NormalizarTexto(request.ObservacionesTecnicas, 2000);
        if (request.EnviarARevision && itemsNuevos.Count == 0 && string.IsNullOrWhiteSpace(observaciones))
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                "Para enviar el borrador a revisión debe registrar al menos un concepto o una observación técnica.");
        }

        var ahora = DateTime.UtcNow;
        var estadoAnterior = borrador.Estado;
        var estadoNuevo = request.EnviarARevision
            ? EstadoBorradorTrabajo.EnviadoRevision
            : estadoAnterior;

        // Reemplazo lógico de los conceptos del borrador (mientras no fue aprobado ni aplicado)
        foreach (var existente in borrador.Items.Where(i => i.Activo))
        {
            existente.Activo = false;
            existente.ModificadoPorId = usuarioId;
            existente.FechaModificacion = ahora;
        }

        foreach (var nuevo in itemsNuevos)
        {
            nuevo.BorradorTrabajoOrdenId = borrador.Id;
            _context.ItemsBorradorTrabajoOrden.Add(nuevo);
        }

        borrador.Titulo = NormalizarTexto(request.Titulo, 200);
        borrador.ObservacionesTecnicas = observaciones;
        borrador.Estado = estadoNuevo;
        borrador.ModificadoPorId = usuarioId;
        borrador.FechaModificacion = ahora;

        if (request.EnviarARevision)
        {
            borrador.FechaEnvioRevision = ahora;
            borrador.UsuarioEnvioId = usuarioId;
            borrador.FechaRevision = null;
            borrador.UsuarioRevisorId = null;
            borrador.MotivoRevision = null;
        }

        _context.HistorialBorradoresTrabajoOrden.Add(new HistorialBorradorTrabajoOrden
        {
            Id = Guid.NewGuid(),
            BorradorTrabajoOrdenId = borrador.Id,
            Accion = request.EnviarARevision
                ? (estadoAnterior == EstadoBorradorTrabajo.Observado ? "CorregidoYReenviado" : "EnviadoRevision")
                : "Actualizado",
            EstadoAnterior = estadoAnterior,
            EstadoNuevo = estadoNuevo,
            UsuarioId = usuarioId,
            Fecha = ahora,
            Observaciones = request.EnviarARevision
                ? (estadoAnterior == EstadoBorradorTrabajo.Observado
                    ? "Borrador corregido y reenviado a revisión."
                    : "Borrador enviado a revisión de Gerencia/Admin.")
                : "Borrador actualizado.",
            FechaCreacion = ahora,
            CreadoPorId = usuarioId,
            Activo = true
        });

        _auditoriaService.EncolarEventoEnTransaccion(
            usuarioId,
            request.EnviarARevision ? "BorradorTrabajoEnviadoRevision" : "BorradorTrabajoActualizado",
            "OrdenServicio",
            ordenServicioId.ToString(),
            new
            {
                BorradorId = borrador.Id,
                borrador.NumeroSecuencia,
                EstadoAnterior = estadoAnterior.ToString(),
                EstadoNuevo = estadoNuevo.ToString(),
                CantidadItems = itemsNuevos.Count,
                AlertasPrecio = itemsNuevos.Count(i => i.RequiereRevisionPrecio)
            },
            ahora);

        await _context.SaveChangesAsync(ct);

        return await ObtenerPorIdAsync(borrador.Id, soloAutorId: null, ct);
    }

    public async Task<ServiceResult<bool>> EliminarAsync(
        Guid ordenServicioId,
        Guid borradorId,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default)
    {
        var borrador = await _context.BorradoresTrabajoOrden
            .Include(b => b.OrdenServicio)
            .FirstOrDefaultAsync(b => b.Id == borradorId && b.OrdenServicioId == ordenServicioId && b.Activo, ct);

        if (borrador is null)
        {
            return ServiceResult<bool>.NotFound("Borrador técnico no encontrado.");
        }

        if (borrador.TecnicoAutorId != usuarioId)
        {
            return ServiceResult<bool>.Forbidden("Solo el técnico autor puede eliminar su borrador.");
        }

        if (soloOrdenAsignada && borrador.OrdenServicio.TecnicoAsignadoId != usuarioId)
        {
            return ServiceResult<bool>.Forbidden(
                "No tiene autorización para eliminar borradores de órdenes asignadas a otro técnico.");
        }

        if (borrador.OrdenServicio.Estado == EstadoOrdenServicio.Cancelada
            || borrador.OrdenServicio.Estado == EstadoOrdenServicio.Entregada)
        {
            return ServiceResult<bool>.Invalid(
                $"No se pueden eliminar borradores en una orden en estado '{borrador.OrdenServicio.Estado}'.");
        }

        if (borrador.Estado != EstadoBorradorTrabajo.Borrador)
        {
            return ServiceResult<bool>.Invalid(
                $"No se puede eliminar un borrador en estado '{NombreEstado(borrador.Estado)}'. Solo se eliminan borradores sin enviar.");
        }

        var ahora = DateTime.UtcNow;
        borrador.Activo = false;
        borrador.ModificadoPorId = usuarioId;
        borrador.FechaModificacion = ahora;

        _auditoriaService.EncolarEventoEnTransaccion(
            usuarioId,
            "BorradorTrabajoEliminado",
            "OrdenServicio",
            ordenServicioId.ToString(),
            new { BorradorId = borrador.Id, borrador.NumeroSecuencia },
            ahora);

        await _context.SaveChangesAsync(ct);
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<BorradorTrabajoDetalleResponse>> EnviarARevisionAsync(
        Guid ordenServicioId,
        Guid borradorId,
        Guid usuarioId,
        bool soloOrdenAsignada,
        CancellationToken ct = default)
    {
        var borrador = await _context.BorradoresTrabajoOrden
            .Include(b => b.OrdenServicio)
            .Include(b => b.Items.Where(i => i.Activo))
            .FirstOrDefaultAsync(b => b.Id == borradorId && b.OrdenServicioId == ordenServicioId && b.Activo, ct);

        if (borrador is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Borrador técnico no encontrado.");
        }

        if (borrador.TecnicoAutorId != usuarioId)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Forbidden(
                "Solo el técnico autor puede enviar su borrador a revisión.");
        }

        if (soloOrdenAsignada && borrador.OrdenServicio.TecnicoAsignadoId != usuarioId)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Forbidden(
                "No tiene autorización sobre borradores de órdenes asignadas a otro técnico.");
        }

        if (borrador.OrdenServicio.Estado == EstadoOrdenServicio.Cancelada
            || borrador.OrdenServicio.Estado == EstadoOrdenServicio.Entregada)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"No se pueden enviar borradores a revisión en una orden en estado '{borrador.OrdenServicio.Estado}'.");
        }

        if (borrador.Estado != EstadoBorradorTrabajo.Borrador && borrador.Estado != EstadoBorradorTrabajo.Observado)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"Solo se pueden enviar a revisión borradores en estado Borrador u Observado (estado actual: '{NombreEstado(borrador.Estado)}').");
        }

        var tieneItems = borrador.Items.Any(i => i.Activo);
        if (!tieneItems && string.IsNullOrWhiteSpace(borrador.ObservacionesTecnicas))
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                "Para enviar el borrador a revisión debe registrar al menos un concepto o una observación técnica.");
        }

        var ahora = DateTime.UtcNow;
        var estadoAnterior = borrador.Estado;
        borrador.Estado = EstadoBorradorTrabajo.EnviadoRevision;
        borrador.FechaEnvioRevision = ahora;
        borrador.UsuarioEnvioId = usuarioId;
        borrador.FechaRevision = null;
        borrador.UsuarioRevisorId = null;
        borrador.MotivoRevision = null;
        borrador.ModificadoPorId = usuarioId;
        borrador.FechaModificacion = ahora;

        _context.HistorialBorradoresTrabajoOrden.Add(new HistorialBorradorTrabajoOrden
        {
            Id = Guid.NewGuid(),
            BorradorTrabajoOrdenId = borrador.Id,
            Accion = estadoAnterior == EstadoBorradorTrabajo.Observado ? "ReenviadoRevision" : "EnviadoRevision",
            EstadoAnterior = estadoAnterior,
            EstadoNuevo = EstadoBorradorTrabajo.EnviadoRevision,
            UsuarioId = usuarioId,
            Fecha = ahora,
            Observaciones = estadoAnterior == EstadoBorradorTrabajo.Observado
                ? "Borrador corregido y reenviado a revisión."
                : "Borrador enviado a revisión de Gerencia/Admin.",
            FechaCreacion = ahora,
            CreadoPorId = usuarioId,
            Activo = true
        });

        _auditoriaService.EncolarEventoEnTransaccion(
            usuarioId,
            "BorradorTrabajoEnviadoRevision",
            "OrdenServicio",
            ordenServicioId.ToString(),
            new
            {
                BorradorId = borrador.Id,
                borrador.NumeroSecuencia,
                EstadoAnterior = estadoAnterior.ToString(),
                EstadoNuevo = nameof(EstadoBorradorTrabajo.EnviadoRevision)
            },
            ahora);

        await _context.SaveChangesAsync(ct);

        return await ObtenerPorIdAsync(borrador.Id, soloAutorId: null, ct);
    }

    public async Task<ServiceResult<BorradorTrabajoDetalleResponse>> RevisarAsync(
        Guid borradorId,
        RevisarBorradorTrabajoRequest request,
        Guid revisorId,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(request.Accion))
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid("La acción de revisión indicada no es válida.");
        }

        var motivo = NormalizarTexto(request.Motivo, 1000);
        if ((request.Accion == AccionRevisionBorrador.Observar || request.Accion == AccionRevisionBorrador.Rechazar)
            && string.IsNullOrWhiteSpace(motivo))
        {
            var etiqueta = request.Accion == AccionRevisionBorrador.Observar ? "observar" : "rechazar";
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"Debe indicar obligatoriamente el motivo para {etiqueta} el borrador.");
        }

        var borrador = await _context.BorradoresTrabajoOrden
            .Include(b => b.OrdenServicio)
            .Include(b => b.Items.Where(i => i.Activo))
            .FirstOrDefaultAsync(b => b.Id == borradorId && b.Activo, ct);

        if (borrador is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Borrador técnico no encontrado.");
        }

        if (borrador.Estado != EstadoBorradorTrabajo.EnviadoRevision)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                $"Solo se pueden revisar borradores en estado 'Enviado a revisión' (estado actual: '{NombreEstado(borrador.Estado)}').");
        }

        if (request.Accion == AccionRevisionBorrador.Aprobar
            && !borrador.Items.Any(i => i.Activo)
            && string.IsNullOrWhiteSpace(borrador.ObservacionesTecnicas))
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                "No se puede aprobar un borrador sin conceptos ni observaciones técnicas.");
        }

        var ahora = DateTime.UtcNow;
        var estadoAnterior = borrador.Estado;
        var estadoNuevo = request.Accion switch
        {
            AccionRevisionBorrador.Aprobar => EstadoBorradorTrabajo.Aprobado,
            AccionRevisionBorrador.Observar => EstadoBorradorTrabajo.Observado,
            _ => EstadoBorradorTrabajo.Rechazado
        };

        var accionHistorial = request.Accion switch
        {
            AccionRevisionBorrador.Aprobar => "Aprobado",
            AccionRevisionBorrador.Observar => "Observado",
            _ => "Rechazado"
        };

        // IMPORTANTE: Revisar/aprobar el borrador NUNCA altera OrdenServicio, DetallesServicio,
        // Productos, Servicios, MovimientosInventario ni Ventas.
        borrador.Estado = estadoNuevo;
        borrador.UsuarioRevisorId = revisorId;
        borrador.FechaRevision = ahora;
        borrador.MotivoRevision = motivo;
        borrador.ModificadoPorId = revisorId;
        borrador.FechaModificacion = ahora;

        _context.HistorialBorradoresTrabajoOrden.Add(new HistorialBorradorTrabajoOrden
        {
            Id = Guid.NewGuid(),
            BorradorTrabajoOrdenId = borrador.Id,
            Accion = accionHistorial,
            EstadoAnterior = estadoAnterior,
            EstadoNuevo = estadoNuevo,
            UsuarioId = revisorId,
            Fecha = ahora,
            Observaciones = motivo ?? (request.Accion == AccionRevisionBorrador.Aprobar
                ? "Borrador aprobado por Gerencia/Admin."
                : null),
            FechaCreacion = ahora,
            CreadoPorId = revisorId,
            Activo = true
        });

        _auditoriaService.EncolarEventoEnTransaccion(
            revisorId,
            $"BorradorTrabajo{accionHistorial}",
            "OrdenServicio",
            borrador.OrdenServicioId.ToString(),
            new
            {
                BorradorId = borrador.Id,
                borrador.NumeroSecuencia,
                EstadoAnterior = estadoAnterior.ToString(),
                EstadoNuevo = estadoNuevo.ToString(),
                Motivo = motivo
            },
            ahora);

        await _context.SaveChangesAsync(ct);

        return await ObtenerPorIdAsync(borrador.Id, soloAutorId: null, ct);
    }

    public async Task<ServiceResult<ResultadoAplicarBorradorResponse>> AplicarAOrdenAsync(
        Guid borradorId,
        AplicarBorradorAOrdenRequest request,
        Guid usuarioId,
        bool puedeModificarPrecios,
        CancellationToken ct = default)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                "Debe seleccionar al menos un concepto aprobado para pasar a limpio en la orden.");
        }

        var idsUnicos = new HashSet<Guid>();
        foreach (var itemReq in request.Items)
        {
            if (!idsUnicos.Add(itemReq.ItemBorradorId))
            {
                return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                    "La solicitud contiene conceptos repetidos para aplicar.");
            }
            if (itemReq.Cantidad <= 0)
            {
                return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                    "La cantidad oficial a aplicar en la orden debe ser un entero mayor a 0.");
            }
            if (!Enum.IsDefined(itemReq.TipoItem))
            {
                return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid("El tipo de ítem oficial indicado no es válido.");
            }
        }

        // Calcular productos potencialmente involucrados para adquirir candados en memoria en orden determinista
        // (protege además pruebas concurrentes sin BD relacional) y luego bloqueos FOR UPDATE deterministas en BD.
        var borradorPrevioIds = await _context.ItemsBorradorTrabajoOrden
            .AsNoTracking()
            .Where(i => i.BorradorTrabajoOrdenId == borradorId && i.Activo && i.ProductoId != null)
            .Select(i => i.ProductoId!.Value)
            .ToListAsync(ct);

        var productosCandidatos = OrdenarIdsParaBloqueo(
            request.Items
                .Where(i => i.TipoItem == TipoItemServicio.Repuesto && i.ProductoId.HasValue)
                .Select(i => i.ProductoId!.Value)
                .Concat(borradorPrevioIds));

        var indicesCandadoProd = productosCandidatos
            .Select(IndiceCandado)
            .Distinct()
            .OrderBy(i => i)
            .ToList();

        var candadosAdquiridos = new List<SemaphoreSlim>(indicesCandadoProd.Count);
        try
        {
            foreach (var idx in indicesCandadoProd)
            {
                var sem = CandadosProductos[idx];
                await sem.WaitAsync(ct);
                candadosAdquiridos.Add(sem);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(ct);
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"BorradoresTrabajoOrden\" WHERE \"Id\" = {borradorId} FOR UPDATE", ct);
                }

                var borrador = await _context.BorradoresTrabajoOrden
                    .Include(b => b.OrdenServicio)
                    .Include(b => b.Items.Where(i => i.Activo))
                    .FirstOrDefaultAsync(b => b.Id == borradorId && b.Activo, ct);

                if (borrador is null)
                {
                    await transaction.RollbackAsync(ct);
                    return ServiceResult<ResultadoAplicarBorradorResponse>.NotFound("Borrador técnico no encontrado.");
                }

                if (borrador.Estado != EstadoBorradorTrabajo.Aprobado)
                {
                    await transaction.RollbackAsync(ct);
                    return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                        $"Solo se pueden aplicar a la orden conceptos de un borrador en estado 'Aprobado' (estado actual: '{NombreEstado(borrador.Estado)}').");
                }

                var itemsPorId = borrador.Items.Where(i => i.Activo).ToDictionary(i => i.Id);
                foreach (var itemReq in request.Items)
                {
                    if (!itemsPorId.TryGetValue(itemReq.ItemBorradorId, out var itemBorrador))
                    {
                        await transaction.RollbackAsync(ct);
                        return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                            "Uno de los conceptos seleccionados no pertenece a este borrador.");
                    }

                    if (itemBorrador.EstadoAplicacion == EstadoAplicacionItemBorrador.AplicadoAOrden
                        || itemBorrador.DetalleServicioGeneradoId.HasValue)
                    {
                        await transaction.RollbackAsync(ct);
                        return ServiceResult<ResultadoAplicarBorradorResponse>.Conflict(
                            $"El concepto '{itemBorrador.Descripcion}' ya fue aplicado previamente a la orden.");
                    }
                }

                // Prevalidación atómica de stock acumulado con bloqueo pesimista determinista por ID ascendente
                var demandaPorProducto = new Dictionary<Guid, int>();
                foreach (var itemReq in request.Items)
                {
                    if (itemReq.TipoItem == TipoItemServicio.Repuesto)
                    {
                        var itemBorrador = itemsPorId[itemReq.ItemBorradorId];
                        var prodId = itemReq.ProductoId ?? itemBorrador.ProductoId;
                        if (!prodId.HasValue)
                        {
                            await transaction.RollbackAsync(ct);
                            return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                                $"Para aplicar '{itemBorrador.Descripcion}' como Repuesto debe seleccionar un producto del inventario.");
                        }

                        demandaPorProducto[prodId.Value] = demandaPorProducto.GetValueOrDefault(prodId.Value) + itemReq.Cantidad;
                    }
                }

                if (demandaPorProducto.Count > 0)
                {
                    var idsProdOrdenados = OrdenarIdsParaBloqueo(demandaPorProducto.Keys);
                    if (_context.Database.IsRelational())
                    {
                        // Bloqueo FOR UPDATE en orden determinista por Id para prevenir deadlocks por orden inverso
                        foreach (var prodId in idsProdOrdenados)
                        {
                            await _context.Database.ExecuteSqlInterpolatedAsync(
                                $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {prodId} FOR UPDATE", ct);
                        }
                    }

                    var prodsStock = await _context.Productos
                        .AsNoTracking()
                        .Where(p => idsProdOrdenados.Contains(p.Id) && p.Activo)
                        .ToDictionaryAsync(p => p.Id, ct);

                    foreach (var prodId in idsProdOrdenados)
                    {
                        var cantidadNecesaria = demandaPorProducto[prodId];
                        if (!prodsStock.TryGetValue(prodId, out var prod))
                        {
                            await transaction.RollbackAsync(ct);
                            return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                                "Uno de los productos seleccionados no existe o está inactivo.");
                        }

                        if (prod.Tipo == TipoProducto.Vehiculo)
                        {
                            await transaction.RollbackAsync(ct);
                            return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                                $"«{prod.Nombre}» es una moto: se vende desde Ventas, con su serie.");
                        }

                        if (prod.StockActual < cantidadNecesaria)
                        {
                            await transaction.RollbackAsync(ct);
                            return ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                                $"Stock insuficiente para el producto '{prod.Nombre}'. Stock disponible: {prod.StockActual}, solicitado: {cantidadNecesaria}.");
                        }
                    }
                }

                var detallesGenerados = new List<DetalleServicioResponse>();
                var ahora = DateTime.UtcNow;

                foreach (var itemReq in request.Items)
                {
                    var itemBorrador = itemsPorId[itemReq.ItemBorradorId];
                    var productoId = itemReq.TipoItem == TipoItemServicio.Repuesto
                        ? (itemReq.ProductoId ?? itemBorrador.ProductoId)
                        : null;
                    var servicioId = itemReq.TipoItem == TipoItemServicio.Servicio
                        ? (itemReq.ServicioId ?? itemBorrador.ServicioId)
                        : null;
                    var descripcion = !string.IsNullOrWhiteSpace(itemReq.Descripcion)
                        ? itemReq.Descripcion.Trim()
                        : itemBorrador.Descripcion;

                    // Reutiliza íntegramente las reglas oficiales: estado de OS, liquidación,
                    // validación y descuento de stock, MovimientoInventario, precio oficial, IGV y totales.
                    var agregarReq = new AgregarDetalleServicioRequest(
                        ProductoId: productoId,
                        Descripcion: descripcion,
                        Cantidad: itemReq.Cantidad,
                        PrecioUnitario: itemReq.PrecioUnitario,
                        TipoItem: itemReq.TipoItem,
                        ServicioId: servicioId,
                        TipoAfectacionIgv: itemReq.TipoAfectacionIgv,
                        PrecioIncluyeIgv: itemReq.PrecioIncluyeIgv);

                    var resultadoDetalle = await _ordenServicioService.AgregarDetalleAsync(
                        borrador.OrdenServicioId,
                        agregarReq,
                        puedeModificarPrecios,
                        soloTecnicoId: null,
                        usuarioId: usuarioId);

                    if (!resultadoDetalle.IsSuccess)
                    {
                        await transaction.RollbackAsync(ct);
                        return resultadoDetalle.Status switch
                        {
                            ServiceResultStatus.NotFound => ServiceResult<ResultadoAplicarBorradorResponse>.NotFound(resultadoDetalle.Error),
                            ServiceResultStatus.Forbidden => ServiceResult<ResultadoAplicarBorradorResponse>.Forbidden(resultadoDetalle.Error),
                            ServiceResultStatus.Conflict => ServiceResult<ResultadoAplicarBorradorResponse>.Conflict(
                                resultadoDetalle.Error ?? "Conflicto al aplicar el concepto a la orden."),
                            _ => ServiceResult<ResultadoAplicarBorradorResponse>.Invalid(
                                $"No se pudo aplicar '{itemBorrador.Descripcion}': {resultadoDetalle.Error}")
                        };
                    }

                    itemBorrador.EstadoAplicacion = EstadoAplicacionItemBorrador.AplicadoAOrden;
                    itemBorrador.DetalleServicioGeneradoId = resultadoDetalle.Data!.Id;
                    itemBorrador.AplicadoPorId = usuarioId;
                    itemBorrador.FechaAplicacion = ahora;
                    itemBorrador.ModificadoPorId = usuarioId;
                    itemBorrador.FechaModificacion = ahora;

                    detallesGenerados.Add(resultadoDetalle.Data);
                }

                var pendientesRestantes = borrador.Items.Count(i => i.Activo && i.EstadoAplicacion == EstadoAplicacionItemBorrador.Pendiente);
                var detalleAplicacion = new
                {
                    BorradorId = borrador.Id,
                    borrador.NumeroSecuencia,
                    CantidadAplicadosAhora = detallesGenerados.Count,
                    CantidadPendientesRestantes = pendientesRestantes,
                    Observaciones = NormalizarTexto(request.Observaciones, 500),
                    Conceptos = request.Items.Zip(detallesGenerados, (req, det) => new
                    {
                        req.ItemBorradorId,
                        DetalleServicioId = det.Id,
                        det.Descripcion,
                        det.Cantidad,
                        det.Total
                    })
                };

                _context.HistorialBorradoresTrabajoOrden.Add(new HistorialBorradorTrabajoOrden
                {
                    Id = Guid.NewGuid(),
                    BorradorTrabajoOrdenId = borrador.Id,
                    Accion = "AplicadoAOrden",
                    EstadoAnterior = borrador.Estado,
                    EstadoNuevo = borrador.Estado,
                    UsuarioId = usuarioId,
                    Fecha = ahora,
                    Observaciones = string.IsNullOrWhiteSpace(request.Observaciones)
                        ? $"Se pasaron a limpio {detallesGenerados.Count} concepto(s) a la OS ({pendientesRestantes} pendiente(s))."
                        : request.Observaciones.Trim(),
                    DetalleJson = JsonSerializer.Serialize(detalleAplicacion),
                    FechaCreacion = ahora,
                    CreadoPorId = usuarioId,
                    Activo = true
                });

                _auditoriaService.EncolarEventoEnTransaccion(
                    usuarioId,
                    "AplicarBorradorAOrden",
                    "OrdenServicio",
                    borrador.OrdenServicioId.ToString(),
                    detalleAplicacion,
                    ahora);

                await _context.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                var actualizado = await ObtenerPorIdAsync(borrador.Id, soloAutorId: null, ct);
                return ServiceResult<ResultadoAplicarBorradorResponse>.Success(
                    new ResultadoAplicarBorradorResponse(
                        actualizado.Data!,
                        detallesGenerados,
                        detallesGenerados.Count,
                        pendientesRestantes));
            }
            catch
            {
                await transaction.RollbackAsync(ct);
                throw;
            }
        }
        finally
        {
            for (var i = candadosAdquiridos.Count - 1; i >= 0; i--)
            {
                candadosAdquiridos[i].Release();
            }
        }
    }

    public async Task<ServiceResult<BorradorTrabajoDetalleResponse>> MarcarPrecioRevisadoAsync(
        Guid borradorId,
        Guid itemId,
        MarcarPrecioRevisadoItemRequest request,
        Guid usuarioId,
        CancellationToken ct = default)
    {
        var borrador = await _context.BorradoresTrabajoOrden
            .Include(b => b.Items.Where(i => i.Activo))
            .FirstOrDefaultAsync(b => b.Id == borradorId && b.Activo, ct);

        if (borrador is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Borrador técnico no encontrado.");
        }

        var item = borrador.Items.FirstOrDefault(i => i.Id == itemId && i.Activo);
        if (item is null)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.NotFound("Concepto del borrador no encontrado.");
        }

        if (!item.RequiereRevisionPrecio)
        {
            return ServiceResult<BorradorTrabajoDetalleResponse>.Invalid(
                "Este concepto no tiene marcada una alerta de revisión de precio.");
        }

        var ahora = DateTime.UtcNow;
        var observacion = NormalizarTexto(request.Observacion, 500);
        item.PrecioRevisado = true;
        item.PrecioRevisadoPorId = usuarioId;
        item.FechaPrecioRevisado = ahora;
        item.ObservacionRevisionPrecio = observacion;
        item.ModificadoPorId = usuarioId;
        item.FechaModificacion = ahora;

        _context.HistorialBorradoresTrabajoOrden.Add(new HistorialBorradorTrabajoOrden
        {
            Id = Guid.NewGuid(),
            BorradorTrabajoOrdenId = borrador.Id,
            Accion = "PrecioRevisado",
            EstadoAnterior = borrador.Estado,
            EstadoNuevo = borrador.Estado,
            UsuarioId = usuarioId,
            Fecha = ahora,
            Observaciones = string.IsNullOrWhiteSpace(observacion)
                ? $"Alerta de precio revisada para '{item.Descripcion}'."
                : $"Precio revisado ({item.Descripcion}): {observacion}",
            FechaCreacion = ahora,
            CreadoPorId = usuarioId,
            Activo = true
        });

        _auditoriaService.EncolarEventoEnTransaccion(
            usuarioId,
            "BorradorPrecioRevisado",
            "OrdenServicio",
            borrador.OrdenServicioId.ToString(),
            new
            {
                BorradorId = borrador.Id,
                ItemId = item.Id,
                item.Descripcion,
                item.ProductoId,
                item.ServicioId,
                item.PrecioActualReferencia,
                item.PrecioSugerido,
                Observacion = observacion
            },
            ahora);

        await _context.SaveChangesAsync(ct);

        return await ObtenerPorIdAsync(borrador.Id, soloAutorId: null, ct);
    }

    // -------------------------------------------------------------------------
    // Helpers privados
    // -------------------------------------------------------------------------

    private IQueryable<BorradorTrabajoOrden> QueryDetalle() =>
        _context.BorradoresTrabajoOrden
            .AsNoTracking()
            .Include(b => b.OrdenServicio)
                .ThenInclude(o => o.Cliente)
            .Include(b => b.OrdenServicio)
                .ThenInclude(o => o.Vehiculo)
            .Include(b => b.OrdenServicio)
                .ThenInclude(o => o.Ventas.Where(v => v.Activo))
            .Include(b => b.TecnicoAutor)
            .Include(b => b.UsuarioRevisor)
            .Include(b => b.Items.Where(i => i.Activo))
                .ThenInclude(i => i.Producto)
            .Include(b => b.Items.Where(i => i.Activo))
                .ThenInclude(i => i.Servicio)
            .Include(b => b.Items.Where(i => i.Activo))
                .ThenInclude(i => i.PrecioRevisadoPor)
            .Include(b => b.Items.Where(i => i.Activo))
                .ThenInclude(i => i.AplicadoPor)
            .Include(b => b.Historial.Where(h => h.Activo))
                .ThenInclude(h => h.Usuario);

    private async Task<(List<ItemBorradorTrabajoOrden> Items, string? Error)> ConstruirItemsAsync(
        List<ItemBorradorTrabajoRequest> solicitudes,
        Guid usuarioId,
        ParametrosPrecio parametros,
        CancellationToken ct)
    {
        var items = new List<ItemBorradorTrabajoOrden>();
        if (solicitudes.Count == 0)
        {
            return (items, null);
        }

        var productoIds = solicitudes
            .Where(s => s.ProductoId.HasValue)
            .Select(s => s.ProductoId!.Value)
            .Distinct()
            .ToList();

        var productos = productoIds.Count == 0
            ? new Dictionary<Guid, Producto>()
            : await _context.Productos
                .AsNoTracking()
                .Where(p => productoIds.Contains(p.Id) && p.Activo)
                .ToDictionaryAsync(p => p.Id, ct);

        var servicioIds = solicitudes
            .Where(s => s.ServicioId.HasValue)
            .Select(s => s.ServicioId!.Value)
            .Distinct()
            .ToList();

        var servicios = servicioIds.Count == 0
            ? new Dictionary<Guid, Servicio>()
            : await _context.Servicios
                .AsNoTracking()
                .Where(s => servicioIds.Contains(s.Id) && s.Activo)
                .ToDictionaryAsync(s => s.Id, ct);

        var ahora = DateTime.UtcNow;
        var orden = 1;

        foreach (var req in solicitudes)
        {
            if (!Enum.IsDefined(req.TipoConcepto))
            {
                return ([], $"El concepto #{orden} tiene un tipo no válido.");
            }

            if (req.Cantidad <= 0 || req.Cantidad > 100_000m)
            {
                return ([], $"La cantidad del concepto #{orden} debe ser mayor a 0.");
            }

            if (req.PrecioActualReferencia.HasValue && req.PrecioActualReferencia.Value < 0)
            {
                return ([], $"El precio actual de referencia del concepto #{orden} no puede ser negativo.");
            }

            if (req.PrecioSugerido.HasValue && req.PrecioSugerido.Value < 0)
            {
                return ([], $"El precio sugerido del concepto #{orden} no puede ser negativo.");
            }

            Producto? producto = null;
            if (req.ProductoId.HasValue)
            {
                if (!productos.TryGetValue(req.ProductoId.Value, out producto))
                {
                    return ([], $"El producto seleccionado en el concepto #{orden} no existe o está inactivo.");
                }
                if (producto.Tipo == TipoProducto.Vehiculo)
                {
                    return ([], $"El producto '{producto.Nombre}' es una moto y no puede registrarse como concepto de taller.");
                }
            }

            Servicio? servicio = null;
            if (req.ServicioId.HasValue)
            {
                if (!servicios.TryGetValue(req.ServicioId.Value, out servicio))
                {
                    return ([], $"El servicio seleccionado en el concepto #{orden} no existe o está inactivo.");
                }
            }

            var descripcion = !string.IsNullOrWhiteSpace(req.Descripcion)
                ? req.Descripcion.Trim()
                : producto?.Nombre ?? servicio?.Nombre ?? string.Empty;

            if (string.IsNullOrWhiteSpace(descripcion))
            {
                return ([], $"La descripción es obligatoria en el concepto #{orden}.");
            }

            if (descripcion.Length > 300)
            {
                descripcion = descripcion[..300];
            }

            var unidad = !string.IsNullOrWhiteSpace(req.UnidadMedida)
                ? req.UnidadMedida.Trim()
                : !string.IsNullOrWhiteSpace(producto?.Unidad)
                    ? producto.Unidad.Trim()
                    : "UND";
            if (unidad.Length > 30) unidad = unidad[..30];

            var requiereRevision = req.RequiereRevisionPrecio || req.PrecioSugerido.HasValue;
            var motivoPrecio = NormalizarTexto(req.MotivoRevisionPrecio, 500);
            if (requiereRevision && string.IsNullOrWhiteSpace(motivoPrecio))
            {
                return ([], $"Debe indicar el motivo de revisión de precio en '{descripcion}'.");
            }

            decimal? precioActualRef = req.PrecioActualReferencia;
            if (!precioActualRef.HasValue && producto is not null)
            {
                precioActualRef = PrecioLista.Calcular(producto, parametros.TipoCambio, parametros.PorcentajeIgv)?.Referencia;
            }
            else if (!precioActualRef.HasValue && servicio is not null)
            {
                precioActualRef = servicio.PrecioSugerido;
            }

            items.Add(new ItemBorradorTrabajoOrden
            {
                Id = Guid.NewGuid(),
                Orden = orden++,
                TipoConcepto = req.TipoConcepto,
                ProductoId = producto?.Id,
                ServicioId = servicio?.Id,
                Descripcion = descripcion,
                Cantidad = decimal.Round(req.Cantidad, 3, MidpointRounding.AwayFromZero),
                UnidadMedida = unidad,
                Observaciones = NormalizarTexto(req.Observaciones, 500),
                RequiereRevisionPrecio = requiereRevision,
                PrecioActualReferencia = precioActualRef.HasValue ? decimal.Round(precioActualRef.Value, 2, MidpointRounding.AwayFromZero) : null,
                PrecioSugerido = req.PrecioSugerido.HasValue ? decimal.Round(req.PrecioSugerido.Value, 2, MidpointRounding.AwayFromZero) : null,
                MotivoRevisionPrecio = requiereRevision ? motivoPrecio : null,
                EstadoAplicacion = EstadoAplicacionItemBorrador.Pendiente,
                FechaCreacion = ahora,
                CreadoPorId = usuarioId,
                Activo = true
            });
        }

        return (items, null);
    }

    private static BorradorTrabajoResumenResponse MapToResumen(BorradorTrabajoOrden b)
    {
        var itemsActivos = b.Items.Where(i => i.Activo).ToList();
        return new BorradorTrabajoResumenResponse(
            Id: b.Id,
            OrdenServicioId: b.OrdenServicioId,
            NumeroOrden: b.OrdenServicio?.NumeroOrden,
            EstadoOrden: b.OrdenServicio?.Estado ?? EstadoOrdenServicio.Abierta,
            EstadoOrdenNombre: (b.OrdenServicio?.Estado ?? EstadoOrdenServicio.Abierta).ToString(),
            ClienteNombre: b.OrdenServicio?.Cliente?.NombreCompleto ?? string.Empty,
            VehiculoResumen: FormatearVehiculo(b.OrdenServicio?.Vehiculo),
            TecnicoAutorId: b.TecnicoAutorId,
            TecnicoAutorNombre: b.TecnicoAutor?.NombreCompleto ?? string.Empty,
            NumeroSecuencia: b.NumeroSecuencia,
            Titulo: b.Titulo,
            ObservacionesTecnicas: b.ObservacionesTecnicas,
            Estado: b.Estado,
            EstadoNombre: NombreEstado(b.Estado),
            FechaCreacion: b.FechaCreacion,
            FechaModificacion: b.FechaModificacion,
            FechaEnvioRevision: b.FechaEnvioRevision,
            FechaRevision: b.FechaRevision,
            UsuarioRevisorId: b.UsuarioRevisorId,
            UsuarioRevisorNombre: b.UsuarioRevisor?.NombreCompleto,
            MotivoRevision: b.MotivoRevision,
            TotalItems: itemsActivos.Count,
            ItemsConAlertaPrecio: itemsActivos.Count(i => i.RequiereRevisionPrecio),
            ItemsPrecioPendienteRevision: itemsActivos.Count(i => i.RequiereRevisionPrecio && !i.PrecioRevisado),
            ItemsAplicados: itemsActivos.Count(i => i.EstadoAplicacion == EstadoAplicacionItemBorrador.AplicadoAOrden),
            ItemsPendientesAplicar: itemsActivos.Count(i => i.EstadoAplicacion == EstadoAplicacionItemBorrador.Pendiente),
            OrdenLiquidada: b.OrdenServicio?.Ventas?.Any(v => v.Activo && v.Estado != EstadoVenta.Anulada) ?? false);
    }

    private static BorradorTrabajoDetalleResponse MapToDetalle(BorradorTrabajoOrden b, ParametrosPrecio parametros)
    {
        var resumen = MapToResumen(b);
        var items = b.Items
            .Where(i => i.Activo)
            .OrderBy(i => i.Orden)
            .ThenBy(i => i.FechaCreacion)
            .Select(i => new ItemBorradorTrabajoResponse(
                Id: i.Id,
                Orden: i.Orden,
                TipoConcepto: i.TipoConcepto,
                TipoConceptoNombre: NombreTipoConcepto(i.TipoConcepto),
                ProductoId: i.ProductoId,
                ProductoCodigo: i.Producto?.Codigo,
                ProductoNombre: i.Producto?.Nombre,
                ProductoStockActual: i.Producto?.StockActual,
                ProductoPrecioListaSoles: i.Producto is not null
                    ? PrecioLista.Calcular(i.Producto, parametros.TipoCambio, parametros.PorcentajeIgv)?.Referencia
                    : null,
                ProductoPrecioIncluyeIgv: i.Producto?.PrecioIncluyeIgv,
                ServicioId: i.ServicioId,
                ServicioNombre: i.Servicio?.Nombre,
                ServicioPrecioSugerido: i.Servicio?.PrecioSugerido,
                ServicioPrecioIncluyeIgv: i.Servicio?.PrecioIncluyeIgv,
                ServicioTipoAfectacionIgv: i.Servicio?.TipoAfectacionIgv,
                Descripcion: i.Descripcion,
                Cantidad: i.Cantidad,
                UnidadMedida: i.UnidadMedida,
                Observaciones: i.Observaciones,
                RequiereRevisionPrecio: i.RequiereRevisionPrecio,
                PrecioActualReferencia: i.PrecioActualReferencia,
                PrecioSugerido: i.PrecioSugerido,
                MotivoRevisionPrecio: i.MotivoRevisionPrecio,
                PrecioRevisado: i.PrecioRevisado,
                PrecioRevisadoPorId: i.PrecioRevisadoPorId,
                PrecioRevisadoPorNombre: i.PrecioRevisadoPor?.NombreCompleto,
                FechaPrecioRevisado: i.FechaPrecioRevisado,
                ObservacionRevisionPrecio: i.ObservacionRevisionPrecio,
                EstadoAplicacion: i.EstadoAplicacion,
                EstadoAplicacionNombre: NombreEstadoAplicacion(i.EstadoAplicacion),
                DetalleServicioGeneradoId: i.DetalleServicioGeneradoId,
                AplicadoPorId: i.AplicadoPorId,
                AplicadoPorNombre: i.AplicadoPor?.NombreCompleto,
                FechaAplicacion: i.FechaAplicacion))
            .ToList();

        var historial = b.Historial
            .Where(h => h.Activo)
            .OrderBy(h => h.Fecha)
            .Select(h => new HistorialBorradorTrabajoResponse(
                Id: h.Id,
                Accion: h.Accion,
                EstadoAnterior: h.EstadoAnterior,
                EstadoAnteriorNombre: h.EstadoAnterior.HasValue ? NombreEstado(h.EstadoAnterior.Value) : null,
                EstadoNuevo: h.EstadoNuevo,
                EstadoNuevoNombre: NombreEstado(h.EstadoNuevo),
                UsuarioId: h.UsuarioId,
                UsuarioNombre: h.Usuario?.NombreCompleto,
                Fecha: h.Fecha,
                Observaciones: h.Observaciones))
            .ToList();

        return new BorradorTrabajoDetalleResponse(
            resumen.Id,
            resumen.OrdenServicioId,
            resumen.NumeroOrden,
            resumen.EstadoOrden,
            resumen.EstadoOrdenNombre,
            resumen.ClienteNombre,
            resumen.VehiculoResumen,
            resumen.TecnicoAutorId,
            resumen.TecnicoAutorNombre,
            resumen.NumeroSecuencia,
            resumen.Titulo,
            resumen.ObservacionesTecnicas,
            resumen.Estado,
            resumen.EstadoNombre,
            resumen.FechaCreacion,
            resumen.FechaModificacion,
            resumen.FechaEnvioRevision,
            resumen.FechaRevision,
            resumen.UsuarioRevisorId,
            resumen.UsuarioRevisorNombre,
            resumen.MotivoRevision,
            resumen.TotalItems,
            resumen.ItemsConAlertaPrecio,
            resumen.ItemsPrecioPendienteRevision,
            resumen.ItemsAplicados,
            resumen.ItemsPendientesAplicar,
            items,
            historial,
            resumen.OrdenLiquidada);
    }

    private static string FormatearVehiculo(Vehiculo? v)
    {
        if (v is null) return string.Empty;
        var baseTexto = $"{v.Marca} {v.Modelo}".Trim();
        var identificador = !string.IsNullOrWhiteSpace(v.Placa) ? v.Placa : v.NumeroSerieVIN;
        return string.IsNullOrWhiteSpace(identificador) ? baseTexto : $"{baseTexto} · {identificador}";
    }

    private static string? NormalizarTexto(string? texto, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var limpio = texto.Trim();
        return limpio.Length <= maxLength ? limpio : limpio[..maxLength];
    }

    private static string NombreEstado(EstadoBorradorTrabajo estado) => estado switch
    {
        EstadoBorradorTrabajo.Borrador => "Borrador",
        EstadoBorradorTrabajo.EnviadoRevision => "Enviado a revisión",
        EstadoBorradorTrabajo.Observado => "Observado",
        EstadoBorradorTrabajo.Aprobado => "Aprobado",
        EstadoBorradorTrabajo.Rechazado => "Rechazado",
        _ => estado.ToString()
    };

    private static string NombreTipoConcepto(TipoConceptoBorrador tipo) => tipo switch
    {
        TipoConceptoBorrador.Repuesto => "Repuesto",
        TipoConceptoBorrador.MaterialConsumible => "Material / consumible",
        TipoConceptoBorrador.TrabajoRealizado => "Trabajo realizado",
        TipoConceptoBorrador.ServicioCatalogo => "Servicio de catálogo",
        TipoConceptoBorrador.OtroGasto => "Otro gasto",
        _ => tipo.ToString()
    };

    private static string NombreEstadoAplicacion(EstadoAplicacionItemBorrador estado) => estado switch
    {
        EstadoAplicacionItemBorrador.Pendiente => "Pendiente",
        EstadoAplicacionItemBorrador.AplicadoAOrden => "Aplicado a OS",
        EstadoAplicacionItemBorrador.Omitido => "Omitido",
        _ => estado.ToString()
    };
}

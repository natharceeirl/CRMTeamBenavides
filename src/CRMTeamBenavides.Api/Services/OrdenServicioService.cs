using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Api.Features.Vehiculos;
using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Services.Notificaciones;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CRMTeamBenavides.Api.Services;

public class OrdenServicioService : IOrdenServicioService
{
    private readonly ApplicationDbContext _context;
    private readonly UserManager<Usuario> _userManager;
    private readonly IConfiguracionService _configuracionService;
    private readonly IAuditoriaService _auditoriaService;

    public OrdenServicioService(
        ApplicationDbContext context,
        UserManager<Usuario> userManager,
        IConfiguracionService configuracionService,
        IAuditoriaService auditoriaService)
    {
        _context = context;
        _userManager = userManager;
        _configuracionService = configuracionService;
        _auditoriaService = auditoriaService;
    }

    /// <summary>
    /// Genera un número de respaldo únicamente cuando el usuario no indica un número manual.
    /// Si el valor de la secuencia coincide con un número ya ingresado manualmente, avanza al siguiente libre.
    /// </summary>
    private async Task<string> GenerarNumeroOrdenAsync()
    {
        if (!_context.Database.IsRelational())
        {
            long siguiente = 1;
            while (true)
            {
                var candidato = $"OS-{siguiente:D6}";
                if (!await ExisteNumeroOrdenAsync(candidato))
                {
                    return candidato;
                }
                siguiente++;
            }
        }

        while (true)
        {
            var seqVal = await _context.Database
                .SqlQueryRaw<long>("SELECT nextval('\"OrdenServicioNumeroSeq\"') AS \"Value\"")
                .SingleAsync();
            var candidato = $"OS-{seqVal:D6}";
            if (!await ExisteNumeroOrdenAsync(candidato))
            {
                return candidato;
            }
        }
    }

    private Task<bool> ExisteNumeroOrdenAsync(string numeroOrden, Guid? excluirOrdenId = null)
    {
        var numeroLower = numeroOrden.ToLowerInvariant();
        return _context.OrdenesServicio
            .AsNoTracking()
            .AnyAsync(o =>
                (!excluirOrdenId.HasValue || o.Id != excluirOrdenId.Value) &&
                o.NumeroOrden != null &&
                o.NumeroOrden.ToLower() == numeroLower);
    }

    public async Task<List<OrdenServicioResponse>> GetAllAsync(
        Guid? vehiculoId = null,
        EstadoOrdenServicio? estado = null,
        Guid? clienteId = null,
        Guid? soloTecnicoId = null,
        Guid? soloClienteId = null,
        string? busqueda = null,
        DateTime? fechaDesde = null,
        DateTime? fechaHasta = null,
        Guid? tecnicoId = null,
        string? ordenarPor = null,
        string? direccion = null)
    {
        var query = _context.OrdenesServicio
            .Include(o => o.Vehiculo)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Ventas)
                .ThenInclude(v => v.Comprobante)
            .Include(o => o.Pagos.Where(p => p.Activo))
            .Where(o => o.Activo);

        // Aislamiento RBAC de Técnico
        if (soloTecnicoId.HasValue)
        {
            query = query.Where(o => o.TecnicoAsignadoId == soloTecnicoId.Value);
        }

        // Aislamiento RBAC de Cliente
        if (soloClienteId.HasValue)
        {
            query = query.Where(o => o.ClienteId == soloClienteId.Value || o.Vehiculo.ClienteId == soloClienteId.Value);
        }
        else if (clienteId.HasValue)
        {
            query = query.Where(o => o.ClienteId == clienteId.Value || o.Vehiculo.ClienteId == clienteId.Value);
        }

        if (vehiculoId.HasValue)
        {
            query = query.Where(o => o.VehiculoId == vehiculoId.Value);
        }

        if (estado.HasValue)
        {
            query = query.Where(o => o.Estado == estado.Value);
        }

        if (tecnicoId.HasValue && !soloTecnicoId.HasValue)
        {
            query = query.Where(o => o.TecnicoAsignadoId == tecnicoId.Value);
        }

        if (fechaDesde.HasValue)
        {
            var desdeUtc = fechaDesde.Value.TimeOfDay == TimeSpan.Zero && fechaDesde.Value.Kind == DateTimeKind.Unspecified
                ? HoraPeru.InicioDelDiaUtc(fechaDesde.Value)
                : NormalizarUtc(fechaDesde.Value);
            query = query.Where(o => (o.FechaIngreso.Year > 1900 ? o.FechaIngreso : o.FechaApertura) >= desdeUtc);
        }

        if (fechaHasta.HasValue)
        {
            if (fechaHasta.Value.TimeOfDay == TimeSpan.Zero && fechaHasta.Value.Kind == DateTimeKind.Unspecified)
            {
                var hastaExclusivoUtc = HoraPeru.InicioDelDiaUtc(fechaHasta.Value.Date.AddDays(1));
                query = query.Where(o => (o.FechaIngreso.Year > 1900 ? o.FechaIngreso : o.FechaApertura) < hastaExclusivoUtc);
            }
            else
            {
                var hastaUtc = NormalizarUtc(fechaHasta.Value);
                query = query.Where(o => (o.FechaIngreso.Year > 1900 ? o.FechaIngreso : o.FechaApertura) <= hastaUtc);
            }
        }

        // Búsqueda amplia por: número OS, placa, VIN/serie, marca, modelo, color, cliente, documento, técnico, falla, diagnóstico
        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var term = busqueda.Trim().ToLower();
            query = query.Where(o =>
                (o.NumeroOrden != null && o.NumeroOrden.ToLower().Contains(term)) ||
                (o.Vehiculo.Placa != null && o.Vehiculo.Placa.ToLower().Contains(term)) ||
                (o.Vehiculo.NumeroSerieVIN != null && o.Vehiculo.NumeroSerieVIN.ToLower().Contains(term)) ||
                o.Vehiculo.Marca.ToLower().Contains(term) ||
                o.Vehiculo.Modelo.ToLower().Contains(term) ||
                (o.Vehiculo.Color != null && o.Vehiculo.Color.ToLower().Contains(term)) ||
                o.Cliente.NombreCompleto.ToLower().Contains(term) ||
                (o.Cliente.RazonSocial != null && o.Cliente.RazonSocial.ToLower().Contains(term)) ||
                (o.Cliente.DocumentoIdentidad != null && o.Cliente.DocumentoIdentidad.ToLower().Contains(term)) ||
                (o.TecnicoAsignado != null && o.TecnicoAsignado.NombreCompleto.ToLower().Contains(term)) ||
                (o.MotivoFalla != null && o.MotivoFalla.ToLower().Contains(term)) ||
                (o.Diagnostico != null && o.Diagnostico.ToLower().Contains(term)));
        }

        var lista = await query.ToListAsync();

        var campo = ordenarPor?.Trim().ToLowerInvariant();
        var descendente = !string.Equals(direccion?.Trim(), "asc", StringComparison.OrdinalIgnoreCase);

        var ordenada = campo switch
        {
            "fechaingreso" or "ingreso" => descendente
                ? lista.OrderByDescending(IngresoDeOrden).ThenByDescending(o => o.FechaCreacion).ToList()
                : lista.OrderBy(IngresoDeOrden).ThenBy(o => o.FechaCreacion).ToList(),
            "fechaestimadaentrega" or "entrega" => descendente
                ? lista.OrderBy(o => o.FechaEstimadaEntrega is null)
                    .ThenByDescending(o => o.FechaEstimadaEntrega)
                    .ThenByDescending(IngresoDeOrden)
                    .ToList()
                : lista.OrderBy(o => o.FechaEstimadaEntrega is null)
                    .ThenBy(o => o.FechaEstimadaEntrega)
                    .ThenByDescending(IngresoDeOrden)
                    .ToList(),
            _ => NumeroOrdenHelper.OrdenarPorNumero(
                lista,
                o => o.NumeroOrden,
                IngresoDeOrden,
                descendente)
        };

        return ordenada.Select(o => MapToResponse(o, ocultarFinanciero: soloTecnicoId.HasValue)).ToList();
    }

    public async Task<ServiceResult<OrdenServicioDetalleResponse>> GetByIdAsync(
        Guid id,
        Guid? soloTecnicoId = null,
        Guid? soloClienteId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(o => o.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Servicio)
            .Include(o => o.HistorialEstados.Where(h => h.Activo))
                .ThenInclude(h => h.Usuario)
            .Include(o => o.Ventas.Where(v => v.Activo))
                .ThenInclude(v => v.Comprobante)
            .Include(o => o.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.MetodoPago)
            .Include(o => o.Pagos.Where(p => p.Activo))
                .ThenInclude(p => p.Usuario)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioDetalleResponse>.NotFound();
        }

        if (soloTecnicoId.HasValue && orden.TecnicoAsignadoId != soloTecnicoId.Value)
        {
            return ServiceResult<OrdenServicioDetalleResponse>.NotFound();
        }

        var clienteAsociadoId = orden.ClienteId != Guid.Empty ? orden.ClienteId : orden.Vehiculo.ClienteId;
        if (soloClienteId.HasValue && clienteAsociadoId != soloClienteId.Value)
        {
            return ServiceResult<OrdenServicioDetalleResponse>.NotFound();
        }

        return ServiceResult<OrdenServicioDetalleResponse>.Success(
            MapToDetalleResponse(orden, ocultarFinanciero: soloTecnicoId.HasValue));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> CreateAperturaAsync(
        AperturaOrdenServicioRequest request,
        Guid? usuarioId = null)
    {
        // 1. Qué unidad ingresa: una registrada o una nueva con su cliente, nunca las dos.
        var conUnidadNueva = request.UnidadNueva is not null;
        if (!conUnidadNueva && request.VehiculoId is null)
            return ServiceResult<OrdenServicioResponse>.Invalid("Elige la unidad que ingresa o registra una nueva.");
        if (conUnidadNueva && request.VehiculoId is not null)
            return ServiceResult<OrdenServicioResponse>.Invalid("Elige una unidad registrada o registra una nueva, no las dos.");
        if (!conUnidadNueva && (request.ClienteId is not null || request.ClienteNuevo is not null))
            return ServiceResult<OrdenServicioResponse>.Invalid("Con una unidad registrada no se indica cliente: la orden toma el de la unidad.");
        if (conUnidadNueva && (request.ClienteId is null) == (request.ClienteNuevo is null))
            return ServiceResult<OrdenServicioResponse>.Invalid("La unidad nueva necesita su cliente: uno registrado o uno nuevo.");

        // 2. Todo se valida antes de escribir: si algo falla, no queda nada a medias.
        Usuario? tecnico = null;
        if (request.TecnicoAsignadoId.HasValue)
        {
            tecnico = await _userManager.Users
                .FirstOrDefaultAsync(u => u.Id == request.TecnicoAsignadoId.Value && u.Activo);

            if (tecnico is null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid("El técnico asignado no existe o está inactivo.");
            }

            // La misma regla que al reasignar: solo se asigna a quien tiene el rol Técnico.
            var esTecnico = await _context.UsuarioRoles
                .Where(ur => ur.UsuarioId == tecnico.Id && ur.Rol.Activo)
                .AnyAsync(ur => ur.Rol.Nombre == RolesDefinidos.Tecnico);
            if (!esTecnico)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid($"{tecnico.NombreCompleto} no tiene el rol Técnico: no se le puede asignar la orden.");
            }
        }

        var tiposAtencion = TiposAtencionOrden.Pedidos(request.TiposAtencion, request.TipoAtencion);
        var errorTipos = TiposAtencionOrden.Validar(tiposAtencion);
        if (errorTipos is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(errorTipos);
        }

        // En creación, un número omitido o en blanco delega a la generación automática disponible.
        var numeroSolicitado = string.IsNullOrWhiteSpace(request.NumeroOrden) ? null : request.NumeroOrden;
        var (numeroOrdenManual, errorNumero) = NumeroOrdenHelper.NormalizarYValidar(numeroSolicitado);
        if (errorNumero is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(errorNumero);
        }

        if (numeroOrdenManual is not null && await ExisteNumeroOrdenAsync(numeroOrdenManual))
        {
            return ServiceResult<OrdenServicioResponse>.Conflict(
                $"Ya existe una orden de servicio con el número '{numeroOrdenManual}'.");
        }

        var ahora = DateTime.UtcNow;
        var fechaIngreso = request.FechaIngreso.HasValue
            ? NormalizarUtc(request.FechaIngreso.Value)
            : ahora;

        var motivoIngreso = MotivoFechaIngresoInvalida(fechaIngreso, ahora);
        if (motivoIngreso is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(motivoIngreso);
        }

        var fechaEstimadaEntrega = request.FechaEstimadaEntrega.HasValue
            ? NormalizarUtc(request.FechaEstimadaEntrega.Value)
            : (DateTime?)null;

        var motivoEntrega = MotivoEntregaInvalida(fechaEstimadaEntrega, fechaIngreso);
        if (motivoEntrega is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(motivoEntrega);
        }

        Cliente? clienteNuevo = null;
        Cliente? clienteDeUnidadNueva = null;
        Vehiculo? vehiculoNuevo = null;

        if (conUnidadNueva)
        {
            if (request.ClienteNuevo is not null)
            {
                var (cliente, errorCliente) = await PrepararClienteNuevoAsync(request.ClienteNuevo);
                if (errorCliente is not null) return errorCliente;
                clienteNuevo = cliente;
                clienteDeUnidadNueva = cliente;
            }
            else
            {
                clienteDeUnidadNueva = await _context.Clientes
                    .FirstOrDefaultAsync(c => c.Id == request.ClienteId!.Value);
                if (clienteDeUnidadNueva is null)
                    return ServiceResult<OrdenServicioResponse>.Invalid("El cliente indicado no existe.");
                if (!clienteDeUnidadNueva.Activo)
                    return ServiceResult<OrdenServicioResponse>.Invalid("El cliente está dado de baja: reactívalo antes de registrarle una unidad.");
            }

            var (vehiculo, errorUnidad) = await PrepararUnidadNuevaAsync(request, clienteDeUnidadNueva!);
            if (errorUnidad is not null) return errorUnidad;
            vehiculoNuevo = vehiculo;
        }

        // 3. Una sola transacción: cliente nuevo, unidad nueva y orden se guardan juntos o nada.
        OrdenServicio orden;
        Vehiculo vehiculoOrden;
        await using var transaccion = await _context.Database.BeginTransactionAsync();
        try
        {
            if (vehiculoNuevo is not null)
            {
                if (clienteNuevo is not null) _context.Clientes.Add(clienteNuevo);
                _context.Vehiculos.Add(vehiculoNuevo);
                vehiculoNuevo.Cliente = clienteDeUnidadNueva!;
                vehiculoOrden = vehiculoNuevo;
            }
            else
            {
                // La unidad se bloquea: dos recepciones a la vez no le abren dos órdenes.
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Vehiculos\" WHERE \"Id\" = {request.VehiculoId!.Value} FOR UPDATE");
                }

                var vehiculo = await _context.Vehiculos
                    .Include(v => v.Cliente)
                    .FirstOrDefaultAsync(v => v.Id == request.VehiculoId!.Value && v.Activo);

                if (vehiculo is null)
                {
                    await transaccion.RollbackAsync();
                    return ServiceResult<OrdenServicioResponse>.Invalid("El vehículo indicado no existe o está inactivo.");
                }

                // Dar de baja a un cliente no da de baja sus unidades: se revisa aquí.
                if (!vehiculo.Cliente.Activo)
                {
                    await transaccion.RollbackAsync();
                    return ServiceResult<OrdenServicioResponse>.Invalid(
                        $"El cliente de esta unidad ({vehiculo.Cliente.NombreCompleto}) está dado de baja: reactívalo antes de abrir la orden.");
                }

                // Una unidad tiene una sola orden abierta: lo que no está entregado ni cancelado.
                var abierta = await _context.OrdenesServicio
                    .AsNoTracking()
                    .Where(o => o.VehiculoId == vehiculo.Id
                        && o.Activo
                        && o.Estado != EstadoOrdenServicio.Entregada
                        && o.Estado != EstadoOrdenServicio.Cancelada)
                    .OrderByDescending(o => o.FechaApertura)
                    .Select(o => new { o.NumeroOrden, o.Estado })
                    .FirstOrDefaultAsync();
                if (abierta is not null)
                {
                    await transaccion.RollbackAsync();
                    return ServiceResult<OrdenServicioResponse>.Conflict(
                        $"La unidad ya tiene abierta la orden {abierta.NumeroOrden} ({NombreEstado(abierta.Estado)}). Entrégala o cancélala antes de abrir otra.");
                }

                // Un medidor no retrocede: la lectura nueva no puede ser menor que la de
                // la unidad ni que la de sus órdenes anteriores.
                var lecturaNueva = LecturaSegunMedidor(
                    vehiculo.TipoMedidor, request.KilometrajeIngreso, request.HorasUsoIngreso, request.LecturaMedidorIngreso);
                if (lecturaNueva.HasValue)
                {
                    var ultimaDeOrdenes = await UltimaLecturaDeOrdenesAsync(vehiculo.Id, vehiculo.TipoMedidor);
                    var ultimaRegistrada = new[] { LecturaActualDeUnidad(vehiculo), ultimaDeOrdenes }.Max();
                    var motivoLectura = MotivoLecturaMenor(
                        lecturaNueva.Value, ultimaRegistrada, vehiculo.TipoMedidor, "la última registrada para la unidad");
                    if (motivoLectura is not null)
                    {
                        await transaccion.RollbackAsync();
                        return ServiceResult<OrdenServicioResponse>.Invalid(motivoLectura);
                    }

                    AvanzarLecturaDeUnidad(vehiculo, lecturaNueva.Value);
                }

                vehiculoOrden = vehiculo;
            }

            var lecturaIngreso = LecturaSegunMedidor(
                vehiculoOrden.TipoMedidor, request.KilometrajeIngreso, request.HorasUsoIngreso, request.LecturaMedidorIngreso);
            var numeroOrden = numeroOrdenManual ?? await GenerarNumeroOrdenAsync();

            orden = new OrdenServicio
            {
                VehiculoId             = vehiculoOrden.Id,
                ClienteId              = vehiculoOrden.ClienteId,
                TecnicoAsignadoId      = request.TecnicoAsignadoId,
                NumeroOrden            = numeroOrden,
                Observaciones          = request.Observaciones?.Trim(),
                MotivoFalla            = request.MotivoFalla?.Trim() ?? request.Observaciones?.Trim(),
                FechaEstimadaEntrega   = fechaEstimadaEntrega,
                TipoAtencion           = tiposAtencion[0],
                TiposAtencion          = tiposAtencion,
                ModalidadAtencion      = request.ModalidadAtencion,
                TipoFalla              = request.TipoFalla,
                KilometrajeIngreso     = request.KilometrajeIngreso ?? vehiculoOrden.Kilometraje,
                HorasUsoIngreso        = request.HorasUsoIngreso ?? vehiculoOrden.HorasUso,
                LecturaMedidorIngreso  = request.LecturaMedidorIngreso ?? lecturaIngreso ?? vehiculoOrden.LecturaMedidorActual,
                Estado                 = EstadoOrdenServicio.Abierta,
                ReportarAYamaha        = request.ReportarAYamaha,
                FechaApertura          = ahora,
                FechaIngreso           = fechaIngreso,
                FechaCreacion          = DateTime.UtcNow,
                Activo                 = true
            };

            _context.OrdenesServicio.Add(orden);

            // Registro de hito inicial en el historial de estados
            var primerHistorial = new HistorialEstadoOrden
            {
                OrdenServicioId = orden.Id,
                EstadoAnterior  = null,
                EstadoNuevo     = EstadoOrdenServicio.Abierta,
                UsuarioId       = usuarioId,
                FechaCambio     = DateTime.UtcNow,
                Observaciones   = "Apertura de orden de servicio",
                FechaCreacion   = DateTime.UtcNow,
                Activo          = true
            };
            _context.HistorialEstadosOrden.Add(primerHistorial);

            await _context.SaveChangesAsync();
            await transaccion.CommitAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            // Lo validado arriba pudo registrarlo otra persona en el mismo instante.
            await transaccion.RollbackAsync();
            _context.ChangeTracker.Clear();
            var mensaje = pg.ConstraintName switch
            {
                "IX_Clientes_NumeroDocumento" => "Ese documento se acaba de registrar para otro cliente: búscalo de nuevo por su documento.",
                "IX_Vehiculos_Placa" => "Esa placa se acaba de registrar en otra unidad.",
                "IX_OrdenesServicio_NumeroOrden" => "Ya existe una orden de servicio con ese número. Verifica e ingresa uno diferente.",
                _ => "Otro usuario acaba de registrar los mismos datos: revisa y vuelve a intentarlo."
            };
            return ServiceResult<OrdenServicioResponse>.Conflict(mensaje);
        }
        catch
        {
            await transaccion.RollbackAsync();
            throw;
        }

        if (clienteNuevo is not null)
        {
            await _auditoriaService.RegistrarEventoAsync(usuarioId, "Crear", "Cliente", clienteNuevo.Id.ToString(),
                new { clienteNuevo.NumeroDocumento, clienteNuevo.NombreCompleto, Origen = "Apertura de orden " + orden.NumeroOrden });
        }

        if (vehiculoNuevo is not null)
        {
            await _auditoriaService.RegistrarEventoAsync(usuarioId, "Crear", "Vehiculo", vehiculoNuevo.Id.ToString(),
                new { vehiculoNuevo.ClienteId, vehiculoNuevo.Placa, vehiculoNuevo.NumeroSerieVIN, vehiculoNuevo.Marca, vehiculoNuevo.Modelo, Origen = "Apertura de orden " + orden.NumeroOrden });
        }

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "Crear",
            "OrdenServicio",
            orden.Id.ToString(),
            new
            {
                orden.NumeroOrden,
                orden.FechaIngreso,
                orden.VehiculoId,
                orden.ClienteId,
                Total = orden.Total
            });

        orden.Vehiculo = vehiculoOrden;
        orden.Cliente  = vehiculoOrden.Cliente;
        orden.TecnicoAsignado = tecnico;

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    /// <summary>El cliente nuevo validado como en el alta de clientes, sin guardarlo todavía.</summary>
    private async Task<(Cliente? Cliente, ServiceResult<OrdenServicioResponse>? Error)> PrepararClienteNuevoAsync(ClienteNuevoRequest datos)
    {
        // Una persona llega con nombres y apellidos; una empresa, con su razón social.
        var (nombre, errorNombre) = NombreDeCliente.Resolver(
            datos.NombreCompleto, datos.Nombres, datos.ApellidoPaterno, datos.ApellidoMaterno);
        if (nombre is null)
            return (null, ServiceResult<OrdenServicioResponse>.Invalid(errorNombre!));

        if (string.IsNullOrWhiteSpace(datos.NumeroDocumento))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("El documento del cliente es obligatorio."));

        var (tipo, numero, errorDocumento) = ClienteService.ValidarYResolverDocumento(datos.TipoDocumento, datos.NumeroDocumento, null);
        if (errorDocumento is not null)
            return (null, ServiceResult<OrdenServicioResponse>.Invalid(errorDocumento));
        if (numero!.Length > 20)
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("El documento no puede pasar de 20 caracteres."));

        var email = string.IsNullOrWhiteSpace(datos.Email) ? null : datos.Email.Trim();
        if (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("El correo del cliente no es válido."));

        // Recepción busca el documento antes de registrar; si ya existe, se avisa en vez de usarlo en silencio.
        var existente = await _context.Clientes.AsNoTracking()
            .Where(c => c.Activo && (c.NumeroDocumento == numero || c.DocumentoIdentidad == numero))
            .Select(c => c.NombreCompleto)
            .FirstOrDefaultAsync();
        if (existente is not null)
            return (null, ServiceResult<OrdenServicioResponse>.Conflict(
                $"Ya está registrado el cliente «{existente}» con el documento {numero}: búscalo por su documento."));

        return (new Cliente
        {
            NombreCompleto     = nombre.NombreCompleto,
            Nombres            = nombre.Nombres,
            ApellidoPaterno    = nombre.ApellidoPaterno,
            ApellidoMaterno    = nombre.ApellidoMaterno,
            TipoDocumento      = tipo,
            NumeroDocumento    = numero,
            DocumentoIdentidad = numero,
            Telefono           = string.IsNullOrWhiteSpace(datos.Telefono) ? null : datos.Telefono.Trim(),
            Email              = email,
            FechaCreacion      = DateTime.UtcNow,
            Activo             = true
        }, null);
    }

    /// <summary>La unidad nueva validada como en Unidades, con la lectura de ingreso como lectura actual.</summary>
    private async Task<(Vehiculo? Vehiculo, ServiceResult<OrdenServicioResponse>? Error)> PrepararUnidadNuevaAsync(
        AperturaOrdenServicioRequest request, Cliente cliente)
    {
        var datos = request.UnidadNueva!;

        if (!Enum.IsDefined(datos.TipoUnidad))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("El tipo de unidad no es válido."));
        if (!Enum.IsDefined(datos.TipoMedidor))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("El tipo de medidor no es válido."));
        if (string.IsNullOrWhiteSpace(datos.Marca))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("La marca de la unidad es obligatoria."));
        if (string.IsNullOrWhiteSpace(datos.Modelo))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("El modelo de la unidad es obligatorio."));

        var placa = VehiculoService.NormalizarPlaca(datos.Placa);
        if (placa is not null && await _context.Vehiculos.AnyAsync(v => v.Placa == placa && v.Activo))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid($"Ya hay una unidad activa con la placa {placa}: búscala por su cliente."));

        var serie = VehiculoService.NormalizarSerie(datos.NumeroSerieVIN);
        if (serie is not null && await _context.Vehiculos.AnyAsync(v => v.NumeroSerieVIN == serie && v.Activo))
            return (null, ServiceResult<OrdenServicioResponse>.Invalid($"Ya hay una unidad activa con la serie {serie}: búscala por su serie o por su cliente."));

        var lectura = LecturaSegunMedidor(datos.TipoMedidor, request.KilometrajeIngreso, request.HorasUsoIngreso, request.LecturaMedidorIngreso);
        if (lectura < 0)
            return (null, ServiceResult<OrdenServicioResponse>.Invalid("La lectura del medidor no puede ser negativa."));

        return (VehiculoService.ConstruirVehiculo(new CreateVehiculoRequest(
            cliente.Id,
            datos.Placa,
            datos.Marca,
            datos.Modelo,
            datos.Anio,
            Kilometraje: null,
            datos.Color,
            Observaciones: null,
            TipoUnidad: datos.TipoUnidad,
            NumeroSerieVIN: datos.NumeroSerieVIN,
            NumeroMotor: datos.NumeroMotor,
            TipoMedidor: datos.TipoMedidor,
            LecturaMedidorActual: lectura)), null);
    }

    private static string NombreEstado(EstadoOrdenServicio estado) => estado switch
    {
        EstadoOrdenServicio.Abierta => "abierta",
        EstadoOrdenServicio.Diagnostico => "en diagnóstico",
        EstadoOrdenServicio.Aprobada => "aprobada",
        EstadoOrdenServicio.EnProceso => "en proceso",
        EstadoOrdenServicio.Lista => "lista para entregar",
        _ => estado.ToString().ToLowerInvariant()
    };

    public async Task<ServiceResult<OrdenServicioResponse>> RegistrarDiagnosticoAsync(
        Guid id,
        RegistrarDiagnosticoRequest request,
        Guid? soloTecnicoId = null,
        Guid? usuarioId = null,
        bool puedeAsignarTecnico = false)
    {
        if (string.IsNullOrWhiteSpace(request.Diagnostico))
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El texto del diagnóstico es obligatorio.");
        }

        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (soloTecnicoId.HasValue && orden.TecnicoAsignadoId != soloTecnicoId.Value)
        {
            return ServiceResult<OrdenServicioResponse>.Forbidden("No tiene autorización para registrar diagnósticos en órdenes asignadas a otro técnico.");
        }

        if (orden.Estado == EstadoOrdenServicio.Cancelada || orden.Estado == EstadoOrdenServicio.Entregada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"No se puede registrar diagnóstico en una orden que se encuentra en estado '{orden.Estado}'.");
        }

        var motivoEntrega = MotivoEntregaInvalida(request.FechaEstimadaEntrega, IngresoDeOrden(orden));
        if (motivoEntrega is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(motivoEntrega);
        }

        if (request.TecnicoAsignadoId.HasValue && request.TecnicoAsignadoId.Value != orden.TecnicoAsignadoId)
        {
            if (soloTecnicoId.HasValue || !puedeAsignarTecnico)
            {
                return ServiceResult<OrdenServicioResponse>.Forbidden(
                    "No tiene autorización para asignar o reasignar el técnico de la orden.");
            }

            var tecnico = await _userManager.Users
                .FirstOrDefaultAsync(u => u.Id == request.TecnicoAsignadoId.Value && u.Activo);

            if (tecnico is null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid("El técnico asignado no existe o está inactivo.");
            }

            var tieneRolTecnico = await _context.UsuarioRoles
                .Where(ur => ur.UsuarioId == tecnico.Id && ur.Rol.Activo)
                .AnyAsync(ur => ur.Rol.Nombre == RolesDefinidos.Tecnico);

            if (!tieneRolTecnico)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(
                    $"{tecnico.NombreCompleto} no tiene el rol Técnico: no se le puede asignar la orden.");
            }

            orden.TecnicoAsignadoId = request.TecnicoAsignadoId.Value;
            orden.TecnicoAsignado   = tecnico;
        }

        var estadoAnterior = orden.Estado;
        if (orden.Estado == EstadoOrdenServicio.Abierta)
        {
            orden.Estado = EstadoOrdenServicio.Diagnostico;

            _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
            {
                OrdenServicioId = orden.Id,
                EstadoAnterior  = estadoAnterior,
                EstadoNuevo     = EstadoOrdenServicio.Diagnostico,
                UsuarioId       = usuarioId,
                FechaCambio     = DateTime.UtcNow,
                Observaciones   = string.IsNullOrWhiteSpace(request.Observaciones) ? "Diagnóstico inicial registrado" : request.Observaciones.Trim(),
                FechaCreacion   = DateTime.UtcNow,
                Activo          = true
            });
        }

        orden.Diagnostico = request.Diagnostico.Trim();

        if (request.Solucion is not null)
        {
            orden.Solucion = request.Solucion.Trim();
        }

        if (request.FechaEstimadaEntrega.HasValue)
        {
            orden.FechaEstimadaEntrega = NormalizarUtc(request.FechaEstimadaEntrega.Value);
        }

        if (request.TipoFalla.HasValue)
        {
            orden.TipoFalla = request.TipoFalla.Value;
        }

        if (usuarioId.HasValue) orden.ModificadoPorId = usuarioId;
        orden.FechaModificacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden, ocultarFinanciero: soloTecnicoId.HasValue));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> ActualizarAsync(
        Guid id,
        ActualizarOrdenServicioRequest request,
        Guid? soloTecnicoId = null,
        Guid? usuarioId = null,
        bool puedeCorregirCerradas = false)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (soloTecnicoId.HasValue && orden.TecnicoAsignadoId != soloTecnicoId.Value)
        {
            return ServiceResult<OrdenServicioResponse>.Forbidden("No tiene autorización para modificar órdenes asignadas a otro técnico.");
        }

        var esTerminal = orden.Estado == EstadoOrdenServicio.Cancelada || orden.Estado == EstadoOrdenServicio.Entregada;
        if (esTerminal)
        {
            if (TieneOtrosCamposDeActualizacion(request))
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(
                    $"No se pueden modificar datos generales en una orden en estado '{orden.Estado}'. Solo se permite corregir el número de orden y las fechas de ingreso, entrega o cierre.");
            }

            if (request.NumeroOrden is null
                && !request.FechaIngreso.HasValue
                && !request.FechaSalida.HasValue
                && !request.FechaCierre.HasValue)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(
                    $"No se pueden modificar datos en una orden que se encuentra en estado '{orden.Estado}'.");
            }

            if (!puedeCorregirCerradas)
            {
                return ServiceResult<OrdenServicioResponse>.Forbidden(
                    "No tiene autorización para corregir el número o las fechas de una orden cerrada.");
            }

            return await AplicarCambioIdentificacionAsync(
                orden,
                request.NumeroOrden,
                request.FechaIngreso,
                request.FechaSalida,
                request.FechaCierre,
                usuarioId);
        }

        if (request.FechaSalida.HasValue)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La fecha real de entrega solo puede registrarse o corregirse en órdenes entregadas.");
        }

        if (request.FechaCierre.HasValue)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La fecha de cierre o cancelación solo puede corregirse en órdenes entregadas o canceladas.");
        }

        var (numeroOrdenNuevo, errorNumero) = NumeroOrdenHelper.NormalizarYValidar(request.NumeroOrden);
        if (errorNumero is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(errorNumero);
        }

        var numeroAnterior = orden.NumeroOrden;
        var cambiaNumeroOrden = numeroOrdenNuevo is not null
            && !string.Equals(numeroAnterior, numeroOrdenNuevo, StringComparison.Ordinal);

        if (cambiaNumeroOrden && await ExisteNumeroOrdenAsync(numeroOrdenNuevo!, excluirOrdenId: orden.Id))
        {
            return ServiceResult<OrdenServicioResponse>.Conflict(
                $"Ya existe otra orden de servicio con el número '{numeroOrdenNuevo}'.");
        }

        var ahora = DateTime.UtcNow;
        var fechaIngresoAnterior = IngresoDeOrden(orden);
        var fechaIngresoNueva = request.FechaIngreso.HasValue
            ? NormalizarUtc(request.FechaIngreso.Value)
            : (DateTime?)null;

        if (fechaIngresoNueva.HasValue)
        {
            var motivoIngreso = MotivoFechaIngresoInvalida(
                fechaIngresoNueva.Value,
                ahora,
                orden.FechaSalida,
                orden.FechaCierre);
            if (motivoIngreso is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoIngreso);
            }
        }

        var fechaIngresoEfectiva = fechaIngresoNueva ?? fechaIngresoAnterior;
        var fechaEstimadaNueva = request.FechaEstimadaEntrega.HasValue
            ? NormalizarUtc(request.FechaEstimadaEntrega.Value)
            : (DateTime?)null;
        var fechaEstimadaEfectiva = fechaEstimadaNueva ?? orden.FechaEstimadaEntrega;

        if (fechaEstimadaNueva.HasValue || fechaIngresoNueva.HasValue)
        {
            var motivoEntrega = MotivoEntregaInvalida(fechaEstimadaEfectiva, fechaIngresoEfectiva);
            if (motivoEntrega is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoEntrega);
            }
        }

        // La lectura de esta orden no puede ser menor que la de las órdenes que la
        // unidad tuvo antes. La lectura actual de la unidad no cuenta: pudo
        // registrarse después de esta orden.
        var lecturaNueva = LecturaSegunMedidor(
            orden.Vehiculo.TipoMedidor, request.KilometrajeIngreso, request.HorasUsoIngreso, request.LecturaMedidorIngreso);
        if (lecturaNueva.HasValue)
        {
            var ultimaAnterior = await UltimaLecturaDeOrdenesAsync(
                orden.VehiculoId, orden.Vehiculo.TipoMedidor, excluirOrdenId: orden.Id, antesDe: fechaIngresoEfectiva);
            var motivoLectura = MotivoLecturaMenor(
                lecturaNueva.Value, ultimaAnterior, orden.Vehiculo.TipoMedidor, "la de la orden anterior de la unidad");
            if (motivoLectura is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoLectura);
            }

            AvanzarLecturaDeUnidad(orden.Vehiculo, lecturaNueva.Value);
            if (!request.LecturaMedidorIngreso.HasValue) orden.LecturaMedidorIngreso = lecturaNueva.Value;
        }

        if (request.TecnicoAsignadoId.HasValue)
        {
            var tecnico = await _userManager.Users
                .FirstOrDefaultAsync(u => u.Id == request.TecnicoAsignadoId.Value && u.Activo);

            if (tecnico is null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid("El técnico asignado no existe o está inactivo.");
            }

            orden.TecnicoAsignadoId = request.TecnicoAsignadoId.Value;
            orden.TecnicoAsignado   = tecnico;
        }

        var cambiaFechaIngreso = fechaIngresoNueva.HasValue && fechaIngresoNueva.Value != orden.FechaIngreso;

        if (cambiaNumeroOrden) orden.NumeroOrden = numeroOrdenNuevo;
        if (cambiaFechaIngreso) orden.FechaIngreso = fechaIngresoNueva!.Value;
        if (request.MotivoFalla is not null) orden.MotivoFalla = request.MotivoFalla.Trim();
        if (request.Diagnostico is not null) orden.Diagnostico = request.Diagnostico.Trim();
        if (request.Solucion is not null) orden.Solucion = request.Solucion.Trim();
        if (request.Observaciones is not null) orden.Observaciones = request.Observaciones.Trim();
        if (fechaEstimadaNueva.HasValue) orden.FechaEstimadaEntrega = fechaEstimadaNueva.Value;
        if (request.TiposAtencion is { Count: > 0 } || request.TipoAtencion.HasValue)
        {
            var tipos = TiposAtencionOrden.Pedidos(request.TiposAtencion, request.TipoAtencion ?? orden.TipoAtencion);
            var errorTipos = TiposAtencionOrden.Validar(tipos);
            if (errorTipos is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(errorTipos);
            }
            TiposAtencionOrden.Asignar(orden, tipos);
        }
        if (request.ModalidadAtencion.HasValue) orden.ModalidadAtencion = request.ModalidadAtencion.Value;
        if (request.TipoFalla.HasValue) orden.TipoFalla = request.TipoFalla.Value;
        if (request.KilometrajeIngreso.HasValue) orden.KilometrajeIngreso = request.KilometrajeIngreso.Value;
        if (request.HorasUsoIngreso.HasValue) orden.HorasUsoIngreso = request.HorasUsoIngreso.Value;
        if (request.LecturaMedidorIngreso.HasValue) orden.LecturaMedidorIngreso = request.LecturaMedidorIngreso.Value;
        if (request.ReportarAYamaha.HasValue) orden.ReportarAYamaha = request.ReportarAYamaha.Value;

        orden.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) orden.ModificadoPorId = usuarioId;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_OrdenesServicio_NumeroOrden"
        })
        {
            return ServiceResult<OrdenServicioResponse>.Conflict(
                $"Ya existe otra orden de servicio con el número '{numeroOrdenNuevo}'.");
        }

        if (cambiaNumeroOrden || cambiaFechaIngreso)
        {
            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "Actualizar",
                "OrdenServicio",
                orden.Id.ToString(),
                new
                {
                    OrdenServicioId = orden.Id,
                    EstadoOrden = orden.Estado.ToString(),
                    NumeroOrdenAnterior = cambiaNumeroOrden ? numeroAnterior : null,
                    NumeroOrdenNuevo = cambiaNumeroOrden ? orden.NumeroOrden : null,
                    FechaIngresoAnterior = cambiaFechaIngreso ? (DateTime?)fechaIngresoAnterior : null,
                    FechaIngresoNueva = cambiaFechaIngreso ? (DateTime?)orden.FechaIngreso : null
                });
        }

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> ActualizarIdentificacionAsync(
        Guid id,
        ActualizarIdentificacionOrdenRequest request,
        Guid? soloTecnicoId = null,
        Guid? usuarioId = null)
    {
        if (request.NumeroOrden is null
            && !request.FechaIngreso.HasValue
            && !request.FechaSalida.HasValue
            && !request.FechaCierre.HasValue)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "Debe indicar al menos el número de orden o una fecha (ingreso, entrega real o cierre) a actualizar.");
        }

        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (soloTecnicoId.HasValue && orden.TecnicoAsignadoId != soloTecnicoId.Value)
        {
            return ServiceResult<OrdenServicioResponse>.Forbidden(
                "No tiene autorización para modificar órdenes asignadas a otro técnico.");
        }

        return await AplicarCambioIdentificacionAsync(
            orden,
            request.NumeroOrden,
            request.FechaIngreso,
            request.FechaSalida,
            request.FechaCierre,
            usuarioId);
    }

    private static bool TieneOtrosCamposDeActualizacion(ActualizarOrdenServicioRequest request) =>
        request.MotivoFalla is not null
        || request.Diagnostico is not null
        || request.Solucion is not null
        || request.Observaciones is not null
        || request.FechaEstimadaEntrega.HasValue
        || request.TipoAtencion.HasValue
        || request.ModalidadAtencion.HasValue
        || request.TipoFalla.HasValue
        || request.TiposAtencion is not null
        || request.KilometrajeIngreso.HasValue
        || request.HorasUsoIngreso.HasValue
        || request.LecturaMedidorIngreso.HasValue
        || request.TecnicoAsignadoId.HasValue
        || request.ReportarAYamaha.HasValue;

    /// <summary>
    /// Corrige únicamente el número visible de la OS, su fecha/hora de ingreso y, en órdenes cerradas,
    /// la fecha real de entrega (<see cref="OrdenServicio.FechaSalida"/>, solo en Entregada) y la fecha
    /// de cierre/cancelación (<see cref="OrdenServicio.FechaCierre"/>).
    /// Nunca altera FechaCreacion, FechaApertura, pagos, ventas ni comprobantes.
    /// </summary>
    private async Task<ServiceResult<OrdenServicioResponse>> AplicarCambioIdentificacionAsync(
        OrdenServicio orden,
        string? numeroOrdenSolicitado,
        DateTime? fechaIngresoSolicitada,
        DateTime? fechaSalidaSolicitada,
        DateTime? fechaCierreSolicitada,
        Guid? usuarioId)
    {
        var esTerminal = orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada;

        if (fechaSalidaSolicitada.HasValue && orden.Estado != EstadoOrdenServicio.Entregada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La fecha real de entrega solo puede registrarse o corregirse en órdenes entregadas.");
        }

        if (fechaCierreSolicitada.HasValue && !esTerminal)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La fecha de cierre o cancelación solo puede corregirse en órdenes entregadas o canceladas.");
        }

        var (numeroOrdenNuevo, errorNumero) = NumeroOrdenHelper.NormalizarYValidar(numeroOrdenSolicitado);
        if (errorNumero is not null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(errorNumero);
        }

        var numeroAnterior = orden.NumeroOrden;
        var cambiaNumeroOrden = numeroOrdenNuevo is not null
            && !string.Equals(numeroAnterior, numeroOrdenNuevo, StringComparison.Ordinal);

        if (cambiaNumeroOrden && await ExisteNumeroOrdenAsync(numeroOrdenNuevo!, excluirOrdenId: orden.Id))
        {
            return ServiceResult<OrdenServicioResponse>.Conflict(
                $"Ya existe otra orden de servicio con el número '{numeroOrdenNuevo}'.");
        }

        var ahora = DateTime.UtcNow;
        var fechaIngresoAnterior = IngresoDeOrden(orden);
        var fechaSalidaAnterior = orden.FechaSalida;
        var fechaCierreAnterior = orden.FechaCierre;

        var fechaIngresoNueva = fechaIngresoSolicitada.HasValue
            ? NormalizarUtc(fechaIngresoSolicitada.Value)
            : (DateTime?)null;
        var fechaSalidaNueva = fechaSalidaSolicitada.HasValue
            ? NormalizarUtc(fechaSalidaSolicitada.Value)
            : (DateTime?)null;
        var fechaCierreNueva = fechaCierreSolicitada.HasValue
            ? NormalizarUtc(fechaCierreSolicitada.Value)
            : (DateTime?)null;

        var fechaIngresoEfectiva = fechaIngresoNueva ?? fechaIngresoAnterior;
        var fechaSalidaEfectiva = fechaSalidaNueva ?? fechaSalidaAnterior;
        var fechaCierreEfectiva = fechaCierreNueva ?? fechaCierreAnterior;

        if (fechaIngresoNueva.HasValue)
        {
            var motivoIngreso = MotivoFechaIngresoInvalida(
                fechaIngresoNueva.Value,
                ahora,
                fechaSalidaEfectiva,
                fechaCierreEfectiva);
            if (motivoIngreso is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoIngreso);
            }

            // En órdenes activas la fecha de ingreso debe seguir siendo coherente con la entrega estimada.
            // En órdenes terminales (Entregada/Cancelada) la entrega estimada es histórica/no editable y manda FechaSalida/FechaCierre.
            if (!esTerminal)
            {
                var motivoEntrega = MotivoEntregaInvalida(orden.FechaEstimadaEntrega, fechaIngresoNueva.Value);
                if (motivoEntrega is not null)
                {
                    return ServiceResult<OrdenServicioResponse>.Invalid(motivoEntrega);
                }
            }
        }

        if (fechaSalidaNueva.HasValue)
        {
            var motivoSalida = MotivoFechaSalidaInvalida(fechaSalidaNueva.Value, ahora, fechaIngresoEfectiva);
            if (motivoSalida is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoSalida);
            }
        }

        if (fechaCierreNueva.HasValue)
        {
            var motivoCierre = MotivoFechaCierreInvalida(fechaCierreNueva.Value, ahora, fechaIngresoEfectiva);
            if (motivoCierre is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoCierre);
            }
        }

        var cambiaFechaIngreso = fechaIngresoNueva.HasValue && fechaIngresoNueva.Value != orden.FechaIngreso;
        var cambiaFechaSalida = fechaSalidaNueva.HasValue && fechaSalidaNueva.Value != orden.FechaSalida;
        var cambiaFechaCierre = fechaCierreNueva.HasValue && fechaCierreNueva.Value != orden.FechaCierre;

        if (!cambiaNumeroOrden && !cambiaFechaIngreso && !cambiaFechaSalida && !cambiaFechaCierre)
        {
            return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
        }

        if (cambiaNumeroOrden) orden.NumeroOrden = numeroOrdenNuevo;
        if (cambiaFechaIngreso) orden.FechaIngreso = fechaIngresoNueva!.Value;
        if (cambiaFechaSalida) orden.FechaSalida = fechaSalidaNueva!.Value;
        if (cambiaFechaCierre) orden.FechaCierre = fechaCierreNueva!.Value;
        orden.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) orden.ModificadoPorId = usuarioId;

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_OrdenesServicio_NumeroOrden"
        })
        {
            return ServiceResult<OrdenServicioResponse>.Conflict(
                $"Ya existe otra orden de servicio con el número '{numeroOrdenNuevo}'.");
        }

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "Actualizar",
            "OrdenServicio",
            orden.Id.ToString(),
            new
            {
                OrdenServicioId = orden.Id,
                EstadoOrden = orden.Estado.ToString(),
                NumeroOrdenAnterior = cambiaNumeroOrden ? numeroAnterior : null,
                NumeroOrdenNuevo = cambiaNumeroOrden ? orden.NumeroOrden : null,
                FechaIngresoAnterior = cambiaFechaIngreso ? (DateTime?)fechaIngresoAnterior : null,
                FechaIngresoNueva = cambiaFechaIngreso ? (DateTime?)orden.FechaIngreso : null,
                FechaSalidaAnterior = cambiaFechaSalida ? fechaSalidaAnterior : null,
                FechaSalidaNueva = cambiaFechaSalida ? orden.FechaSalida : null,
                FechaCierreAnterior = cambiaFechaCierre ? fechaCierreAnterior : null,
                FechaCierreNueva = cambiaFechaCierre ? orden.FechaCierre : null
            });

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> ActualizarReportarYamahaAsync(
        Guid id,
        bool reportar,
        Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Ventas)
                .ThenInclude(v => v.Comprobante)
            .Include(o => o.Pagos)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        orden.ReportarAYamaha = reportar;
        orden.FechaModificacion = DateTime.UtcNow;
        if (usuarioId.HasValue) orden.ModificadoPorId = usuarioId;

        await _context.SaveChangesAsync();
        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    public async Task<ServiceResult<List<HistorialEstadoOrdenResponse>>> GetHistorialAsync(
        Guid id,
        Guid? soloTecnicoId = null,
        Guid? soloClienteId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<List<HistorialEstadoOrdenResponse>>.NotFound();
        }

        if (soloTecnicoId.HasValue && orden.TecnicoAsignadoId != soloTecnicoId.Value)
        {
            return ServiceResult<List<HistorialEstadoOrdenResponse>>.NotFound();
        }

        var clienteAsociadoId = orden.ClienteId != Guid.Empty ? orden.ClienteId : orden.Vehiculo.ClienteId;
        if (soloClienteId.HasValue && clienteAsociadoId != soloClienteId.Value)
        {
            return ServiceResult<List<HistorialEstadoOrdenResponse>>.NotFound();
        }

        var historial = await _context.HistorialEstadosOrden
            .Include(h => h.Usuario)
            .Where(h => h.OrdenServicioId == id && h.Activo)
            .OrderBy(h => h.FechaCambio)
            .Select(h => new HistorialEstadoOrdenResponse(
                h.Id,
                h.OrdenServicioId,
                h.EstadoAnterior != null ? h.EstadoAnterior.ToString() : null,
                h.EstadoAnterior.HasValue ? (int)h.EstadoAnterior.Value : null,
                h.EstadoNuevo.ToString(),
                (int)h.EstadoNuevo,
                h.UsuarioId,
                h.Usuario != null ? h.Usuario.NombreCompleto : null,
                h.FechaCambio,
                h.Observaciones))
            .ToListAsync();

        return ServiceResult<List<HistorialEstadoOrdenResponse>>.Success(historial);
    }

    public async Task<ServiceResult<DetalleServicioResponse>> AgregarDetalleAsync(
        Guid ordenServicioId,
        AgregarDetalleServicioRequest request,
        bool puedeModificarPrecios,
        Guid? soloTecnicoId = null,
        Guid? usuarioId = null)
    {

        if (request.Cantidad <= 0)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid("La cantidad debe ser mayor a 0.");
        }

        var orden = await _context.OrdenesServicio
            .Include(o => o.Detalles)
            .FirstOrDefaultAsync(o => o.Id == ordenServicioId && o.Activo);

        if (orden is null)
        {
            return ServiceResult<DetalleServicioResponse>.NotFound();
        }

        if (soloTecnicoId.HasValue)
        {
            return ServiceResult<DetalleServicioResponse>.Forbidden(
                "El rol Técnico no puede modificar directamente los ítems oficiales de la orden. Registre los conceptos mediante Borradores y notas del técnico.");
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid(
                $"No se pueden agregar detalles a una orden que se encuentra en estado '{orden.Estado}'.");
        }

        if (orden.Estado == EstadoOrdenServicio.Lista)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid(
                "No se pueden agregar detalles a una orden en estado 'Lista'. Debe reabrirse a 'EnProceso' para realizar trabajos adicionales.");
        }

        if (await TieneVentaVigenteAsync(orden.Id))
        {
            return ServiceResult<DetalleServicioResponse>.Invalid(MensajeOrdenLiquidada);
        }

        var porcentajeIgvVigente = await _configuracionService.ObtenerPorcentajeIgvVigenteAsync();
        var tipoCambio = (await PrecioLista.ParametrosAsync(_context)).TipoCambio;

        // Determinar TipoItem
        var tipoItem = request.TipoItem ?? (request.ProductoId.HasValue
            ? TipoItemServicio.Repuesto
            : (request.ServicioId.HasValue ? TipoItemServicio.Servicio : TipoItemServicio.ManoDeObra));

        if (request.TipoAfectacionIgv is TipoAfectacionIgv afectacionPedida && !Enum.IsDefined(afectacionPedida))
        {
            return ServiceResult<DetalleServicioResponse>.Invalid("La afectación de IGV no es válida.");
        }

        // Determinar TipoAfectacionIgv inicial
        var tipoAfectacion = request.TipoAfectacionIgv ?? TipoAfectacionIgv.Gravado;

        decimal precioFinal = 0m;
        decimal costoHistorico = 0m;

        string descripcion = request.Descripcion?.Trim() ?? string.Empty;
        Producto? producto = null;
        Servicio? servicio = null;

        if (tipoItem == TipoItemServicio.Repuesto)
        {
            if (!request.ProductoId.HasValue)
            {
                return ServiceResult<DetalleServicioResponse>.Invalid("El ID del producto es obligatorio para ítems de tipo Repuesto.");
            }

            var iniciarTransaccion = _context.Database.CurrentTransaction is null;
            var transaction = iniciarTransaccion ? await _context.Database.BeginTransactionAsync() : null;
            try
            {
                if (_context.Database.IsRelational())
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {request.ProductoId.Value} FOR UPDATE");
                }

                producto = await _context.Productos
                    .FirstOrDefaultAsync(p => p.Id == request.ProductoId.Value && p.Activo);

                if (producto is null)
                {
                    return ServiceResult<DetalleServicioResponse>.Invalid("El producto indicado no existe o está inactivo.");
                }

                // Una moto se vende desde Ventas, con su serie; no es un repuesto de la orden.
                if (producto.Tipo == TipoProducto.Vehiculo)
                {
                    return ServiceResult<DetalleServicioResponse>.Invalid(
                        $"«{producto.Nombre}» es una moto: se vende desde Ventas, con su serie.");
                }

                if (producto.StockActual < request.Cantidad)
                {
                    return ServiceResult<DetalleServicioResponse>.Invalid(
                        $"Stock insuficiente para el producto '{producto.Nombre}'. Stock disponible: {producto.StockActual}, solicitado: {request.Cantidad}.");
                }

                costoHistorico = producto.Costo;

                // El precio de lista en soles, con IGV si el repuesto lo incluye: el que
                // escribe el personal se compara con él en los mismos términos.
                var lista = PrecioLista.Calcular(producto, tipoCambio, porcentajeIgvVigente);
                if (lista is null)
                {
                    return ServiceResult<DetalleServicioResponse>.Invalid(PrecioLista.MensajeSinTipoDeCambio);
                }

                var precioBase = lista.Value.Referencia;
                var precioModificado = false;
                if (request.PrecioUnitario.HasValue && request.PrecioUnitario.Value >= 0)
                {
                    precioFinal = request.PrecioUnitario.Value;
                    if (Math.Abs(precioFinal - precioBase) > 0.001m)
                    {
                        precioModificado = true;
                    }
                }
                else
                {
                    precioFinal = precioBase;
                }

                if (string.IsNullOrWhiteSpace(descripcion))
                {
                    descripcion = producto.Nombre;
                }

                producto.StockActual -= request.Cantidad;
                producto.FechaModificacion = DateTime.UtcNow;

                var movimiento = new MovimientoInventario
                {
                    ProductoId      = producto.Id,
                    Tipo            = TipoMovimientoInventario.Salida,
                    Cantidad        = request.Cantidad,
                    Motivo          = $"Asignación a Orden de Servicio #{orden.Id}",
                    OrdenServicioId = orden.Id,
                    FechaCreacion   = DateTime.UtcNow,
                    Activo          = true
                };
                _context.MovimientosInventario.Add(movimiento);

                var precio = PrecioLista.DeEscrito(precioFinal, producto.PrecioIncluyeIgv, tipoAfectacion, porcentajeIgvVigente);
                var (subtotalGravado, igvCalculado, totalCalculado, porcIgv) =
                    CalcularFinanzasLinea(request.Cantidad, precio.SinIgv, tipoAfectacion, porcentajeIgvVigente, precio.ConIgv);

                var detalle = new DetalleServicio
                {
                    Id                     = Guid.NewGuid(),
                    OrdenServicioId        = orden.Id,
                    TipoItem               = tipoItem,
                    ProductoId             = producto.Id,
                    Producto               = producto,
                    Descripcion            = descripcion,
                    Cantidad               = request.Cantidad,
                    PrecioUnitario         = precio.SinIgv,
                    PrecioUnitarioConIgv   = precio.ConIgv,
                    CostoUnitarioHistorico = costoHistorico,
                    TipoAfectacionIgv      = tipoAfectacion,
                    SubtotalGravado        = subtotalGravado,
                    PorcentajeIgvAplicado  = porcIgv,
                    MontoIgv               = igvCalculado,
                    Total                  = totalCalculado,
                    FechaCreacion          = DateTime.UtcNow,
                    Activo                 = true
                };

                _context.DetallesServicio.Add(detalle);
                if (!orden.Detalles.Contains(detalle))
                {
                    orden.Detalles.Add(detalle);
                }

                // Gerencia, Recepción y quien tiene precios.modificar fijan el precio sin pedir aprobación.
                if (tipoAfectacion.EsGratuita() && !puedeModificarPrecios)
                {
                    await SolicitarAprobacionLineaGratuitaAsync(orden, detalle, producto.Nombre, precioBase, usuarioId);
                }
                else if (precioModificado && !puedeModificarPrecios)
                {
                    orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                    _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                    {
                        Id = Guid.NewGuid(),
                        Tipo = "CambioPrecio",
                        Entidad = "OrdenServicio",
                        EntidadId = orden.Id.ToString(),
                        UsuarioSolicitanteId = usuarioId,
                        FechaSolicitud = DateTime.UtcNow,
                        Estado = EstadoAprobacionGerencia.Pendiente,
                        DetalleCambio = $"Modificación de precio en repuesto '{producto.Nombre}': base S/ {precioBase:F2} -> solicitado S/ {precioFinal:F2}",
                        DetalleId = detalle.Id,
                        ClaveObjetivo = AprobacionService.ClaveDeDetalle(detalle.Id),
                        ValorAnterior = precioBase,
                        ValorSolicitado = precioFinal,
                        Motivo = "Modificación de precio de repuesto en Orden de Servicio",
                        FechaCreacion = DateTime.UtcNow,
                        Activo = true
                    });
                }
                else
                {
                    await ReevaluarAprobacionOrdenAsync(orden);
                }
                RecalcularTotalesOrden(orden);
                orden.FechaModificacion = DateTime.UtcNow;

                await _context.SaveChangesAsync();
                if (transaction is not null)
                {
                    await transaction.CommitAsync();
                }

                return ServiceResult<DetalleServicioResponse>.Success(MapToDetalleServicioResponse(detalle));
            }
            catch
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
            finally
            {
                if (transaction is not null)
                {
                    await transaction.DisposeAsync();
                }
            }
        }
        else if (tipoItem == TipoItemServicio.Servicio)
        {
            if (!request.ServicioId.HasValue)
            {
                return ServiceResult<DetalleServicioResponse>.Invalid("El ID del servicio es obligatorio para ítems de tipo Servicio.");
            }

            servicio = await _context.Servicios
                .FirstOrDefaultAsync(s => s.Id == request.ServicioId.Value && s.Activo);

            if (servicio is null)
            {
                return ServiceResult<DetalleServicioResponse>.Invalid("El servicio indicado no existe o está inactivo.");
            }

            if (!request.TipoAfectacionIgv.HasValue)
            {
                tipoAfectacion = servicio.TipoAfectacionIgv;
            }

            var precioBaseServ = servicio.PrecioSugerido;
            var precioModificadoServ = false;
            if (request.PrecioUnitario.HasValue && request.PrecioUnitario.Value >= 0)
            {
                precioFinal = request.PrecioUnitario.Value;
                if (Math.Abs(precioFinal - precioBaseServ) > 0.001m)
                {
                    precioModificadoServ = true;
                }
            }
            else
            {
                precioFinal = precioBaseServ;
            }

            if (string.IsNullOrWhiteSpace(descripcion))
            {
                descripcion = servicio.Nombre;
            }

            costoHistorico = 0m;

            // Como el repuesto: un servicio con IGV incluido se escribe y se cobra con IGV.
            var precioServ = PrecioLista.DeEscrito(precioFinal, servicio.PrecioIncluyeIgv, tipoAfectacion, porcentajeIgvVigente);
            var (subtotalGravado, igvCalculado, totalCalculado, porcIgv) =
                CalcularFinanzasLinea(request.Cantidad, precioServ.SinIgv, tipoAfectacion, porcentajeIgvVigente, precioServ.ConIgv);

            var detalle = new DetalleServicio
            {
                Id                     = Guid.NewGuid(),
                OrdenServicioId        = orden.Id,
                TipoItem               = tipoItem,
                ServicioId             = servicio.Id,
                Servicio               = servicio,
                Descripcion            = descripcion,
                Cantidad               = request.Cantidad,
                PrecioUnitario         = precioServ.SinIgv,
                PrecioUnitarioConIgv   = precioServ.ConIgv,
                CostoUnitarioHistorico = costoHistorico,
                TipoAfectacionIgv      = tipoAfectacion,
                SubtotalGravado        = subtotalGravado,
                PorcentajeIgvAplicado  = porcIgv,
                MontoIgv               = igvCalculado,
                Total                  = totalCalculado,
                FechaCreacion          = DateTime.UtcNow,
                Activo                 = true
            };

            _context.DetallesServicio.Add(detalle);
            if (!orden.Detalles.Contains(detalle))
            {
                orden.Detalles.Add(detalle);
            }

            // Gerencia, Recepción y quien tiene precios.modificar fijan el precio sin pedir aprobación.
            if (tipoAfectacion.EsGratuita() && !puedeModificarPrecios)
            {
                await SolicitarAprobacionLineaGratuitaAsync(orden, detalle, servicio.Nombre, precioBaseServ, usuarioId);
            }
            else if (precioModificadoServ && !puedeModificarPrecios)
            {
                orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                {
                    Id = Guid.NewGuid(),
                    Tipo = "CambioPrecio",
                    Entidad = "OrdenServicio",
                    EntidadId = orden.Id.ToString(),
                    UsuarioSolicitanteId = usuarioId,
                    FechaSolicitud = DateTime.UtcNow,
                    Estado = EstadoAprobacionGerencia.Pendiente,
                    DetalleCambio = $"Modificación de precio en servicio '{servicio.Nombre}': base S/ {precioBaseServ:F2} -> solicitado S/ {precioFinal:F2}",
                    DetalleId = detalle.Id,
                    ClaveObjetivo = AprobacionService.ClaveDeDetalle(detalle.Id),
                    ValorAnterior = precioBaseServ,
                    ValorSolicitado = precioFinal,
                    Motivo = "Modificación de precio de servicio en Orden de Servicio",
                    FechaCreacion = DateTime.UtcNow,
                    Activo = true
                });
            }
            else
            {
                await ReevaluarAprobacionOrdenAsync(orden);
            }

            RecalcularTotalesOrden(orden);
            orden.FechaModificacion = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return ServiceResult<DetalleServicioResponse>.Success(MapToDetalleServicioResponse(detalle));
        }
        else // ManoDeObra o Terceros
        {
            if (!puedeModificarPrecios)
            {
                return ServiceResult<DetalleServicioResponse>.Forbidden(
                    "El rol Técnico no está autorizado a fijar o modificar precios de mano de obra o terceros.");
            }

            if (string.IsNullOrWhiteSpace(descripcion))
            {
                return ServiceResult<DetalleServicioResponse>.Invalid("La descripción de la línea es obligatoria.");
            }

            if (!request.PrecioUnitario.HasValue || request.PrecioUnitario.Value < 0)
            {
                return ServiceResult<DetalleServicioResponse>.Invalid("El precio unitario es obligatorio y no puede ser negativo.");
            }

            precioFinal = request.PrecioUnitario.Value;
            costoHistorico = 0m;

            // Quien registra la línea elige si el precio que escribió ya incluye IGV.
            var precioManual = PrecioLista.DeEscrito(
                precioFinal, request.PrecioIncluyeIgv ?? false, tipoAfectacion, porcentajeIgvVigente);
            var (subtotalGravado, igvCalculado, totalCalculado, porcIgv) =
                CalcularFinanzasLinea(request.Cantidad, precioManual.SinIgv, tipoAfectacion, porcentajeIgvVigente, precioManual.ConIgv);

            var detalle = new DetalleServicio
            {
                OrdenServicioId        = orden.Id,
                TipoItem               = tipoItem,
                Descripcion            = descripcion,
                Cantidad               = request.Cantidad,
                PrecioUnitario         = precioManual.SinIgv,
                PrecioUnitarioConIgv   = precioManual.ConIgv,
                CostoUnitarioHistorico = costoHistorico,
                TipoAfectacionIgv      = tipoAfectacion,
                SubtotalGravado        = subtotalGravado,
                PorcentajeIgvAplicado  = porcIgv,
                MontoIgv               = igvCalculado,
                Total                  = totalCalculado,
                FechaCreacion          = DateTime.UtcNow,
                Activo                 = true
            };

            _context.DetallesServicio.Add(detalle);
            if (!orden.Detalles.Contains(detalle))
            {
                orden.Detalles.Add(detalle);
            }
            RecalcularTotalesOrden(orden);
            orden.FechaModificacion = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return ServiceResult<DetalleServicioResponse>.Success(MapToDetalleServicioResponse(detalle));
        }
    }

    public async Task<ServiceResult<bool>> EliminarDetalleAsync(
        Guid ordenServicioId,
        Guid detalleId,
        Guid? soloTecnicoId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Detalles)
            .FirstOrDefaultAsync(o => o.Id == ordenServicioId && o.Activo);

        if (orden is null)
        {
            return ServiceResult<bool>.NotFound();
        }

        if (soloTecnicoId.HasValue)
        {
            return ServiceResult<bool>.Forbidden(
                "El rol Técnico no puede eliminar directamente ítems oficiales de la orden. Utilice Borradores y notas del técnico.");
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<bool>.Invalid(
                $"No se pueden eliminar detalles de una orden que se encuentra en estado '{orden.Estado}'.");
        }

        if (orden.Estado == EstadoOrdenServicio.Lista)
        {
            return ServiceResult<bool>.Invalid(
                "No se pueden eliminar detalles de una orden en estado 'Lista'. Debe reabrirse a 'EnProceso' si requiere ajustes.");
        }

        if (await TieneVentaVigenteAsync(orden.Id))
        {
            return ServiceResult<bool>.Invalid(MensajeOrdenLiquidada);
        }

        var detalle = orden.Detalles.FirstOrDefault(d => d.Id == detalleId && d.Activo);

        if (detalle is null)
        {
            return ServiceResult<bool>.NotFound();
        }

        if (detalle.ProductoId.HasValue && detalle.TipoItem == TipoItemServicio.Repuesto)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                await _context.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {detalle.ProductoId.Value} FOR UPDATE");

                var producto = await _context.Productos
                    .FirstOrDefaultAsync(p => p.Id == detalle.ProductoId.Value);

                if (producto is not null)
                {
                    producto.StockActual += detalle.Cantidad;
                    producto.FechaModificacion = DateTime.UtcNow;

                    var movimiento = new MovimientoInventario
                    {
                        ProductoId      = producto.Id,
                        Tipo            = TipoMovimientoInventario.Entrada,
                        Cantidad        = detalle.Cantidad,
                        Motivo          = $"Devolución por eliminación de ítem en Orden de Servicio #{orden.Id}",
                        OrdenServicioId = orden.Id,
                        FechaCreacion   = DateTime.UtcNow,
                        Activo          = true
                    };
                    _context.MovimientosInventario.Add(movimiento);
                }

                detalle.Activo = false;
                detalle.FechaModificacion = DateTime.UtcNow;

                RecalcularTotalesOrden(orden);
                await ReevaluarAprobacionOrdenAsync(orden);
                orden.FechaModificacion = DateTime.UtcNow;

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                return ServiceResult<bool>.Success(true);
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        detalle.Activo = false;
        detalle.FechaModificacion = DateTime.UtcNow;

        RecalcularTotalesOrden(orden);
        await ReevaluarAprobacionOrdenAsync(orden);
        orden.FechaModificacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<DetalleServicioResponse>> ActualizarDetalleAsync(
        Guid ordenServicioId,
        Guid detalleId,
        ActualizarDetalleServicioRequest request,
        bool puedeModificarPrecios,
        Guid? soloTecnicoId = null,
        Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Detalles)
            .FirstOrDefaultAsync(o => o.Id == ordenServicioId && o.Activo);

        if (orden is null)
        {
            return ServiceResult<DetalleServicioResponse>.NotFound("Orden de servicio no encontrada.");
        }

        if (soloTecnicoId.HasValue)
        {
            return ServiceResult<DetalleServicioResponse>.Forbidden(
                "El rol Técnico no puede modificar directamente ítems oficiales de la orden. Utilice Borradores y notas del técnico.");
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid(
                $"No se pueden modificar detalles de una orden en estado terminal '{orden.Estado}'.");
        }

        if (orden.Estado == EstadoOrdenServicio.Lista)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid(
                "No se pueden modificar detalles de una orden en estado 'Lista'. Debe reabrirse a 'EnProceso' si requiere ajustes.");
        }

        if (await TieneVentaVigenteAsync(orden.Id))
        {
            return ServiceResult<DetalleServicioResponse>.Invalid(MensajeOrdenLiquidada);
        }

        var detalle = orden.Detalles.FirstOrDefault(d => d.Id == detalleId && d.Activo);
        if (detalle is null)
        {
            return ServiceResult<DetalleServicioResponse>.NotFound("Detalle no encontrado.");
        }

        if (request.PrecioUnitario.HasValue && request.PrecioUnitario.Value < 0)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid("El precio unitario no puede ser negativo.");
        }

        if (request.Cantidad.HasValue && request.Cantidad.Value <= 0)
        {
            return ServiceResult<DetalleServicioResponse>.Invalid("La cantidad debe ser mayor a 0.");
        }

        if (request.TipoAfectacionIgv is TipoAfectacionIgv afectacionPedida && !Enum.IsDefined(afectacionPedida))
        {
            return ServiceResult<DetalleServicioResponse>.Invalid("La afectación de IGV no es válida.");
        }

        var parametros = await PrecioLista.ParametrosAsync(_context);
        decimal precioBase = 0m;
        string nombreItem = detalle.Descripcion;
        // Un repuesto o servicio registrado con IGV se escribe y se compara con IGV.
        var incluyeIgv = false;
        if (detalle.TipoItem == TipoItemServicio.Repuesto && detalle.ProductoId.HasValue)
        {
            var prod = await _context.Productos.FirstOrDefaultAsync(p => p.Id == detalle.ProductoId.Value);
            if (prod != null)
            {
                incluyeIgv = prod.PrecioIncluyeIgv;
                // Sin tipo de cambio, un repuesto en dólares se compara con el precio que ya tenía la línea.
                precioBase = PrecioLista.Calcular(prod, parametros.TipoCambio, parametros.PorcentajeIgv)?.Referencia
                    ?? PrecioLista.Referencia(detalle.PrecioUnitario, detalle.PrecioUnitarioConIgv);
                nombreItem = prod.Nombre;
            }
        }
        else if (detalle.TipoItem == TipoItemServicio.Servicio && detalle.ServicioId.HasValue)
        {
            var serv = await _context.Servicios.FirstOrDefaultAsync(s => s.Id == detalle.ServicioId.Value);
            if (serv != null)
            {
                incluyeIgv = serv.PrecioIncluyeIgv;
                precioBase = serv.PrecioSugerido;
                nombreItem = serv.Nombre;
            }
        }
        else if (detalle.TipoItem == TipoItemServicio.ManoDeObra || detalle.TipoItem == TipoItemServicio.Terceros)
        {
            // Sin catálogo, se edita en los términos en que se cobró (con IGV si se eligió así)
            // y la referencia es el precio que ya tenía.
            incluyeIgv = detalle.PrecioUnitarioConIgv.HasValue;
            precioBase = PrecioLista.Referencia(detalle.PrecioUnitario, detalle.PrecioUnitarioConIgv);
        }

        if (request.PrecioUnitario.HasValue)
        {
            var nuevoPrecio = request.PrecioUnitario.Value;
            bool precioDifiere = Math.Abs(nuevoPrecio - precioBase) > 0.001m;

            var nuevo = PrecioLista.DeEscrito(
                nuevoPrecio, incluyeIgv, request.TipoAfectacionIgv ?? detalle.TipoAfectacionIgv, parametros.PorcentajeIgv);
            detalle.PrecioUnitario = nuevo.SinIgv;
            detalle.PrecioUnitarioConIgv = nuevo.ConIgv;

            if (precioDifiere)
            {
                if (!puedeModificarPrecios)
                {
                    var claveDetalle = AprobacionService.ClaveDeDetalle(detalle.Id);
                    await AprobacionService.RetirarSolicitudesPendientesPorObjetivoAsync(
                        _context,
                        "OrdenServicio",
                        orden.Id.ToString(),
                        claveDetalle,
                        "Superada automáticamente por nueva modificación de precio del ítem.");

                    orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
                    _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
                    {
                        Id = Guid.NewGuid(),
                        Tipo = "CambioPrecio",
                        Entidad = "OrdenServicio",
                        EntidadId = orden.Id.ToString(),
                        UsuarioSolicitanteId = usuarioId,
                        FechaSolicitud = DateTime.UtcNow,
                        Estado = EstadoAprobacionGerencia.Pendiente,
                        DetalleCambio = $"Actualización de precio en '{nombreItem}': base S/ {precioBase:F2} -> solicitado S/ {nuevoPrecio:F2}",
                        DetalleId = detalle.Id,
                        ClaveObjetivo = AprobacionService.ClaveDeDetalle(detalle.Id),
                        ValorAnterior = precioBase,
                        ValorSolicitado = nuevoPrecio,
                        Motivo = "Modificación de precio de ítem existente en Orden de Servicio",
                        FechaCreacion = DateTime.UtcNow,
                        Activo = true
                    });
                }
                else
                {
                    // Quien puede fijar precios no pide aprobación: lo que se pidió o se
                    // rechazó para este ítem queda superado por su precio.
                    await RetirarSolicitudesDelDetalleAsync(
                        orden,
                        detalle.Id,
                        "Superada: el precio lo fijó un usuario autorizado a modificar precios.");
                    await ReevaluarAprobacionOrdenAsync(orden);
                }
            }
            else
            {
                await ReevaluarAprobacionOrdenAsync(orden);
            }
        }

        if (request.Cantidad.HasValue && request.Cantidad.Value != detalle.Cantidad)
        {
            if (detalle.TipoItem == TipoItemServicio.Repuesto && detalle.ProductoId.HasValue)
            {
                var prod = await _context.Productos.FirstOrDefaultAsync(p => p.Id == detalle.ProductoId.Value);
                if (prod != null)
                {
                    var dif = request.Cantidad.Value - detalle.Cantidad;
                    if (dif > 0)
                    {
                        if (prod.StockActual < dif)
                        {
                            return ServiceResult<DetalleServicioResponse>.Invalid(
                                $"Stock insuficiente para incrementar la cantidad de '{prod.Nombre}'. Disponible: {prod.StockActual}, Requerido adicional: {dif}.");
                        }
                        prod.StockActual -= dif;
                        _context.MovimientosInventario.Add(new MovimientoInventario
                        {
                            ProductoId = prod.Id,
                            Tipo = TipoMovimientoInventario.Salida,
                            Cantidad = dif,
                            Motivo = $"Ajuste por incremento de cantidad en Orden de Servicio #{orden.Id}",
                            OrdenServicioId = orden.Id,
                            FechaCreacion = DateTime.UtcNow,
                            Activo = true
                        });
                    }
                    else if (dif < 0)
                    {
                        var dev = Math.Abs(dif);
                        prod.StockActual += dev;
                        _context.MovimientosInventario.Add(new MovimientoInventario
                        {
                            ProductoId = prod.Id,
                            Tipo = TipoMovimientoInventario.Entrada,
                            Cantidad = dev,
                            Motivo = $"Ajuste por reducción de cantidad en Orden de Servicio #{orden.Id}",
                            OrdenServicioId = orden.Id,
                            FechaCreacion = DateTime.UtcNow,
                            Activo = true
                        });
                    }
                    prod.FechaModificacion = DateTime.UtcNow;
                }
            }
            detalle.Cantidad = request.Cantidad.Value;
        }

        if (!string.IsNullOrWhiteSpace(request.Descripcion))
        {
            detalle.Descripcion = request.Descripcion.Trim();
        }

        var nuevaAfectacion = request.TipoAfectacionIgv is TipoAfectacionIgv pedida && pedida != detalle.TipoAfectacionIgv
            ? pedida
            : (TipoAfectacionIgv?)null;
        var cambiaAfectacion = nuevaAfectacion.HasValue;
        var pasaAGratuita = nuevaAfectacion is TipoAfectacionIgv nueva && nueva.EsGratuita() && !detalle.TipoAfectacionIgv.EsGratuita();

        if (nuevaAfectacion is TipoAfectacionIgv afectacion)
        {
            // Una línea exonerada o inafecta no lleva IGV: el precio escrito pasa a ser la base.
            var escrito = PrecioLista.Referencia(detalle.PrecioUnitario, detalle.PrecioUnitarioConIgv);
            var segunAfectacion = PrecioLista.DeEscrito(
                escrito, incluyeIgv || detalle.PrecioUnitarioConIgv.HasValue, afectacion, parametros.PorcentajeIgv);
            detalle.PrecioUnitario = segunAfectacion.SinIgv;
            detalle.PrecioUnitarioConIgv = segunAfectacion.ConIgv;
            detalle.TipoAfectacionIgv = afectacion;
        }

        var igvVigente = parametros.PorcentajeIgv;
        var (subtotalGravado, igvCalc, totalCalc, porcIgv) =
            CalcularFinanzasLinea(detalle.Cantidad, detalle.PrecioUnitario, detalle.TipoAfectacionIgv, igvVigente, detalle.PrecioUnitarioConIgv);

        detalle.SubtotalGravado = subtotalGravado;
        detalle.MontoIgv = igvCalc;
        detalle.Total = totalCalc;
        detalle.PorcentajeIgvAplicado = porcIgv;
        detalle.FechaModificacion = DateTime.UtcNow;

        if (pasaAGratuita && !puedeModificarPrecios)
        {
            await SolicitarAprobacionLineaGratuitaAsync(orden, detalle, nombreItem, precioBase, usuarioId);
        }
        else if (cambiaAfectacion)
        {
            if (pasaAGratuita)
            {
                await RetirarSolicitudesDelDetalleAsync(
                    orden,
                    detalle.Id,
                    "Superada: la línea la marcó gratuita un usuario autorizado a modificar precios.");
            }

            // Una línea que deja de ser gratuita ya no espera a Gerencia.
            await ReevaluarAprobacionOrdenAsync(orden);
        }

        RecalcularTotalesOrden(orden);
        if (usuarioId.HasValue) orden.ModificadoPorId = usuarioId;
        orden.FechaModificacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        return ServiceResult<DetalleServicioResponse>.Success(MapToDetalleServicioResponse(detalle));
    }

    /// <summary>
    /// Una línea gratuita la marca quien puede modificar precios. Si la marca otro, queda
    /// gratuita y Gerencia la aprueba; si la rechaza, vuelve a cobrarse a su precio de lista.
    /// </summary>
    private async Task SolicitarAprobacionLineaGratuitaAsync(
        OrdenServicio orden, DetalleServicio detalle, string nombreItem, decimal precioDeLista, Guid? usuarioId)
    {
        var clave = AprobacionService.ClaveDeDetalle(detalle.Id);
        await AprobacionService.RetirarSolicitudesPendientesPorObjetivoAsync(
            _context,
            "OrdenServicio",
            orden.Id.ToString(),
            clave,
            "Superada automáticamente: la línea pasó a ser gratuita.");

        orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
        _context.SolicitudesAprobacion.Add(new SolicitudAprobacion
        {
            Id = Guid.NewGuid(),
            Tipo = AprobacionService.TipoLineaGratuita,
            Entidad = "OrdenServicio",
            EntidadId = orden.Id.ToString(),
            UsuarioSolicitanteId = usuarioId,
            FechaSolicitud = DateTime.UtcNow,
            Estado = EstadoAprobacionGerencia.Pendiente,
            DetalleCambio = $"Línea gratuita en '{nombreItem}' ({detalle.TipoAfectacionIgv.Nombre()}): base S/ {precioDeLista:F2} -> solicitado S/ 0.00",
            DetalleId = detalle.Id,
            ClaveObjetivo = clave,
            ValorAnterior = precioDeLista,
            ValorSolicitado = 0m,
            Motivo = "Línea gratuita en Orden de Servicio",
            FechaCreacion = DateTime.UtcNow,
            Activo = true
        });
    }

    public async Task<ServiceResult<OrdenServicioResponse>> CambiarEstadoAsync(
        Guid ordenServicioId,
        CambiarEstadoOrdenServicioRequest request,
        bool esTecnico,
        Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.UsuarioAprobacionGerencia)
            .Include(o => o.Ventas)
                .ThenInclude(v => v.Comprobante)
            .FirstOrDefaultAsync(o => o.Id == ordenServicioId && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (esTecnico && usuarioId.HasValue && orden.TecnicoAsignadoId != usuarioId.Value)
        {
            return ServiceResult<OrdenServicioResponse>.Forbidden(
                "No tiene autorización para cambiar el estado de órdenes asignadas a otro técnico.");
        }

        if (esTecnico && (request.NuevoEstado == EstadoOrdenServicio.Aprobada 
                       || request.NuevoEstado == EstadoOrdenServicio.Entregada 
                       || request.NuevoEstado == EstadoOrdenServicio.Cancelada))
        {
            return ServiceResult<OrdenServicioResponse>.Forbidden(
                "El rol Técnico no está autorizado a realizar la aprobación final, entrega ni cancelación de la orden.");
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"No se puede cambiar el estado de una orden que ya se encuentra en estado terminal '{orden.Estado}'.");
        }

        if (orden.Estado == request.NuevoEstado)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"La orden ya se encuentra en estado '{orden.Estado}'.");
        }

        bool esTransicionValida = (orden.Estado, request.NuevoEstado) switch
        {
            (EstadoOrdenServicio.Abierta, EstadoOrdenServicio.Diagnostico) => true,
            (EstadoOrdenServicio.Abierta, EstadoOrdenServicio.Cancelada)   => true,

            (EstadoOrdenServicio.Diagnostico, EstadoOrdenServicio.Aprobada)  => true,
            (EstadoOrdenServicio.Diagnostico, EstadoOrdenServicio.Cancelada) => true,

            (EstadoOrdenServicio.Aprobada, EstadoOrdenServicio.EnProceso) => true,
            (EstadoOrdenServicio.Aprobada, EstadoOrdenServicio.Cancelada) => true,

            (EstadoOrdenServicio.EnProceso, EstadoOrdenServicio.Lista)     => true,
            (EstadoOrdenServicio.EnProceso, EstadoOrdenServicio.Cancelada) => true,

            (EstadoOrdenServicio.Lista, EstadoOrdenServicio.Entregada) => true,
            (EstadoOrdenServicio.Lista, EstadoOrdenServicio.EnProceso) => true, // Reingreso técnico por ajuste
            (EstadoOrdenServicio.Lista, EstadoOrdenServicio.Cancelada) => true,

            _ => false
        };

        if (!esTransicionValida)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"Transición de estado no permitida de '{orden.Estado}' a '{request.NuevoEstado}'.");
        }

        if (request.NuevoEstado == EstadoOrdenServicio.Aprobada
            || request.NuevoEstado == EstadoOrdenServicio.Entregada
            || request.NuevoEstado == EstadoOrdenServicio.Lista)
        {
            if (request.NuevoEstado == EstadoOrdenServicio.Aprobada)
            {
                if (orden.EstadoPresupuestoCliente == EstadoPresupuestoCliente.Rechazado)
                {
                    return ServiceResult<OrdenServicioResponse>.Invalid(
                        "No se puede aprobar la orden de servicio porque el presupuesto fue rechazado por el cliente.");
                }

                // «Aprobada» es «presupuesto aprobado»: sin la respuesta del cliente no se aprueba.
                if (orden.EstadoPresupuestoCliente != EstadoPresupuestoCliente.Aprobado)
                {
                    return ServiceResult<OrdenServicioResponse>.Invalid(
                        "No se puede aprobar la orden de servicio: falta que el cliente apruebe el presupuesto.");
                }
            }

            if (orden.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Pendiente)
            {
                var accion = request.NuevoEstado switch
                {
                    EstadoOrdenServicio.Aprobada => "aprobar",
                    EstadoOrdenServicio.Entregada => "entregar",
                    EstadoOrdenServicio.Lista => "marcar como lista",
                    _ => "avanzar"
                };
                return ServiceResult<OrdenServicioResponse>.Invalid(
                    $"No se puede {accion} la orden de servicio porque requiere aprobación de Gerencia previa.");
            }

            if (orden.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Rechazado)
            {
                var accion = request.NuevoEstado switch
                {
                    EstadoOrdenServicio.Aprobada => "aprobar",
                    EstadoOrdenServicio.Entregada => "entregar",
                    EstadoOrdenServicio.Lista => "marcar como lista",
                    _ => "avanzar"
                };
                return ServiceResult<OrdenServicioResponse>.Invalid(
                    $"No se puede {accion} la orden de servicio porque la aprobación de Gerencia fue rechazada.");
            }
        }

        var ahora = DateTime.UtcNow;
        var ingresoOrden = IngresoDeOrden(orden);
        DateTime? fechaSalidaTransicion = null;
        DateTime? fechaCierreTransicion = null;

        if (request.NuevoEstado == EstadoOrdenServicio.Entregada)
        {
            fechaSalidaTransicion = request.FechaSalida.HasValue
                ? NormalizarUtc(request.FechaSalida.Value)
                : ahora;
            fechaCierreTransicion = request.FechaCierre.HasValue
                ? NormalizarUtc(request.FechaCierre.Value)
                : ahora;

            var motivoSalida = MotivoFechaSalidaInvalida(fechaSalidaTransicion.Value, ahora, ingresoOrden);
            if (motivoSalida is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoSalida);
            }

            var motivoCierre = MotivoFechaCierreInvalida(fechaCierreTransicion.Value, ahora, ingresoOrden);
            if (motivoCierre is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoCierre);
            }
        }
        else if (request.NuevoEstado == EstadoOrdenServicio.Cancelada)
        {
            if (request.FechaSalida.HasValue)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(
                    "Una orden cancelada no puede registrar fecha real de entrega.");
            }

            fechaCierreTransicion = request.FechaCierre.HasValue
                ? NormalizarUtc(request.FechaCierre.Value)
                : ahora;

            var motivoCierre = MotivoFechaCierreInvalida(fechaCierreTransicion.Value, ahora, ingresoOrden);
            if (motivoCierre is not null)
            {
                return ServiceResult<OrdenServicioResponse>.Invalid(motivoCierre);
            }
        }
        else if (request.FechaSalida.HasValue || request.FechaCierre.HasValue)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La fecha de entrega real o de cierre solo aplica al entregar o cancelar la orden.");
        }

        var estadoAnterior = orden.Estado;

        // Registrar hito en el historial de estados
        _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
        {
            OrdenServicioId = orden.Id,
            EstadoAnterior  = estadoAnterior,
            EstadoNuevo     = request.NuevoEstado,
            UsuarioId       = usuarioId,
            FechaCambio     = ahora,
            Observaciones   = request.Observaciones?.Trim(),
            FechaCreacion   = ahora,
            Activo          = true
        });

        // --- Transición a Cancelada: revertir stock de todos los repuestos activos ---
        if (request.NuevoEstado == EstadoOrdenServicio.Cancelada)
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            try
            {
                var repuestosActivos = await _context.DetallesServicio
                    .Where(d => d.OrdenServicioId == orden.Id && d.Activo && d.ProductoId != null)
                    .ToListAsync();

                var orderedProductIds = repuestosActivos
                    .Select(r => r.ProductoId!.Value)
                    .Distinct()
                    .OrderBy(pId => pId)
                    .ToList();

                // Bloqueo pesimista a nivel de fila (FOR UPDATE) en orden determinista para evitar deadlocks y condiciones de carrera
                foreach (var prodId in orderedProductIds)
                {
                    await _context.Database.ExecuteSqlInterpolatedAsync(
                        $"SELECT \"Id\" FROM \"Productos\" WHERE \"Id\" = {prodId} FOR UPDATE");
                }

                var productos = await _context.Productos
                    .Where(p => orderedProductIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id);

                foreach (var repuesto in repuestosActivos)
                {
                    if (productos.TryGetValue(repuesto.ProductoId!.Value, out var producto))
                    {
                        producto.StockActual += repuesto.Cantidad;
                        producto.FechaModificacion = DateTime.UtcNow;

                        var movimiento = new MovimientoInventario
                        {
                            ProductoId      = producto.Id,
                            Tipo            = TipoMovimientoInventario.Entrada,
                            Cantidad        = repuesto.Cantidad,
                            Motivo          = $"Devolución por cancelación de Orden de Servicio #{orden.Id}",
                            OrdenServicioId = orden.Id,
                            FechaCreacion   = DateTime.UtcNow,
                            Activo          = true
                        };
                        _context.MovimientosInventario.Add(movimiento);
                    }

                    repuesto.Activo = false;
                    repuesto.FechaModificacion = DateTime.UtcNow;
                }

                orden.Estado            = EstadoOrdenServicio.Cancelada;
                orden.FechaCierre       = fechaCierreTransicion ?? ahora;
                orden.FechaModificacion = ahora;

                var solicitudesPendientes = await _context.SolicitudesAprobacion
                    .Where(s => s.Entidad == "OrdenServicio" && s.EntidadId == orden.Id.ToString() && s.Estado == EstadoAprobacionGerencia.Pendiente && s.Activo)
                    .ToListAsync();

                foreach (var sol in solicitudesPendientes)
                {
                    sol.Activo = false;
                    sol.ObservacionesRespuesta = string.IsNullOrWhiteSpace(request.Observaciones)
                        ? "Retirada automáticamente por cancelación de la orden de servicio."
                        : $"Retirada automáticamente por cancelación de la orden de servicio: {request.Observaciones.Trim()}";
                    sol.FechaRespuesta = DateTime.UtcNow;
                    sol.FechaModificacion = DateTime.UtcNow;
                }

                if (orden.EstadoAprobacionGerencia == EstadoAprobacionGerencia.Pendiente)
                {
                    orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.NoAplica;
                }

                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                await _auditoriaService.RegistrarEventoAsync(
                    usuarioId,
                    "CambioEstado",
                    "OrdenServicio",
                    orden.Id.ToString(),
                    new
                    {
                        OrdenServicioId = orden.Id,
                        EstadoAnterior = estadoAnterior.ToString(),
                        EstadoNuevo = request.NuevoEstado.ToString(),
                        FechaCierre = orden.FechaCierre,
                        Observaciones = request.Observaciones?.Trim()
                    });

                return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        // --- Transición a Entregada: fijar fecha real de entrega y fecha de cierre ---
        if (request.NuevoEstado == EstadoOrdenServicio.Entregada)
        {
            orden.Estado            = EstadoOrdenServicio.Entregada;
            orden.FechaSalida       = fechaSalidaTransicion ?? ahora;
            orden.FechaCierre       = fechaCierreTransicion ?? ahora;
            orden.FechaModificacion = ahora;

            await _context.SaveChangesAsync();

            await _auditoriaService.RegistrarEventoAsync(
                usuarioId,
                "CambioEstado",
                "OrdenServicio",
                orden.Id.ToString(),
                new
                {
                    OrdenServicioId = orden.Id,
                    EstadoAnterior = estadoAnterior.ToString(),
                    EstadoNuevo = request.NuevoEstado.ToString(),
                    FechaSalida = orden.FechaSalida,
                    FechaCierre = orden.FechaCierre,
                    Observaciones = request.Observaciones?.Trim()
                });

            return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
        }

        // --- Demás transiciones intermedias (Aprobada, EnProceso, Lista) ---
        orden.Estado            = request.NuevoEstado;
        if (usuarioId.HasValue) orden.ModificadoPorId = usuarioId;
        orden.FechaModificacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "CambioEstado",
            "OrdenServicio",
            orden.Id.ToString(),
            new
            {
                OrdenServicioId = orden.Id,
                EstadoAnterior = estadoAnterior.ToString(),
                EstadoNuevo = request.NuevoEstado.ToString(),
                Observaciones = request.Observaciones?.Trim()
            });

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden, ocultarFinanciero: esTecnico));
    }

    /// <summary>
    /// Avisa al cliente que su presupuesto está listo. Es un paso explícito de
    /// Recepción porque el técnico va agregando ítems de a uno: avisar con el primero
    /// llegaría antes de que la cotización esté completa.
    /// </summary>
    public async Task<ServiceResult<OrdenServicioResponse>> EnviarPresupuestoAsync(Guid id, Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        // Las mismas condiciones en que el cliente puede responder el presupuesto.
        if (orden.Estado != EstadoOrdenServicio.Diagnostico)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El presupuesto se envía mientras la orden está en diagnóstico.");
        }

        if (orden.Total <= 0 && orden.SubtotalGratuito <= 0)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El presupuesto está vacío: agrega los repuestos y servicios antes de enviarlo.");
        }

        if (orden.EstadoPresupuestoCliente == EstadoPresupuestoCliente.Aprobado)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El cliente ya aprobó este presupuesto.");
        }

        if (orden.EstadoAprobacionGerencia is EstadoAprobacionGerencia.Pendiente or EstadoAprobacionGerencia.Rechazado)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("Hay precios sin aprobar por Gerencia: envía el presupuesto cuando estén resueltos.");
        }

        if (!await DetectorNotificaciones.NotificarPresupuestoAsync(_context, orden, CancellationToken.None))
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El cliente todavía no tiene cuenta en el portal: genérale un código en su ficha o avísale por teléfono o WhatsApp.");
        }

        orden.FechaEnvioPresupuesto = DateTime.UtcNow;
        orden.FechaModificacion = DateTime.UtcNow;

        _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
        {
            OrdenServicioId = orden.Id,
            EstadoAnterior  = orden.Estado,
            EstadoNuevo     = orden.Estado,
            UsuarioId       = usuarioId,
            FechaCambio     = DateTime.UtcNow,
            Observaciones   = "Presupuesto enviado al cliente",
            FechaCreacion   = DateTime.UtcNow,
            Activo          = true
        });

        await _context.SaveChangesAsync();

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> AsignarTecnicoAsync(
        Guid id,
        Guid tecnicoId,
        string? observaciones = null,
        Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"No se puede asignar técnico a una orden que se encuentra en estado '{orden.Estado}'.");
        }

        var tecnico = await _userManager.Users
            .FirstOrDefaultAsync(u => u.Id == tecnicoId && u.Activo);

        if (tecnico is null)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El técnico indicado no existe o está inactivo.");
        }

        var esTecnicoRol = await _context.UsuarioRoles
            .Where(ur => ur.UsuarioId == tecnicoId && ur.Rol.Activo)
            .AnyAsync(ur => ur.Rol.Nombre == RolesDefinidos.Tecnico);

        if (!esTecnicoRol)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid("El usuario seleccionado no cuenta con el rol de Técnico.");
        }

        orden.TecnicoAsignadoId = tecnicoId;
        orden.TecnicoAsignado = tecnico;
        orden.FechaModificacion = DateTime.UtcNow;

        var textoAuto = $"Asignación de técnico a {tecnico.NombreCompleto}";
        var observacionHistorial = string.IsNullOrWhiteSpace(observaciones)
            ? textoAuto
            : $"{textoAuto}. {observaciones.Trim()}";

        _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
        {
            OrdenServicioId = orden.Id,
            EstadoAnterior  = orden.Estado,
            EstadoNuevo     = orden.Estado,
            UsuarioId       = usuarioId,
            FechaCambio     = DateTime.UtcNow,
            Observaciones   = observacionHistorial,
            FechaCreacion   = DateTime.UtcNow,
            Activo          = true
        });

        await _context.SaveChangesAsync();

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> ResponderPresupuestoClienteAsync(
        Guid id,
        ResponderPresupuestoClienteRequest request,
        Guid? soloClienteId = null,
        Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Detalles)
            .Include(o => o.UsuarioAprobacionGerencia)
            .Include(o => o.Ventas)
                .ThenInclude(v => v.Comprobante)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        var clienteAsociadoId = orden.ClienteId != Guid.Empty ? orden.ClienteId : orden.Vehiculo?.ClienteId;
        if (soloClienteId.HasValue && clienteAsociadoId != soloClienteId.Value)
        {
            return ServiceResult<OrdenServicioResponse>.Forbidden(
                "No tiene autorización para responder presupuestos de órdenes que no le pertenecen.");
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"No se puede modificar la respuesta de presupuesto en una orden en estado terminal '{orden.Estado}'.");
        }

        // El presupuesto se responde en su etapa y una sola vez: aprobado, ya no cambia,
        // y una orden que pasó de Diagnóstico ya está aprobada o en trabajo.
        if (orden.EstadoPresupuestoCliente == EstadoPresupuestoCliente.Aprobado)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "El presupuesto ya fue aprobado: no se puede volver a responder.");
        }

        if (orden.Estado == EstadoOrdenServicio.Abierta)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La orden todavía no tiene diagnóstico: el presupuesto se responde después.");
        }

        if (orden.Estado != EstadoOrdenServicio.Diagnostico)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "La orden ya pasó la etapa de presupuesto: no se puede volver a responder.");
        }

        if (orden.Total <= 0 && orden.SubtotalGratuito <= 0)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "El presupuesto todavía no tiene trabajos ni repuestos para responder.");
        }

        // Como al enviarlo: el cliente aprueba precios que Gerencia ya resolvió.
        if (request.Estado == EstadoPresupuestoCliente.Aprobado
            && orden.EstadoAprobacionGerencia is EstadoAprobacionGerencia.Pendiente or EstadoAprobacionGerencia.Rechazado)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "Hay precios sin aprobar por Gerencia: el cliente aprueba el presupuesto cuando estén resueltos.");
        }

        orden.EstadoPresupuestoCliente = request.Estado;
        orden.FechaRespuestaCliente = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(request.Observaciones))
        {
            orden.ObservacionesPresupuestoCliente = request.Observaciones.Trim();
        }
        orden.FechaModificacion = DateTime.UtcNow;

        _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
        {
            OrdenServicioId = orden.Id,
            EstadoAnterior  = orden.Estado,
            EstadoNuevo     = orden.Estado,
            UsuarioId       = usuarioId,
            FechaCambio     = DateTime.UtcNow,
            Observaciones   = $"Respuesta de presupuesto del cliente: {request.Estado}. {request.Observaciones}".Trim(),
            FechaCreacion   = DateTime.UtcNow,
            Activo          = true
        });

        // Aprobar el presupuesto es aprobar la orden: pasa sola a «Aprobada». Gerencia ya
        // resolvió sus precios, porque con algo pendiente no se acepta la aprobación.
        var avanzaAAprobada = request.Estado == EstadoPresupuestoCliente.Aprobado;
        if (avanzaAAprobada)
        {
            orden.Estado = EstadoOrdenServicio.Aprobada;
            _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
            {
                OrdenServicioId = orden.Id,
                EstadoAnterior  = EstadoOrdenServicio.Diagnostico,
                EstadoNuevo     = EstadoOrdenServicio.Aprobada,
                UsuarioId       = usuarioId,
                FechaCambio     = DateTime.UtcNow.AddMilliseconds(1),
                Observaciones   = "Presupuesto aprobado",
                FechaCreacion   = DateTime.UtcNow,
                Activo          = true
            });
        }

        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "PresupuestoCliente",
            "OrdenServicio",
            orden.Id.ToString(),
            new
            {
                OrdenServicioId = orden.Id,
                EstadoPresupuestoCliente = request.Estado.ToString(),
                Observaciones = request.Observaciones?.Trim(),
                OrdenAprobada = avanzaAAprobada
            });

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    private const string MensajeOrdenLiquidada =
        "La orden ya está liquidada: anula su venta para cambiar los trabajos o repuestos.";

    private Task<bool> TieneVentaVigenteAsync(Guid ordenId) =>
        _context.Ventas.AnyAsync(v => v.OrdenServicioId == ordenId && v.Activo && v.Estado != EstadoVenta.Anulada);

    public async Task<ServiceResult<OrdenServicioResponse>> SolicitarAprobacionGerenciaAsync(
        Guid id,
        SolicitarAprobacionGerenciaRequest request,
        Guid? usuarioId = null)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Observaciones))
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                "Debe indicar el motivo o justificación para solicitar la aprobación de gerencia.");
        }

        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Detalles)
            .Include(o => o.UsuarioAprobacionGerencia)
            .Include(o => o.Ventas)
                .ThenInclude(v => v.Comprobante)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"No se puede solicitar aprobación de gerencia en una orden en estado terminal '{orden.Estado}'.");
        }

        orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.Pendiente;
        orden.ObservacionesAprobacionGerencia = request.Observaciones.Trim();
        orden.FechaModificacion = DateTime.UtcNow;

        _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
        {
            OrdenServicioId = orden.Id,
            EstadoAnterior  = orden.Estado,
            EstadoNuevo     = orden.Estado,
            UsuarioId       = usuarioId,
            FechaCambio     = DateTime.UtcNow,
            Observaciones   = $"Solicitud de aprobación a Gerencia: {request.Observaciones.Trim()}",
            FechaCreacion   = DateTime.UtcNow,
            Activo          = true
        });

        string? solicitanteNombre = null;
        if (usuarioId.HasValue)
        {
            solicitanteNombre = await _context.Usuarios
                .Where(u => u.Id == usuarioId.Value)
                .Select(u => u.NombreCompleto)
                .FirstOrDefaultAsync();
        }

        await AprobacionService.RetirarSolicitudesPendientesPorObjetivoAsync(
            _context,
            "OrdenServicio",
            orden.Id.ToString(),
            AprobacionService.ClaveEntidadOrdenServicio,
            "Superada automáticamente por nueva solicitud de aprobación de la orden.");

        var solicitud = new SolicitudAprobacion
        {
            Id = Guid.NewGuid(),
            Tipo = "CambioPrecio",
            Entidad = "OrdenServicio",
            EntidadId = orden.Id.ToString(),
            UsuarioSolicitanteId = usuarioId,
            UsuarioSolicitanteNombre = solicitanteNombre,
            FechaSolicitud = DateTime.UtcNow,
            Estado = EstadoAprobacionGerencia.Pendiente,
            DetalleCambio = $"Solicitud de aprobación para OS #{orden.NumeroOrden ?? orden.Id.ToString()}",
            ClaveObjetivo = AprobacionService.ClaveEntidadOrdenServicio,
            ValorAnterior = orden.Total,
            ValorSolicitado = orden.Total,
            Motivo = request.Observaciones.Trim(),
            FechaCreacion = DateTime.UtcNow,
            Activo = true
        };
        _context.SolicitudesAprobacion.Add(solicitud);

        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "SolicitarAprobacionGerencia",
            "OrdenServicio",
            orden.Id.ToString(),
            new
            {
                OrdenServicioId = orden.Id,
                EstadoAprobacionGerencia = "Pendiente",
                Motivo = request.Observaciones.Trim()
            });

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    public async Task<ServiceResult<OrdenServicioResponse>> AprobacionGerenciaAsync(
        Guid id,
        AprobacionGerenciaRequest request,
        Guid? usuarioId = null)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Detalles)
            .Include(o => o.UsuarioAprobacionGerencia)
            .Include(o => o.Ventas)
                .ThenInclude(v => v.Comprobante)
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo);

        if (orden is null)
        {
            return ServiceResult<OrdenServicioResponse>.NotFound();
        }

        if (orden.Estado == EstadoOrdenServicio.Entregada || orden.Estado == EstadoOrdenServicio.Cancelada)
        {
            return ServiceResult<OrdenServicioResponse>.Invalid(
                $"No se puede modificar la aprobación de gerencia en una orden en estado terminal '{orden.Estado}'.");
        }

        Usuario? usuario = null;
        if (usuarioId.HasValue)
        {
            usuario = await _userManager.Users.FirstOrDefaultAsync(u => u.Id == usuarioId.Value && u.Activo);
        }

        orden.EstadoAprobacionGerencia = request.Estado;
        orden.FechaAprobacionGerencia = DateTime.UtcNow;
        orden.UsuarioAprobacionGerenciaId = usuarioId;
        orden.UsuarioAprobacionGerencia = usuario;
        if (!string.IsNullOrWhiteSpace(request.Observaciones))
        {
            orden.ObservacionesAprobacionGerencia = request.Observaciones.Trim();
        }
        orden.FechaModificacion = DateTime.UtcNow;

        _context.HistorialEstadosOrden.Add(new HistorialEstadoOrden
        {
            OrdenServicioId = orden.Id,
            EstadoAnterior  = orden.Estado,
            EstadoNuevo     = orden.Estado,
            UsuarioId       = usuarioId,
            FechaCambio     = DateTime.UtcNow,
            Observaciones   = $"Aprobación de Gerencia: {request.Estado}. {request.Observaciones}".Trim(),
            FechaCreacion   = DateTime.UtcNow,
            Activo          = true
        });

        var solicitudes = await _context.SolicitudesAprobacion
            .Where(s => s.Entidad == "OrdenServicio" && s.EntidadId == id.ToString() && s.Estado == EstadoAprobacionGerencia.Pendiente)
            .ToListAsync();

        foreach (var sol in solicitudes)
        {
            sol.Estado = request.Estado;
            sol.UsuarioAprobadorId = usuarioId;
            sol.FechaRespuesta = DateTime.UtcNow;
            sol.ObservacionesRespuesta = request.Observaciones?.Trim();
            sol.FechaModificacion = DateTime.UtcNow;
        }

        await _context.SaveChangesAsync();

        await _auditoriaService.RegistrarEventoAsync(
            usuarioId,
            "AprobacionGerencia",
            "OrdenServicio",
            orden.Id.ToString(),
            new
            {
                OrdenServicioId = orden.Id,
                EstadoAprobacionGerencia = request.Estado.ToString(),
                Observaciones = request.Observaciones?.Trim()
            });

        return ServiceResult<OrdenServicioResponse>.Success(MapToResponse(orden));
    }

    // --- Lectura del medidor y fechas de la recepción ---

    private static readonly System.Globalization.CultureInfo CulturaPeru = System.Globalization.CultureInfo.GetCultureInfo("es-PE");

    /// <summary>Lectura con que ingresa la unidad, en km u horas según su medidor.</summary>
    private static decimal? LecturaSegunMedidor(TipoMedidor medidor, int? kilometraje, decimal? horasUso, decimal? lecturaGenerica)
    {
        var propia = medidor == TipoMedidor.Kilometraje ? (decimal?)kilometraje : horasUso;
        return propia ?? lecturaGenerica;
    }

    private static decimal? LecturaActualDeUnidad(Vehiculo vehiculo) =>
        vehiculo.LecturaMedidorActual
        ?? (vehiculo.TipoMedidor == TipoMedidor.Kilometraje ? (decimal?)vehiculo.Kilometraje : vehiculo.HorasUso);

    private static string TextoLectura(decimal lectura, TipoMedidor medidor) =>
        medidor == TipoMedidor.Kilometraje
            ? $"{lectura.ToString("N0", CulturaPeru)} km"
            : $"{lectura.ToString("0.#", CulturaPeru)} h";

    /// <summary>
    /// Mayor lectura registrada en las órdenes de la unidad. Con <paramref name="antesDe"/>
    /// solo cuentan las abiertas antes de esa fecha.
    /// </summary>
    private async Task<decimal?> UltimaLecturaDeOrdenesAsync(
        Guid vehiculoId,
        TipoMedidor medidor,
        Guid? excluirOrdenId = null,
        DateTime? antesDe = null)
    {
        var consulta = _context.OrdenesServicio
            .AsNoTracking()
            .Where(o => o.VehiculoId == vehiculoId && o.Activo);

        if (excluirOrdenId.HasValue) consulta = consulta.Where(o => o.Id != excluirOrdenId.Value);
        if (antesDe.HasValue)
        {
            var limiteUtc = NormalizarUtc(antesDe.Value);
            consulta = consulta.Where(o => (o.FechaIngreso.Year > 1900 ? o.FechaIngreso : o.FechaApertura) < limiteUtc);
        }

        var lecturas = await consulta
            .Select(o => new { o.KilometrajeIngreso, o.HorasUsoIngreso, o.LecturaMedidorIngreso })
            .ToListAsync();

        return lecturas
            .Select(l => LecturaSegunMedidor(medidor, l.KilometrajeIngreso, l.HorasUsoIngreso, l.LecturaMedidorIngreso))
            .Where(l => l.HasValue)
            .Max();
    }

    private static string? MotivoLecturaMenor(decimal lectura, decimal? minima, TipoMedidor medidor, string referencia) =>
        minima.HasValue && lectura < minima.Value
            ? $"La lectura del medidor ({TextoLectura(lectura, medidor)}) no puede ser menor que {referencia} ({TextoLectura(minima.Value, medidor)})."
            : null;

    /// <summary>La lectura de la unidad solo avanza: un medidor no retrocede.</summary>
    private static void AvanzarLecturaDeUnidad(Vehiculo vehiculo, decimal lectura)
    {
        var actual = LecturaActualDeUnidad(vehiculo);
        if (actual.HasValue && lectura <= actual.Value) return;

        vehiculo.LecturaMedidorActual = lectura;
        if (vehiculo.TipoMedidor == TipoMedidor.Kilometraje)
            vehiculo.Kilometraje = (int)Math.Round(lectura);
        else
            vehiculo.HorasUso = lectura;
        vehiculo.FechaModificacion = DateTime.UtcNow;
    }

    private static DateTime NormalizarUtc(DateTime fecha) => fecha.Kind switch
    {
        DateTimeKind.Unspecified => DateTime.SpecifyKind(fecha, DateTimeKind.Utc),
        DateTimeKind.Local => fecha.ToUniversalTime(),
        _ => fecha
    };

    private static DateTime TruncarAlMinutoUtc(DateTime fechaUtc)
    {
        var utc = NormalizarUtc(fechaUtc);
        return new DateTime(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Utc);
    }

    /// <summary>
    /// Valida la fecha y hora de ingreso real de la unidad al taller.
    /// Admite fechas pasadas (órdenes históricas), con 5 minutos de tolerancia por desfase de reloj,
    /// y exige coherencia con salida y cierre cuando ya existen.
    /// </summary>
    private static string? MotivoFechaIngresoInvalida(
        DateTime fechaIngresoUtc,
        DateTime ahoraUtc,
        DateTime? fechaSalida = null,
        DateTime? fechaCierre = null)
    {
        if (fechaIngresoUtc.Year <= 1900)
        {
            return "La fecha y hora de ingreso no es válida.";
        }

        if (fechaIngresoUtc > ahoraUtc.AddMinutes(5))
        {
            return "La fecha y hora de ingreso no puede ser futura.";
        }

        var ingresoAlMinuto = TruncarAlMinutoUtc(fechaIngresoUtc);

        if (fechaSalida.HasValue && ingresoAlMinuto > NormalizarUtc(fechaSalida.Value))
        {
            return "La fecha y hora de ingreso no puede ser posterior a la fecha de salida.";
        }

        if (fechaCierre.HasValue && ingresoAlMinuto > NormalizarUtc(fechaCierre.Value))
        {
            return "La fecha y hora de ingreso no puede ser posterior a la fecha de cierre.";
        }

        return null;
    }

    /// <summary>
    /// Valida la fecha y hora real de entrega (FechaSalida). Admite fechas históricas
    /// (por ejemplo, servicio entregado ayer y registrado hoy), rechaza fechas futuras
    /// (con 5 minutos de tolerancia) y exige que no sea anterior al ingreso.
    /// </summary>
    private static string? MotivoFechaSalidaInvalida(
        DateTime fechaSalidaUtc,
        DateTime ahoraUtc,
        DateTime fechaIngresoUtc)
    {
        if (fechaSalidaUtc.Year <= 1900)
        {
            return "La fecha y hora real de entrega no es válida.";
        }

        if (fechaSalidaUtc > ahoraUtc.AddMinutes(5))
        {
            return "La fecha y hora real de entrega no puede ser futura.";
        }

        if (TruncarAlMinutoUtc(fechaSalidaUtc) < TruncarAlMinutoUtc(fechaIngresoUtc))
        {
            return "La fecha y hora real de entrega no puede ser anterior a la fecha de ingreso.";
        }

        return null;
    }

    /// <summary>
    /// Valida la fecha y hora de cierre o cancelación (FechaCierre). Admite fechas históricas,
    /// rechaza fechas futuras (con 5 minutos de tolerancia) y exige que no sea anterior al ingreso.
    /// </summary>
    private static string? MotivoFechaCierreInvalida(
        DateTime fechaCierreUtc,
        DateTime ahoraUtc,
        DateTime fechaIngresoUtc)
    {
        if (fechaCierreUtc.Year <= 1900)
        {
            return "La fecha y hora de cierre no es válida.";
        }

        if (fechaCierreUtc > ahoraUtc.AddMinutes(5))
        {
            return "La fecha y hora de cierre no puede ser futura.";
        }

        if (TruncarAlMinutoUtc(fechaCierreUtc) < TruncarAlMinutoUtc(fechaIngresoUtc))
        {
            return "La fecha y hora de cierre no puede ser anterior a la fecha de ingreso.";
        }

        return null;
    }

    /// <summary>
    /// Ingreso de la unidad al taller. Las órdenes anteriores al formato de
    /// atención pueden no tenerlo: para esas vale la apertura.
    /// </summary>
    private static DateTime IngresoDeOrden(OrdenServicio orden) =>
        orden.FechaIngreso.Year > 1900 ? orden.FechaIngreso : orden.FechaApertura;

    /// <summary>
    /// La entrega estimada no puede quedar antes del ingreso. Se compara por
    /// minuto porque la web y la app eligen la hora sin segundos.
    /// </summary>
    private static string? MotivoEntregaInvalida(DateTime? entrega, DateTime ingreso)
    {
        if (!entrega.HasValue) return null;
        var entregaUtc = NormalizarUtc(entrega.Value);
        var ingresoAlMinuto = TruncarAlMinutoUtc(ingreso);
        return entregaUtc < ingresoAlMinuto
            ? "La fecha estimada de entrega no puede ser anterior al ingreso de la unidad."
            : null;
    }

    /// <summary>
    /// Retira las solicitudes pendientes o rechazadas de un ítem. Una pendiente queda
    /// con el motivo; a una rechazada se le conserva la respuesta de Gerencia.
    /// </summary>
    private async Task RetirarSolicitudesDelDetalleAsync(OrdenServicio orden, Guid detalleId, string motivo)
    {
        var clave = AprobacionService.ClaveDeDetalle(detalleId);
        var solicitudes = await _context.SolicitudesAprobacion
            .Where(s => s.Activo
                && s.Entidad == "OrdenServicio"
                && s.EntidadId == orden.Id.ToString()
                && (s.Estado == EstadoAprobacionGerencia.Pendiente || s.Estado == EstadoAprobacionGerencia.Rechazado))
            .ToListAsync();

        foreach (var solicitud in solicitudes.Where(s => AprobacionService.ObtenerClaveObjetivo(s) == clave))
        {
            solicitud.Activo = false;
            solicitud.FechaModificacion = DateTime.UtcNow;
            if (solicitud.Estado == EstadoAprobacionGerencia.Pendiente)
            {
                solicitud.ObservacionesRespuesta = motivo;
                solicitud.FechaRespuesta = DateTime.UtcNow;
            }
        }
    }

    private async Task ReevaluarAprobacionOrdenAsync(OrdenServicio orden)
    {
        var detallesActivos = orden.Detalles.Where(d => d.Activo).ToList();

        var repuestos = detallesActivos
            .Where(d => d.TipoItem == TipoItemServicio.Repuesto && d.ProductoId.HasValue)
            .ToList();
        var servicios = detallesActivos
            .Where(d => d.TipoItem == TipoItemServicio.Servicio && d.ServicioId.HasValue)
            .ToList();

        var prodIds = repuestos.Select(r => r.ProductoId!.Value).Distinct().ToList();
        var servIds = servicios.Select(s => s.ServicioId!.Value).Distinct().ToList();

        // El precio de lista de hoy, en los términos en que se escribe la línea (con IGV si
        // el repuesto o el servicio lo incluye). Uno en dólares sin tipo de cambio no se puede comparar.
        var parametros = await PrecioLista.ParametrosAsync(_context);
        var prodPrecios = (await _context.Productos.Where(p => prodIds.Contains(p.Id)).ToListAsync())
            .Select(p => (p.Id, Lista: PrecioLista.Calcular(p, parametros.TipoCambio, parametros.PorcentajeIgv)))
            .Where(x => x.Lista.HasValue)
            .ToDictionary(x => x.Id, x => x.Lista!.Value.Referencia);

        var servPrecios = await _context.Servicios
            .Where(s => servIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.PrecioSugerido);

        var prodNombres = await _context.Productos
            .Where(p => prodIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, p => p.Nombre);

        var servNombres = await _context.Servicios
            .Where(s => servIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Nombre);

        var detallesConPrecioModificado = new HashSet<Guid>();
        var itemsConPrecioModificado = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in repuestos)
        {
            if (prodPrecios.TryGetValue(r.ProductoId!.Value, out var basePrice)
                && Math.Abs(PrecioLista.Referencia(r.PrecioUnitario, r.PrecioUnitarioConIgv) - basePrice) > 0.001m)
            {
                detallesConPrecioModificado.Add(r.Id);
                if (prodNombres.TryGetValue(r.ProductoId!.Value, out var nombre))
                {
                    itemsConPrecioModificado.Add(nombre.Trim().ToLowerInvariant());
                }
            }
        }

        foreach (var s in servicios)
        {
            if (servPrecios.TryGetValue(s.ServicioId!.Value, out var basePrice)
                && Math.Abs(PrecioLista.Referencia(s.PrecioUnitario, s.PrecioUnitarioConIgv) - basePrice) > 0.001m)
            {
                detallesConPrecioModificado.Add(s.Id);
                if (servNombres.TryGetValue(s.ServicioId!.Value, out var nombre))
                {
                    itemsConPrecioModificado.Add(nombre.Trim().ToLowerInvariant());
                }
            }
        }

        // Una línea gratuita espera a Gerencia mientras siga gratuita, aunque tenga el precio de lista.
        foreach (var gratuita in detallesActivos.Where(d => d.TipoAfectacionIgv.EsGratuita()))
        {
            detallesConPrecioModificado.Add(gratuita.Id);
        }

        var solicitudesActivas = await _context.SolicitudesAprobacion
            .Where(s => s.Entidad == "OrdenServicio" && s.EntidadId == orden.Id.ToString() && s.Activo)
            .ToListAsync();

        var manoDeObraYTerceros = detallesActivos
            .Where(d => d.TipoItem == TipoItemServicio.ManoDeObra || d.TipoItem == TipoItemServicio.Terceros)
            .ToList();

        if (solicitudesActivas.Count > 0)
        {
            foreach (var sol in solicitudesActivas)
            {
                var dId = AprobacionService.ObtenerDetalleId(sol);
                if (dId.HasValue)
                {
                    var dItem = manoDeObraYTerceros.FirstOrDefault(m => m.Id == dId.Value);
                    if (dItem != null && sol.ValorAnterior.HasValue
                        && Math.Abs(PrecioLista.Referencia(dItem.PrecioUnitario, dItem.PrecioUnitarioConIgv) - sol.ValorAnterior.Value) > 0.001m)
                    {
                        detallesConPrecioModificado.Add(dItem.Id);
                        if (!string.IsNullOrWhiteSpace(dItem.Descripcion))
                        {
                            itemsConPrecioModificado.Add(dItem.Descripcion.Trim().ToLowerInvariant());
                        }
                    }
                }
                else if (sol.ValorAnterior.HasValue && sol.ValorSolicitado.HasValue)
                {
                    var itemCorrespondiente = manoDeObraYTerceros
                        .FirstOrDefault(m => Math.Abs(PrecioLista.Referencia(m.PrecioUnitario, m.PrecioUnitarioConIgv) - sol.ValorSolicitado.Value) < 0.001m);

                    if (itemCorrespondiente != null
                        && Math.Abs(PrecioLista.Referencia(itemCorrespondiente.PrecioUnitario, itemCorrespondiente.PrecioUnitarioConIgv) - sol.ValorAnterior.Value) > 0.001m)
                    {
                        detallesConPrecioModificado.Add(itemCorrespondiente.Id);
                        var nombreMo = AprobacionService.ObtenerNombreItem(sol);
                        if (!string.IsNullOrEmpty(nombreMo))
                        {
                            itemsConPrecioModificado.Add(nombreMo);
                        }
                    }
                }
            }
        }

        // Retirar solicitudes pendientes ÚNICAMENTE de ítems que ya no están modificados o fueron eliminados.
        // NUNCA retirar solicitudes genéricas de la orden (ENTIDAD_ORDENSERVICIO) al corregir o revertir ítems.
        // Una rechazada de un ítem que volvió al precio de lista también se retira: si no,
        // volvería a bloquear la orden cuando Gerencia resuelva otra solicitud. Se le
        // conserva la respuesta de Gerencia.
        foreach (var sol in solicitudesActivas.Where(s =>
                     s.Estado == EstadoAprobacionGerencia.Rechazado
                     && AprobacionService.ObtenerDetalleId(s) is Guid rechazadoId
                     && !detallesConPrecioModificado.Contains(rechazadoId)))
        {
            sol.Activo = false;
            sol.FechaModificacion = DateTime.UtcNow;
        }

        foreach (var sol in solicitudesActivas.Where(s => s.Estado == EstadoAprobacionGerencia.Pendiente))
        {
            var dId = AprobacionService.ObtenerDetalleId(sol);
            if (dId.HasValue)
            {
                if (!detallesConPrecioModificado.Contains(dId.Value))
                {
                    sol.Activo = false;
                    sol.ObservacionesRespuesta = "Retirada automáticamente por eliminación o reversión del ítem modificado.";
                    sol.FechaRespuesta = DateTime.UtcNow;
                    sol.FechaModificacion = DateTime.UtcNow;
                }
            }
            else
            {
                var item = AprobacionService.ObtenerNombreItem(sol);
                if (item != null)
                {
                    if (!itemsConPrecioModificado.Contains(item))
                    {
                        sol.Activo = false;
                        sol.ObservacionesRespuesta = "Retirada automáticamente por eliminación o reversión del ítem modificado.";
                        sol.FechaRespuesta = DateTime.UtcNow;
                        sol.FechaModificacion = DateTime.UtcNow;
                    }
                }
                // Las solicitudes genéricas de la orden no tienen dId ni item: permanecen activas.
            }
        }

        // Filtrar solicitudes relevantes para el estado agregado
        var solicitudesRelevantes = solicitudesActivas
            .Where(s =>
            {
                if (!s.Activo) return false;
                var dId = AprobacionService.ObtenerDetalleId(s);
                if (dId.HasValue)
                {
                    // Una solicitud de un ítem cuenta mientras el ítem siga con un precio
                    // fuera de lista: volver al de lista libera la orden aunque Gerencia
                    // lo hubiera rechazado.
                    return detallesConPrecioModificado.Contains(dId.Value);
                }
                var item = AprobacionService.ObtenerNombreItem(s);
                if (item != null)
                {
                    return itemsConPrecioModificado.Contains(item) ||
                           detallesActivos.Any(d => (d.Descripcion ?? "").Trim().Equals(item, StringComparison.OrdinalIgnoreCase));
                }
                // Solicitud genérica de la orden (ENTIDAD_ORDENSERVICIO o global): siempre relevante mientras esté activa
                return true;
            })
            .ToList();

        if (solicitudesRelevantes.Count == 0)
        {
            if (orden.EstadoAprobacionGerencia is EstadoAprobacionGerencia.Pendiente or EstadoAprobacionGerencia.Rechazado)
            {
                orden.EstadoAprobacionGerencia = EstadoAprobacionGerencia.NoAplica;
                orden.ObservacionesAprobacionGerencia = null;
            }
        }
        else
        {
            orden.EstadoAprobacionGerencia = AprobacionService.CalcularEstadoAgregado(solicitudesRelevantes);
        }
    }

    internal static void RecalcularTotalesOrden(OrdenServicio orden)
    {
        var detallesActivos = orden.Detalles
            .Where(d => d.Activo)
            .DistinctBy(d => d.Id)
            .ToList();
        orden.SubtotalGravado = decimal.Round(
            detallesActivos.Where(d => d.TipoAfectacionIgv == TipoAfectacionIgv.Gravado).Sum(d => d.SubtotalGravado),
            2, MidpointRounding.AwayFromZero);
        orden.SubtotalExonerado = decimal.Round(
            detallesActivos.Where(d => d.TipoAfectacionIgv == TipoAfectacionIgv.Exonerado).Sum(d => d.Total),
            2, MidpointRounding.AwayFromZero);
        orden.SubtotalInafecto = decimal.Round(
            detallesActivos.Where(d => d.TipoAfectacionIgv == TipoAfectacionIgv.Inafecto).Sum(d => d.Total),
            2, MidpointRounding.AwayFromZero);
        orden.SubtotalGratuito = decimal.Round(
            detallesActivos.Sum(d => d.ValorReferencial),
            2, MidpointRounding.AwayFromZero);
        orden.MontoIgv = decimal.Round(
            detallesActivos.Sum(d => d.MontoIgv),
            2, MidpointRounding.AwayFromZero);
        orden.Total = decimal.Round(
            detallesActivos.Sum(d => d.Total),
            2, MidpointRounding.AwayFromZero);
    }

    /// <param name="precioUnitarioConIgv">
    /// El precio con IGV cuando se cobra así: el total sale de él y la base se separa, para
    /// que S/ 10,00 cobre S/ 10,00 y no S/ 9,99 por redondear la base primero.
    /// </param>
    /// <remarks>
    /// Una línea gratuita no se cobra: base, IGV y total quedan en 0. Guarda el IGV vigente
    /// para que su valor de referencia salga en los términos en que se habría cobrado.
    /// </remarks>
    internal static (decimal SubtotalGravado, decimal MontoIgv, decimal Total, decimal PorcentajeIgvAplicado) CalcularFinanzasLinea(
        int cantidad, decimal precioUnitario, TipoAfectacionIgv tipoAfectacion, decimal porcentajeIgvVigente,
        decimal? precioUnitarioConIgv = null)
    {
        if (tipoAfectacion.EsGratuita())
        {
            return (0m, 0m, 0m, porcentajeIgvVigente);
        }

        if (precioUnitarioConIgv is decimal conIgv && tipoAfectacion == TipoAfectacionIgv.Gravado)
        {
            var totalConIgv = decimal.Round(cantidad * conIgv, 2, MidpointRounding.AwayFromZero);
            var baseImponible = PrecioLista.QuitarIgv(totalConIgv, porcentajeIgvVigente);
            return (baseImponible, totalConIgv - baseImponible, totalConIgv, porcentajeIgvVigente);
        }

        decimal subtotalBruto = decimal.Round(cantidad * precioUnitario, 2, MidpointRounding.AwayFromZero);

        if (tipoAfectacion == TipoAfectacionIgv.Gravado)
        {
            decimal montoIgv = decimal.Round(subtotalBruto * (porcentajeIgvVigente / 100m), 2, MidpointRounding.AwayFromZero);
            decimal total = decimal.Round(subtotalBruto + montoIgv, 2, MidpointRounding.AwayFromZero);
            return (subtotalBruto, montoIgv, total, porcentajeIgvVigente);
        }
        else
        {
            return (0m, 0m, subtotalBruto, 0m);
        }
    }

    private static DetalleServicioResponse MapToDetalleServicioResponse(DetalleServicio d, bool ocultarCostos = false)
    {
        return new DetalleServicioResponse(
            d.Id,
            d.ProductoId,
            d.Producto?.Codigo,
            d.Descripcion,
            d.Cantidad,
            d.PrecioUnitario,
            d.TipoAfectacionIgv.EsGratuita() ? 0m
                : d.PrecioUnitarioConIgv.HasValue ? d.SubtotalGravado : d.Cantidad * d.PrecioUnitario,
            d.TipoItem == TipoItemServicio.Repuesto || d.ProductoId.HasValue,
            d.ServicioId,
            d.Servicio?.Nombre,
            d.TipoItem,
            d.TipoItem.ToString(),
            ocultarCostos ? 0m : d.CostoUnitarioHistorico,
            d.TipoAfectacionIgv,
            d.TipoAfectacionIgv.ToString(),
            d.SubtotalGravado,
            d.PorcentajeIgvAplicado,
            d.MontoIgv,
            d.Total,
            d.PrecioUnitarioConIgv,
            d.ValorReferencial);
    }

    /// <summary>Una orden con todo gratuito no tiene nada que cobrar: queda pagada.</summary>
    private static string EstadoPagoOrden(decimal total, decimal subtotalGratuito, decimal totalPagado, decimal saldo) =>
        saldo == 0m && (total > 0m || subtotalGratuito > 0m) ? "Pagado" : (totalPagado > 0m ? "Parcial" : "Pendiente");

    private static string DeterminarTipoMedidor(Vehiculo? vehiculo)
    {
        if (vehiculo is null) return "Km";
        if (vehiculo.TipoMedidor == TipoMedidor.Horas
            || vehiculo.TipoUnidad == TipoUnidad.MotoAcuatica
            || vehiculo.TipoUnidad == TipoUnidad.MotorFueraDeBorda
            || vehiculo.TipoUnidad == TipoUnidad.Generador)
            return "Horas";
        return "Km";
    }

    private static OrdenServicioResponse MapToResponse(OrdenServicio orden, bool ocultarFinanciero = false)
    {
        var primeraVenta = ocultarFinanciero
            ? null
            : orden.Ventas?.FirstOrDefault(v => v.Activo && v.Estado != EstadoVenta.Anulada);
        var comprobanteTexto = primeraVenta?.Comprobante != null
            ? $"{primeraVenta.Comprobante.Serie}-{primeraVenta.Comprobante.Numero}"
            : null;

        var clienteNombre = orden.Cliente != null
            ? orden.Cliente.NombreCompleto
            : (orden.Vehiculo?.Cliente?.NombreCompleto ?? string.Empty);

        var clienteId = orden.ClienteId != Guid.Empty
            ? orden.ClienteId
            : (orden.Vehiculo?.ClienteId ?? Guid.Empty);

        var ventaConDescuento = primeraVenta is { MontoDescuento: > 0m } ? primeraVenta : null;
        var totalACobrar = ventaConDescuento?.Total ?? orden.Total;
        var totalPagado = ocultarFinanciero ? 0m : (orden.Pagos?.Where(p => p.Activo).Sum(p => p.Monto) ?? 0m);
        var saldo = ocultarFinanciero ? orden.Total : Math.Max(0m, totalACobrar - totalPagado);
        var estadoPago = ocultarFinanciero ? "Pendiente" : EstadoPagoOrden(totalACobrar, orden.SubtotalGratuito, totalPagado, saldo);

        return new OrdenServicioResponse(
            orden.Id,
            orden.VehiculoId,
            orden.Vehiculo?.Placa,
            orden.Vehiculo?.Marca ?? string.Empty,
            orden.Vehiculo?.Modelo ?? string.Empty,
            clienteId,
            clienteNombre,
            orden.TecnicoAsignadoId,
            orden.TecnicoAsignado?.NombreCompleto,
            orden.Estado.ToString(),
            (int)orden.Estado,
            orden.FechaApertura,
            orden.FechaCierre,
            orden.Diagnostico,
            orden.Observaciones,
            orden.Activo,
            orden.NumeroOrden,
            orden.FechaIngreso,
            orden.FechaEstimadaEntrega,
            orden.FechaSalida,
            orden.MotivoFalla,
            orden.Solucion,
            orden.TipoAtencion.ToString(),
            (int)orden.TipoAtencion,
            orden.ModalidadAtencion.ToString(),
            (int)orden.ModalidadAtencion,
            orden.TipoFalla?.ToString(),
            orden.TipoFalla.HasValue ? (int)orden.TipoFalla.Value : null,
            orden.KilometrajeIngreso,
            orden.HorasUsoIngreso,
            orden.LecturaMedidorIngreso,
            orden.SubtotalGravado,
            orden.SubtotalExonerado,
            orden.SubtotalInafecto,
            orden.MontoIgv,
            orden.Total,
            (int)orden.EstadoPresupuestoCliente,
            orden.EstadoPresupuestoCliente.ToString(),
            orden.FechaRespuestaCliente,
            orden.ObservacionesPresupuestoCliente,
            (int)orden.EstadoAprobacionGerencia,
            orden.EstadoAprobacionGerencia.ToString(),
            orden.FechaAprobacionGerencia,
            orden.UsuarioAprobacionGerenciaId,
            orden.UsuarioAprobacionGerencia?.NombreCompleto,
            orden.ObservacionesAprobacionGerencia,
            primeraVenta?.Id,
            comprobanteTexto,
            DeterminarTipoMedidor(orden.Vehiculo),
            totalPagado,
            saldo,
            estadoPago,
            orden.FechaEnvioPresupuesto,
            TiposAtencionOrden.DeLaOrden(orden).Select(tipo => (int)tipo).ToList(),
            orden.SubtotalGratuito,
            orden.ReportarAYamaha,
            orden.FechaCreacion,
            ventaConDescuento?.MontoDescuento ?? 0m,
            ventaConDescuento?.Total);
    }

    private static OrdenServicioDetalleResponse MapToDetalleResponse(OrdenServicio orden, bool ocultarFinanciero = false)
    {
        var detalles = orden.Detalles
            .Where(d => d.Activo)
            .OrderBy(d => d.FechaCreacion)
            .Select(d => MapToDetalleServicioResponse(d, ocultarCostos: ocultarFinanciero))
            .ToList();

        var historial = orden.HistorialEstados?
            .Where(h => h.Activo)
            .OrderBy(h => h.FechaCambio)
            .Select(h => new HistorialEstadoOrdenResponse(
                h.Id,
                h.OrdenServicioId,
                h.EstadoAnterior != null ? h.EstadoAnterior.ToString() : null,
                h.EstadoAnterior.HasValue ? (int)h.EstadoAnterior.Value : null,
                h.EstadoNuevo.ToString(),
                (int)h.EstadoNuevo,
                h.UsuarioId,
                h.Usuario != null ? h.Usuario.NombreCompleto : null,
                h.FechaCambio,
                h.Observaciones))
            .ToList() ?? new List<HistorialEstadoOrdenResponse>();

        var total = orden.Total > 0 ? orden.Total : detalles.Sum(d => d.Total);

        var primeraVenta = ocultarFinanciero
            ? null
            : orden.Ventas?.FirstOrDefault(v => v.Activo && v.Estado != EstadoVenta.Anulada);
        var comprobanteTexto = primeraVenta?.Comprobante != null
            ? $"{primeraVenta.Comprobante.Serie}-{primeraVenta.Comprobante.Numero}"
            : null;

        var clienteNombre = orden.Cliente != null
            ? orden.Cliente.NombreCompleto
            : (orden.Vehiculo?.Cliente?.NombreCompleto ?? string.Empty);

        var clienteId = orden.ClienteId != Guid.Empty
            ? orden.ClienteId
            : (orden.Vehiculo?.ClienteId ?? Guid.Empty);

        var clienteTelefono = orden.Cliente?.Telefono ?? orden.Vehiculo?.Cliente?.Telefono;
        var clienteDocumento = orden.Cliente?.DocumentoIdentidad ?? orden.Vehiculo?.Cliente?.DocumentoIdentidad;

        var ventaConDescuento = primeraVenta is { MontoDescuento: > 0m } ? primeraVenta : null;
        var totalACobrar = ventaConDescuento?.Total ?? total;
        var totalPagado = ocultarFinanciero ? 0m : (orden.Pagos?.Where(p => p.Activo).Sum(p => p.Monto) ?? 0m);
        var saldo = ocultarFinanciero ? total : Math.Max(0m, totalACobrar - totalPagado);
        var estadoPago = ocultarFinanciero ? "Pendiente" : EstadoPagoOrden(totalACobrar, orden.SubtotalGratuito, totalPagado, saldo);

        var pagos = ocultarFinanciero
            ? new List<PagoResponse>()
            : orden.Pagos?
                .Where(p => p.Activo)
                .OrderBy(p => p.Fecha)
                .Select(p => new PagoResponse(
                    p.Id,
                    p.Monto,
                    p.MetodoPagoId,
                    p.MetodoPago?.Nombre ?? string.Empty,
                    p.MetodoPago?.Codigo ?? string.Empty,
                    p.Fecha,
                    p.Referencia,
                    p.EsAnticipo,
                    p.VentaId,
                    p.OrdenServicioId,
                    p.UsuarioId,
                    p.Usuario?.NombreCompleto,
                    p.Observaciones,
                    p.Activo))
                .ToList();

        return new OrdenServicioDetalleResponse(
            orden.Id,
            orden.VehiculoId,
            orden.Vehiculo?.Placa,
            orden.Vehiculo?.Marca ?? string.Empty,
            orden.Vehiculo?.Modelo ?? string.Empty,
            orden.Vehiculo?.Anio,
            orden.Vehiculo?.Kilometraje,
            orden.Vehiculo?.Color,
            clienteId,
            clienteNombre,
            clienteTelefono,
            clienteDocumento,
            orden.TecnicoAsignadoId,
            orden.TecnicoAsignado?.NombreCompleto,
            orden.Estado.ToString(),
            (int)orden.Estado,
            orden.FechaApertura,
            orden.FechaCierre,
            orden.Diagnostico,
            orden.Observaciones,
            orden.Activo,
            detalles,
            total,
            orden.NumeroOrden,
            orden.FechaIngreso,
            orden.FechaEstimadaEntrega,
            orden.FechaSalida,
            orden.MotivoFalla,
            orden.Solucion,
            orden.TipoAtencion.ToString(),
            (int)orden.TipoAtencion,
            orden.ModalidadAtencion.ToString(),
            (int)orden.ModalidadAtencion,
            orden.TipoFalla?.ToString(),
            orden.TipoFalla.HasValue ? (int)orden.TipoFalla.Value : null,
            orden.KilometrajeIngreso,
            orden.HorasUsoIngreso,
            orden.LecturaMedidorIngreso,
            orden.SubtotalGravado,
            orden.SubtotalExonerado,
            orden.SubtotalInafecto,
            orden.MontoIgv,
            (int)orden.EstadoPresupuestoCliente,
            orden.EstadoPresupuestoCliente.ToString(),
            orden.FechaRespuestaCliente,
            orden.ObservacionesPresupuestoCliente,
            (int)orden.EstadoAprobacionGerencia,
            orden.EstadoAprobacionGerencia.ToString(),
            orden.FechaAprobacionGerencia,
            orden.UsuarioAprobacionGerenciaId,
            orden.UsuarioAprobacionGerencia?.NombreCompleto,
            orden.ObservacionesAprobacionGerencia,
            orden.Vehiculo?.TipoUnidad.ToString(),
            orden.Vehiculo?.NumeroSerieVIN,
            orden.Vehiculo?.NumeroMotor,
            historial,
            primeraVenta?.Id,
            comprobanteTexto,
            DeterminarTipoMedidor(orden.Vehiculo),
            totalPagado,
            saldo,
            estadoPago,
             pagos,
            orden.FechaEnvioPresupuesto,
            TiposAtencionOrden.DeLaOrden(orden).Select(tipo => (int)tipo).ToList(),
            orden.SubtotalGratuito,
            orden.ReportarAYamaha,
            orden.FechaCreacion,
            ventaConDescuento?.MontoDescuento ?? 0m,
            ventaConDescuento?.MontoDescuentoBase ?? 0m,
            ventaConDescuento?.MontoDescuentoIgv ?? 0m,
            ventaConDescuento?.MontoIgv,
            ventaConDescuento?.Total);
    }

    public async Task<ServiceResult<FormatoAtencionResponse>> GenerarFormatoAtencionAsync(
        Guid id,
        Guid? soloTecnicoId = null,
        Guid? soloClienteId = null,
        CancellationToken ct = default)
    {
        var orden = await _context.OrdenesServicio
            .Include(o => o.Vehiculo)
                .ThenInclude(v => v.Cliente)
            .Include(o => o.Cliente)
            .Include(o => o.TecnicoAsignado)
            .Include(o => o.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Producto)
            .Include(o => o.Detalles.Where(d => d.Activo))
                .ThenInclude(d => d.Servicio)
            .Include(o => o.Pagos.Where(p => p.Activo))
            .FirstOrDefaultAsync(o => o.Id == id && o.Activo, ct);

        if (orden is null)
        {
            return ServiceResult<FormatoAtencionResponse>.NotFound();
        }

        if (soloTecnicoId.HasValue && orden.TecnicoAsignadoId != soloTecnicoId.Value)
        {
            return ServiceResult<FormatoAtencionResponse>.NotFound();
        }

        var clienteAsociadoId = orden.ClienteId != Guid.Empty ? orden.ClienteId : orden.Vehiculo?.ClienteId ?? Guid.Empty;
        if (soloClienteId.HasValue && clienteAsociadoId != soloClienteId.Value)
        {
            return ServiceResult<FormatoAtencionResponse>.NotFound();
        }

        var empresa = await _context.ConfiguracionesEmpresa.AsNoTracking().FirstOrDefaultAsync(ct);
        var nombreTaller = !string.IsNullOrWhiteSpace(empresa?.NombreEmpresa) ? empresa.NombreEmpresa : "Team Benavides";
        var razonSocial = !string.IsNullOrWhiteSpace(empresa?.RazonSocial) ? empresa.RazonSocial : "Team Benavides S.R.L.";
        // Sin configuración, el formato sale sin esos datos: un RUC o una dirección de
        // ejemplo en un documento que firma el cliente es peor que dejarlos vacíos.
        var ruc = string.IsNullOrWhiteSpace(empresa?.Ruc) ? null : empresa.Ruc;
        var direccion = string.IsNullOrWhiteSpace(empresa?.Direccion) ? null : empresa.Direccion;
        var telefono = string.IsNullOrWhiteSpace(empresa?.Telefono) ? null : empresa.Telefono;
        var email = string.IsNullOrWhiteSpace(empresa?.Email) ? null : empresa.Email;
        var porcentajeIgv = empresa?.PorcentajeIgv ?? 18.00m;

        var empresaDto = new FormatoAtencionTallerDto(
            nombreTaller,
            razonSocial,
            ruc,
            direccion,
            telefono,
            email);

        var cliente = orden.Cliente ?? orden.Vehiculo?.Cliente;
        var clienteDto = new FormatoAtencionClienteDto(
            cliente?.Id ?? Guid.Empty,
            cliente?.NombreCompleto ?? "Cliente no registrado",
            cliente?.RazonSocial,
            cliente?.TipoDocumento?.ToString(),
            cliente?.NumeroDocumento ?? cliente?.DocumentoIdentidad,
            cliente?.Telefono,
            cliente?.Email,
            cliente?.Direccion);

        var vehiculo = orden.Vehiculo;
        var tipoMedidorStr = DeterminarTipoMedidor(vehiculo);
        decimal? lecturaIngreso = orden.LecturaMedidorIngreso
            ?? (tipoMedidorStr == "Horas" ? orden.HorasUsoIngreso : orden.KilometrajeIngreso);
        decimal? lecturaActual = vehiculo?.LecturaMedidorActual
            ?? (tipoMedidorStr == "Horas" ? vehiculo?.HorasUso : vehiculo?.Kilometraje);

        var unidadDto = new FormatoAtencionUnidadDto(
            vehiculo?.Id ?? Guid.Empty,
            vehiculo?.TipoUnidad.ToString() ?? "Motocicleta",
            vehiculo?.Marca ?? string.Empty,
            vehiculo?.Modelo ?? string.Empty,
            vehiculo?.Anio,
            vehiculo?.Placa,
            vehiculo?.NumeroSerieVIN,
            vehiculo?.NumeroMotor,
            vehiculo?.Color,
            tipoMedidorStr,
            lecturaIngreso,
            lecturaActual);

        var ordenDto = new FormatoAtencionOrdenDto(
            orden.Id,
            orden.NumeroOrden ?? $"OS-{orden.Id.ToString()[..8].ToUpper()}",
            (int)orden.Estado,
            orden.Estado.ToString(),
            orden.FechaIngreso,
            orden.FechaEstimadaEntrega,
            orden.FechaSalida,
            orden.TipoAtencion.ToString(),
            orden.ModalidadAtencion.ToString(),
            orden.TipoFalla?.ToString(),
            TiposAtencionOrden.DeLaOrden(orden).Select(tipo => tipo.ToString()).ToList());

        var trabajoDto = new FormatoAtencionTrabajoDto(
            orden.MotivoFalla,
            orden.Diagnostico,
            orden.Solucion,
            orden.Observaciones,
            orden.TecnicoAsignado?.NombreCompleto,
            orden.TecnicoAsignado?.Email);

        var itemsDto = orden.Detalles
            .Where(d => d.Activo)
            .OrderBy(d => d.TipoItem)
            .ThenBy(d => d.FechaCreacion)
            .Select(d => new FormatoAtencionItemDto(
                d.Id,
                d.TipoItem,
                d.TipoItem.ToString(),
                d.Descripcion,
                d.Cantidad,
                d.PrecioUnitario,
                d.Total,
                d.TipoAfectacionIgv.ToString(),
                d.TipoAfectacionIgv.EsGratuita(),
                d.ValorReferencial))
            .ToList();

        var ocultarFinanciero = soloTecnicoId.HasValue;
        var totalPagado = ocultarFinanciero ? 0m : orden.Pagos.Where(p => p.Activo).Sum(p => p.Monto);
        var saldo = ocultarFinanciero ? orden.Total : Math.Max(0m, orden.Total - totalPagado);

        var financieroDto = new FormatoAtencionFinancieroDto(
            orden.SubtotalGravado,
            orden.SubtotalExonerado,
            orden.SubtotalInafecto,
            orden.MontoIgv,
            orden.Total,
            totalPagado,
            saldo,
            porcentajeIgv,
            "PEN",
            orden.SubtotalGratuito);

        var response = new FormatoAtencionResponse(
            empresaDto,
            ordenDto,
            clienteDto,
            unidadDto,
            trabajoDto,
            itemsDto,
            financieroDto,
            DateTime.UtcNow);

        return ServiceResult<FormatoAtencionResponse>.Success(response);
    }
}

using System.Globalization;
using System.Text;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Clientes;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CRMTeamBenavides.Api.Services;

public class ClienteService : IClienteService
{
    private readonly ApplicationDbContext _context;

    public ClienteService(ApplicationDbContext context)
    {
        _context = context;
    }

    public async Task<List<ClienteResponse>> GetAllAsync(Guid? soloClienteId = null, string? busqueda = null)
    {
        var query = _context.Clientes
            .AsNoTracking()
            .Where(c => c.Activo);

        if (soloClienteId.HasValue)
        {
            query = query.Where(c => c.Id == soloClienteId.Value);
        }

        var clientes = await query
            .OrderBy(c => c.NombreCompleto)
            .ToListAsync();

        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            clientes = clientes
                .Where(c => CoincideBusqueda(c, busqueda))
                .ToList();
        }

        return clientes.Select(MapToResponse).ToList();
    }

    internal static bool CoincideBusqueda(Cliente cliente, string busqueda)
    {
        var tokens = NormalizarParaBusqueda(busqueda)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return true;
        }

        var campos = new[]
        {
            cliente.NumeroDocumento,
            cliente.DocumentoIdentidad,
            cliente.NombreCompleto,
            cliente.RazonSocial,
            cliente.Nombres,
            cliente.ApellidoPaterno,
            cliente.ApellidoMaterno,
            cliente.Telefono
        };

        var textosNormalizados = campos
            .Where(valor => !string.IsNullOrWhiteSpace(valor))
            .Select(NormalizarParaBusqueda!)
            .ToArray();

        var docSinSeparadores = NormalizarSoloAlfanumerico(cliente.NumeroDocumento ?? cliente.DocumentoIdentidad);

        foreach (var token in tokens)
        {
            var tokenAlfanumerico = NormalizarSoloAlfanumerico(token);
            var coincideEnTexto = textosNormalizados.Any(texto => texto.Contains(token, StringComparison.Ordinal));
            var coincideEnDoc = tokenAlfanumerico.Length > 0
                && docSinSeparadores.Contains(tokenAlfanumerico, StringComparison.Ordinal);

            if (!coincideEnTexto && !coincideEnDoc)
            {
                return false;
            }
        }

        return true;
    }

    private static string NormalizarParaBusqueda(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return string.Empty;
        }

        var descompuesto = texto.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(descompuesto.Length);
        foreach (var c in descompuesto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string NormalizarSoloAlfanumerico(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(texto.Length);
        foreach (var c in texto)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }

    public async Task<ServiceResult<ClienteResponse>> GetByIdAsync(Guid id, Guid? soloClienteId = null)
    {
        if (soloClienteId.HasValue && id != soloClienteId.Value)
        {
            return ServiceResult<ClienteResponse>.NotFound();
        }

        var cliente = await _context.Clientes
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && c.Activo);

        return cliente is null
            ? ServiceResult<ClienteResponse>.NotFound()
            : ServiceResult<ClienteResponse>.Success(MapToResponse(cliente));
    }

    public async Task<ServiceResult<ClienteResponse>> CreateAsync(CreateClienteRequest request)
    {
        var (nombre, errorNombre) = NombreDeCliente.Resolver(
            request.NombreCompleto, request.Nombres, request.ApellidoPaterno, request.ApellidoMaterno);
        if (nombre is null)
        {
            return ServiceResult<ClienteResponse>.Invalid(errorNombre!);
        }

        var (tipoDoc, numDoc, errorDoc) = ValidarYResolverDocumento(request.TipoDocumento, request.NumeroDocumento, request.DocumentoIdentidad);
        if (errorDoc is not null)
        {
            return ServiceResult<ClienteResponse>.Invalid(errorDoc);
        }

        if (!string.IsNullOrWhiteSpace(numDoc))
        {
            var existeDoc = await _context.Clientes
                .AnyAsync(c => c.Activo && (c.NumeroDocumento == numDoc || c.DocumentoIdentidad == numDoc));
            if (existeDoc)
            {
                return ServiceResult<ClienteResponse>.Invalid($"Ya existe un cliente activo registrado con el número de documento '{numDoc}'.");
            }
        }

        var cliente = new Cliente
        {
            NombreCompleto     = nombre.NombreCompleto,
            Nombres            = nombre.Nombres,
            ApellidoPaterno    = nombre.ApellidoPaterno,
            ApellidoMaterno    = nombre.ApellidoMaterno,
            RazonSocial        = request.RazonSocial?.Trim(),
            TipoDocumento      = tipoDoc,
            NumeroDocumento    = numDoc,
            DocumentoIdentidad = numDoc,
            Telefono           = request.Telefono?.Trim(),
            Email              = request.Email?.Trim(),
            Direccion          = request.Direccion?.Trim(),
            Observaciones      = request.Observaciones?.Trim(),
            FechaCreacion      = DateTime.UtcNow,
            Activo             = true
        };

        _context.Clientes.Add(cliente);
        await _context.SaveChangesAsync();

        return ServiceResult<ClienteResponse>.Success(MapToResponse(cliente));
    }

    public async Task<ServiceResult<ClienteResponse>> UpdateAsync(Guid id, UpdateClienteRequest request)
    {
        var cliente = await _context.Clientes
            .FirstOrDefaultAsync(c => c.Id == id && c.Activo);

        if (cliente is null)
        {
            return ServiceResult<ClienteResponse>.NotFound();
        }

        var (nombre, errorNombre) = NombreDeCliente.Resolver(
            request.NombreCompleto, request.Nombres, request.ApellidoPaterno, request.ApellidoMaterno);
        if (nombre is null)
        {
            return ServiceResult<ClienteResponse>.Invalid(errorNombre!);
        }

        var (tipoDoc, numDoc, errorDoc) = ValidarYResolverDocumento(request.TipoDocumento, request.NumeroDocumento, request.DocumentoIdentidad);
        if (errorDoc is not null)
        {
            return ServiceResult<ClienteResponse>.Invalid(errorDoc);
        }

        if (!string.IsNullOrWhiteSpace(numDoc))
        {
            var existeDoc = await _context.Clientes
                .AnyAsync(c => c.Activo && c.Id != id && (c.NumeroDocumento == numDoc || c.DocumentoIdentidad == numDoc));
            if (existeDoc)
            {
                return ServiceResult<ClienteResponse>.Invalid($"Ya existe un cliente activo registrado con el número de documento '{numDoc}'.");
            }
        }

        cliente.NombreCompleto     = nombre.NombreCompleto;
        cliente.Nombres            = nombre.Nombres;
        cliente.ApellidoPaterno    = nombre.ApellidoPaterno;
        cliente.ApellidoMaterno    = nombre.ApellidoMaterno;
        cliente.RazonSocial        = request.RazonSocial?.Trim();
        cliente.TipoDocumento      = tipoDoc;
        cliente.NumeroDocumento    = numDoc;
        cliente.DocumentoIdentidad = numDoc;
        cliente.Telefono           = request.Telefono?.Trim();
        cliente.Email              = request.Email?.Trim();
        cliente.Direccion          = request.Direccion?.Trim();
        cliente.Observaciones      = request.Observaciones?.Trim();
        cliente.FechaModificacion  = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return ServiceResult<ClienteResponse>.Success(MapToResponse(cliente));
    }

    public async Task<ServiceResult<bool>> DeleteAsync(Guid id)
    {
        var cliente = await _context.Clientes
            .FirstOrDefaultAsync(c => c.Id == id && c.Activo);

        if (cliente is null)
        {
            return ServiceResult<bool>.NotFound();
        }

        cliente.Activo = false;
        cliente.FechaModificacion = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<ClienteResponse>> GetByDocumentoAsync(string documento, Guid? soloClienteId = null)
    {
        if (string.IsNullOrWhiteSpace(documento))
        {
            return ServiceResult<ClienteResponse>.NotFound();
        }

        var doc = documento.Trim();
        var query = _context.Clientes
            .AsNoTracking()
            .Where(c => c.Activo && (c.NumeroDocumento == doc || c.DocumentoIdentidad == doc));

        if (soloClienteId.HasValue)
        {
            query = query.Where(c => c.Id == soloClienteId.Value);
        }

        var cliente = await query.FirstOrDefaultAsync();

        return cliente is null
            ? ServiceResult<ClienteResponse>.NotFound()
            : ServiceResult<ClienteResponse>.Success(MapToResponse(cliente));
    }

    public async Task<ServiceResult<ClienteResponse>> AltaRapidaAsync(AltaRapidaClienteRequest request)
    {
        var (nombre, errorNombre) = NombreDeCliente.Resolver(
            request.NombreCompleto, request.Nombres, request.ApellidoPaterno, request.ApellidoMaterno);
        if (nombre is null)
        {
            return ServiceResult<ClienteResponse>.Invalid(errorNombre!);
        }

        if (string.IsNullOrWhiteSpace(request.NumeroDocumento))
        {
            return ServiceResult<ClienteResponse>.Invalid("NumeroDocumento es obligatorio.");
        }

        // Las mismas reglas que el alta completa: DNI de 8 dígitos y RUC de 11.
        var (tipoValidado, numeroValidado, errorDoc) = ValidarYResolverDocumento(
            request.TipoDocumento ?? TipoDocumentoCliente.DNI, request.NumeroDocumento, null);
        if (errorDoc is not null)
        {
            return ServiceResult<ClienteResponse>.Invalid(errorDoc);
        }

        var numDoc = numeroValidado!;
        var tipoDoc = tipoValidado ?? TipoDocumentoCliente.DNI;

        var clienteExistente = await BuscarActivoPorDocumentoAsync(numDoc);
        if (clienteExistente != null)
        {
            return ServiceResult<ClienteResponse>.Success(MapToResponse(clienteExistente));
        }

        var cliente = new Cliente
        {
            NombreCompleto     = nombre.NombreCompleto,
            Nombres            = nombre.Nombres,
            ApellidoPaterno    = nombre.ApellidoPaterno,
            ApellidoMaterno    = nombre.ApellidoMaterno,
            TipoDocumento      = tipoDoc,
            NumeroDocumento    = numDoc,
            DocumentoIdentidad = numDoc,
            Telefono           = request.Telefono?.Trim(),
            Email              = request.Email?.Trim(),
            Direccion          = request.Direccion?.Trim(),
            FechaCreacion      = DateTime.UtcNow,
            Activo             = true
        };

        _context.Clientes.Add(cliente);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Otro usuario registró el mismo documento a la vez: el índice único
            // frenó el duplicado y se devuelve el que quedó, como si ya existiera.
            _context.Entry(cliente).State = EntityState.Detached;
            var registrado = await BuscarActivoPorDocumentoAsync(numDoc);
            if (registrado is null) throw;
            return ServiceResult<ClienteResponse>.Success(MapToResponse(registrado));
        }

        return ServiceResult<ClienteResponse>.Success(MapToResponse(cliente));
    }

    private Task<Cliente?> BuscarActivoPorDocumentoAsync(string numeroDocumento) =>
        _context.Clientes.AsNoTracking().FirstOrDefaultAsync(c =>
            c.Activo && (c.NumeroDocumento == numeroDocumento || c.DocumentoIdentidad == numeroDocumento));

    /// <summary>
    /// Tipo y número de documento normalizados, o el error si el número no cumple
    /// el tipo (DNI de 8 dígitos, RUC de 11). Lo usa también la apertura de orden.
    /// </summary>
    internal static (TipoDocumentoCliente? tipo, string? numero, string? error) ValidarYResolverDocumento(
        TipoDocumentoCliente? tipoRequest,
        string? numeroDocRequest,
        string? docIdentidadRequest)
    {
        var numero = (numeroDocRequest ?? docIdentidadRequest)?.Trim();
        if (string.IsNullOrWhiteSpace(numero))
        {
            return (tipoRequest, null, null);
        }

        var tipo = tipoRequest;
        if (!tipo.HasValue)
        {
            if (numero.Length == 8 && System.Text.RegularExpressions.Regex.IsMatch(numero, @"^\d{8}$"))
            {
                tipo = TipoDocumentoCliente.DNI;
            }
            else if (numero.Length == 11 && System.Text.RegularExpressions.Regex.IsMatch(numero, @"^\d{11}$"))
            {
                tipo = TipoDocumentoCliente.RUC;
            }
            else
            {
                tipo = TipoDocumentoCliente.Otro;
            }
        }

        if (tipo == TipoDocumentoCliente.DNI && !System.Text.RegularExpressions.Regex.IsMatch(numero, @"^\d{8}$"))
        {
            return (tipo, numero, "El DNI debe contener exactamente 8 dígitos numéricos.");
        }

        if (tipo == TipoDocumentoCliente.RUC && !System.Text.RegularExpressions.Regex.IsMatch(numero, @"^\d{11}$"))
        {
            return (tipo, numero, "El RUC debe contener exactamente 11 dígitos numéricos.");
        }

        return (tipo, numero, null);
    }

    private static ClienteResponse MapToResponse(Cliente cliente) => new(
        cliente.Id,
        cliente.NombreCompleto,
        cliente.RazonSocial,
        cliente.NumeroDocumento ?? cliente.DocumentoIdentidad,
        cliente.Telefono,
        cliente.Email,
        cliente.Direccion,
        cliente.Observaciones,
        cliente.Activo,
        cliente.TipoDocumento?.ToString(),
        cliente.TipoDocumento.HasValue ? (int)cliente.TipoDocumento.Value : null,
        cliente.NumeroDocumento ?? cliente.DocumentoIdentidad,
        cliente.Nombres,
        cliente.ApellidoPaterno,
        cliente.ApellidoMaterno);
}

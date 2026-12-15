using CRMTeamBenavides.Api.Features.Citas;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Exportacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Pruebas de búsqueda de clientes por DNI (completo o parcial) y nombre (completo o parcial)
/// para el módulo Agenda, además de conservación y actualización segura de cliente al editar citas.
/// </summary>
public class AgendaBusquedaClientesTests
{
    private readonly string _base = Guid.NewGuid().ToString();
    private static readonly DateTime Manana = DateTime.UtcNow.Date.AddDays(1).AddHours(15);

    private ApplicationDbContext Contexto() => new(new DbContextOptionsBuilder<ApplicationDbContext>()
        .UseInMemoryDatabase(_base)
        .Options);

    private async Task<(Guid JoseId, Guid HomonimoId, Guid EmpresaId)> SembrarClientesAsync()
    {
        await using var ctx = Contexto();
        var jose = new Cliente
        {
            NombreCompleto = "José María Pérez López",
            Nombres = "José María",
            ApellidoPaterno = "Pérez",
            ApellidoMaterno = "López",
            TipoDocumento = TipoDocumentoCliente.DNI,
            NumeroDocumento = "74829103",
            DocumentoIdentidad = "74829103",
            Telefono = "987654321",
            Activo = true,
        };
        var homonimo = new Cliente
        {
            NombreCompleto = "Jose Maria Perez Quispe",
            Nombres = "Jose Maria",
            ApellidoPaterno = "Perez",
            ApellidoMaterno = "Quispe",
            TipoDocumento = TipoDocumentoCliente.DNI,
            NumeroDocumento = "41205589",
            DocumentoIdentidad = "41205589",
            Telefono = "912345678",
            Activo = true,
        };
        var empresa = new Cliente
        {
            NombreCompleto = "Moto Repuestos del Sur SAC",
            RazonSocial = "Moto Repuestos del Sur SAC",
            TipoDocumento = TipoDocumentoCliente.RUC,
            NumeroDocumento = "20601234567",
            DocumentoIdentidad = "20601234567",
            Activo = true,
        };
        var inactivo = new Cliente
        {
            NombreCompleto = "Cliente Inactivo",
            NumeroDocumento = "74820000",
            DocumentoIdentidad = "74820000",
            Activo = false,
        };
        ctx.AddRange(jose, homonimo, empresa, inactivo);
        await ctx.SaveChangesAsync();
        return (jose.Id, homonimo.Id, empresa.Id);
    }

    [Fact]
    public async Task Busca_clientes_por_DNI_completo_y_parcial_y_excluye_inactivos()
    {
        var (joseId, homonimoId, empresaId) = await SembrarClientesAsync();

        await using var ctx = Contexto();
        var servicio = new ClienteService(ctx);

        // DNI completo
        var exacto = await servicio.GetAllAsync(busqueda: "74829103");
        Assert.Equal(new[] { joseId }, exacto.Select(c => c.Id).ToArray());

        // Parte del DNI (ignora inactivos con prefijo similar)
        var parcial = await servicio.GetAllAsync(busqueda: "7482");
        Assert.Equal(new[] { joseId }, parcial.Select(c => c.Id).ToArray());

        // DNI del homónimo distingue inequívocamente
        var otroDni = await servicio.GetAllAsync(busqueda: "5589");
        Assert.Equal(new[] { homonimoId }, otroDni.Select(c => c.Id).ToArray());

        // RUC parcial con espacios o guiones
        var rucParcial = await servicio.GetAllAsync(busqueda: "2060-1234");
        Assert.Equal(new[] { empresaId }, rucParcial.Select(c => c.Id).ToArray());
    }

    [Fact]
    public async Task Busca_clientes_por_nombre_completo_y_parcial_sin_distinguir_tildes_ni_mayusculas()
    {
        var (joseId, homonimoId, _) = await SembrarClientesAsync();

        await using var ctx = Contexto();
        var servicio = new ClienteService(ctx);

        // Nombre parcial sin tildes devuelve ambos homónimos con su DNI visible para distinguirlos
        var porNombreParcial = await servicio.GetAllAsync(busqueda: "jose perez");
        Assert.Equal(2, porNombreParcial.Count);
        Assert.Contains(porNombreParcial, c => c.Id == joseId && c.NumeroDocumento == "74829103");
        Assert.Contains(porNombreParcial, c => c.Id == homonimoId && c.NumeroDocumento == "41205589");

        // Nombre completo exacto o combinado con apellido materno filtra al cliente correcto
        var porNombreCompleto = await servicio.GetAllAsync(busqueda: "JOSE MARIA PEREZ LOPEZ");
        Assert.Equal(new[] { joseId }, porNombreCompleto.Select(c => c.Id).ToArray());

        // Combinación nombre + parte del DNI
        var combinado = await servicio.GetAllAsync(busqueda: "perez 4120");
        Assert.Equal(new[] { homonimoId }, combinado.Select(c => c.Id).ToArray());
    }

    [Fact]
    public async Task Busqueda_respeta_aislamiento_de_cliente_en_portal()
    {
        var (joseId, _, _) = await SembrarClientesAsync();

        await using var ctx = Contexto();
        var servicio = new ClienteService(ctx);

        var ajeno = await servicio.GetAllAsync(soloClienteId: joseId, busqueda: "41205589");
        Assert.Empty(ajeno);

        var propio = await servicio.GetAllAsync(soloClienteId: joseId, busqueda: "7482");
        Assert.Equal(new[] { joseId }, propio.Select(c => c.Id).ToArray());
    }

    [Fact]
    public async Task Editar_cita_conserva_cliente_y_permite_reasignar_cliente_sin_crear_duplicados()
    {
        var (joseId, homonimoId, _) = await SembrarClientesAsync();
        Guid citaId;
        await using (var ctx = Contexto())
        {
            var cita = new Cita
            {
                NumeroCita = "CIT-000101",
                ClienteId = joseId,
                VehiculoId = null,
                FechaHoraProgramada = Manana,
                DuracionMinutos = 60,
                Motivo = "Mantenimiento 5000 km",
                Estado = EstadoCita.Pendiente,
                Activo = true,
            };
            ctx.Citas.Add(cita);
            await ctx.SaveChangesAsync();
            citaId = cita.Id;
        }

        // 1. Al editar sin enviar ClienteId, conserva el cliente real y no duplica clientes
        await using (var ctx = Contexto())
        {
            var servicio = new CitaService(ctx, new ExportacionExcelService());
            var editada = await servicio.ActualizarAsync(
                citaId,
                new ActualizarCitaRequest(null, Manana.AddHours(1), 45, "Mantenimiento ajustado", "Obs"),
                usuarioId: null);

            Assert.True(editada.IsSuccess, editada.Error);
            Assert.Equal(joseId, editada.Data!.ClienteId);
            Assert.Equal("José María Pérez López", editada.Data.ClienteNombre);
            Assert.Equal(3, await ctx.Clientes.CountAsync(c => c.Activo));
        }

        // 2. Un cliente de portal (soloClienteId) NO puede reasignar la cita a otro cliente
        await using (var ctx = Contexto())
        {
            var servicio = new CitaService(ctx, new ExportacionExcelService());
            var intentoPortal = await servicio.ActualizarAsync(
                citaId,
                new ActualizarCitaRequest(null, Manana.AddHours(1), 45, "Intento cambio cliente", null, ClienteId: homonimoId),
                usuarioId: null,
                soloClienteId: joseId);

            Assert.Equal(ServiceResultStatus.Forbidden, intentoPortal.Status);
        }

        // 3. El personal del taller SÍ puede corregir el cliente seleccionando otro existente encontrado por DNI
        await using (var ctx = Contexto())
        {
            var servicio = new CitaService(ctx, new ExportacionExcelService());
            var reasignada = await servicio.ActualizarAsync(
                citaId,
                new ActualizarCitaRequest(null, Manana.AddHours(1), 45, "Cliente corregido por DNI", null, ClienteId: homonimoId),
                usuarioId: null);

            Assert.True(reasignada.IsSuccess, reasignada.Error);
            Assert.Equal(homonimoId, reasignada.Data!.ClienteId);
            Assert.Equal("Jose Maria Perez Quispe", reasignada.Data.ClienteNombre);
            Assert.Equal(3, await ctx.Clientes.CountAsync(c => c.Activo));
        }

        // 4. Si la cita ya tiene OrdenServicio vinculada, no permite cambiar el cliente
        await using (var ctx = Contexto())
        {
            var cita = await ctx.Citas.SingleAsync(c => c.Id == citaId);
            cita.OrdenServicioId = Guid.NewGuid();
            await ctx.SaveChangesAsync();

            var servicio = new CitaService(ctx, new ExportacionExcelService());
            var bloqueada = await servicio.ActualizarAsync(
                citaId,
                new ActualizarCitaRequest(null, Manana.AddHours(1), 45, "Intento con OS", null, ClienteId: joseId),
                usuarioId: null);

            Assert.Equal(ServiceResultStatus.ValidationError, bloqueada.Status);
        }
    }
}

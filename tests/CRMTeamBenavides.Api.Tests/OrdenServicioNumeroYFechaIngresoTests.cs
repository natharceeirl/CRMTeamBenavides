using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Cobertura integral del número libre/editable de Orden de Servicio, ordenamiento natural,
/// y fecha/hora de ingreso editables con validaciones de coherencia y compatibilidad histórica.
/// </summary>
public class OrdenServicioNumeroYFechaIngresoTests : IDisposable
{
    private readonly IdentityDePrueba _identity = new();

    public void Dispose() => _identity.Dispose();

    private async Task<(Guid ClienteId, Guid VehiculoId)> SembrarClienteYUnidadAsync(string placa = "ABC-100")
    {
        return await _identity.ConAsync(async sp =>
        {
            var contexto = sp.GetRequiredService<ApplicationDbContext>();
            var cliente = new Cliente
            {
                NombreCompleto = "Carlos Quispe",
                DocumentoIdentidad = Guid.NewGuid().ToString("N")[..8],
                Activo = true,
            };
            var vehiculo = new Vehiculo
            {
                Cliente = cliente,
                Marca = "Yamaha",
                Modelo = "FZ 2.0",
                Placa = placa,
                TipoUnidad = TipoUnidad.Motocicleta,
                TipoMedidor = TipoMedidor.Kilometraje,
                Activo = true,
            };
            contexto.AddRange(cliente, vehiculo);
            await contexto.SaveChangesAsync();
            return (cliente.Id, vehiculo.Id);
        });
    }

    // -------------------------------------------------------------------------
    // A. Número de OS libre y editable
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData("105", "105")]
    [InlineData("  00425  ", "00425")]
    [InlineData("OS-2026-15", "OS-2026-15")]
    [InlineData("OT-A12", "OT-A12")]
    public async Task Crea_orden_con_numero_manual_libre_sin_reemplazarlo_por_correlativo(
        string numeroIngresado,
        string esperado)
    {
        var (_, vehiculoId) = await SembrarClienteYUnidadAsync("MAN-" + Guid.NewGuid().ToString("N")[..4]);

        var creada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(
                VehiculoId: vehiculoId,
                TecnicoAsignadoId: null,
                Observaciones: "Ingreso con número manual",
                NumeroOrden: numeroIngresado)));

        Assert.True(creada.IsSuccess, creada.Error);
        Assert.Equal(esperado, creada.Data!.NumeroOrden);

        // Persistencia al volver a consultar por ID
        var detalle = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().GetByIdAsync(creada.Data.Id));
        Assert.True(detalle.IsSuccess, detalle.Error);
        Assert.Equal(esperado, detalle.Data!.NumeroOrden);
    }

    [Fact]
    public async Task Si_se_deja_vacio_o_nulo_al_crear_genera_automatico_sin_colisionar_con_numeros_manuales()
    {
        var (_, vehiculo1) = await SembrarClienteYUnidadAsync("RES-001");
        var (_, vehiculo2) = await SembrarClienteYUnidadAsync("RES-002");
        var (_, vehiculo3) = await SembrarClienteYUnidadAsync("RES-003");

        // Primero ocupamos manualmente OS-000001
        var manual = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculo1, null, null, NumeroOrden: "OS-000001")));
        Assert.True(manual.IsSuccess, manual.Error);
        Assert.Equal("OS-000001", manual.Data!.NumeroOrden);

        // Al crear con NumeroOrden null, no colisiona con OS-000001
        var automaticaNula = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculo2, null, null, NumeroOrden: null)));
        Assert.True(automaticaNula.IsSuccess, automaticaNula.Error);
        Assert.Equal("OS-000002", automaticaNula.Data!.NumeroOrden);

        // Al crear con NumeroOrden vacío/espacios, también genera automáticamente el siguiente disponible
        var automaticaVacia = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculo3, null, null, NumeroOrden: "   ")));
        Assert.True(automaticaVacia.IsSuccess, automaticaVacia.Error);
        Assert.Equal("OS-000003", automaticaVacia.Data!.NumeroOrden);
    }

    [Fact]
    public async Task Rechaza_numero_demasiado_largo_al_crear_y_vacio_o_largo_al_editar()
    {
        var (_, vehiculoId) = await SembrarClienteYUnidadAsync("VAL-001");

        var largo = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculoId, null, null, NumeroOrden: new string('9', 51))));
        Assert.Equal(ServiceResultStatus.ValidationError, largo.Status);

        var valida = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculoId, null, null, NumeroOrden: "1001")));
        Assert.True(valida.IsSuccess, valida.Error);

        var validaId = valida.Data!.Id;
        var edicionVacia = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            validaId, new ActualizarOrdenServicioRequest(NumeroOrden: "   ")));
        Assert.Equal(ServiceResultStatus.ValidationError, edicionVacia.Status);

        var edicionLarga = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarIdentificacionAsync(
            validaId, new ActualizarIdentificacionOrdenRequest(NumeroOrden: new string('8', 51))));
        Assert.Equal(ServiceResultStatus.ValidationError, edicionLarga.Status);
    }

    [Fact]
    public async Task Rechaza_numero_duplicado_al_crear_y_al_editar_sin_importar_mayusculas()
    {
        var (_, vehiculo1) = await SembrarClienteYUnidadAsync("DUP-001");
        var (_, vehiculo2) = await SembrarClienteYUnidadAsync("DUP-002");

        var primera = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculo1, null, null, NumeroOrden: "OS-2026-50")));
        Assert.True(primera.IsSuccess, primera.Error);

        var duplicadaCrear = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculo2, null, null, NumeroOrden: "os-2026-50")));
        Assert.Equal(ServiceResultStatus.Conflict, duplicadaCrear.Status);

        var segunda = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculo2, null, null, NumeroOrden: "OS-2026-51")));
        Assert.True(segunda.IsSuccess, segunda.Error);

        var duplicadaEditar = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            segunda.Data!.Id, new ActualizarOrdenServicioRequest(NumeroOrden: "OS-2026-50")));
        Assert.Equal(ServiceResultStatus.Conflict, duplicadaEditar.Status);

        var recargada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().GetByIdAsync(segunda.Data!.Id));
        Assert.Equal("OS-2026-51", recargada.Data!.NumeroOrden);
    }

    [Fact]
    public async Task Edita_numero_de_orden_persiste_y_registra_auditoria()
    {
        var (_, vehiculoId) = await SembrarClienteYUnidadAsync("EDI-001");
        var usuarioId = Guid.NewGuid();

        var creada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculoId, null, null, NumeroOrden: "450"), usuarioId));
        Assert.True(creada.IsSuccess, creada.Error);
        var ordenId = creada.Data!.Id;

        var editada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(NumeroOrden: "  451-B  "),
            usuarioId: usuarioId));

        Assert.True(editada.IsSuccess, editada.Error);
        Assert.Equal("451-B", editada.Data!.NumeroOrden);

        // Verificar persistencia y auditoría
        var (numeroGuardado, auditorias) = await _identity.ConAsync(async sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            var ord = await ctx.OrdenesServicio.AsNoTracking().SingleAsync(o => o.Id == ordenId);
            var logs = await ctx.EventosAuditoria.AsNoTracking()
                .Where(a => a.Entidad == "OrdenServicio" && a.EntidadId == ordenId.ToString() && a.Accion == "Actualizar")
                .ToListAsync();
            return (ord.NumeroOrden, logs);
        });

        Assert.Equal("451-B", numeroGuardado);
        var log = Assert.Single(auditorias);
        Assert.Contains("450", log.Detalle);
        Assert.Contains("451-B", log.Detalle);
    }

    [Fact]
    public async Task Ordena_naturalmente_por_numero_ascendente_y_descendente_y_mantiene_nulos_al_final()
    {
        await _identity.ConAsync(async sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            var cliente = new Cliente { NombreCompleto = "Ana Torres", Activo = true };
            var unidad = new Vehiculo { Cliente = cliente, Marca = "Yamaha", Modelo = "MT-03", Placa = "ORD-001", Activo = true };
            ctx.AddRange(cliente, unidad);

            var baseFecha = new DateTime(2026, 10, 1, 15, 0, 0, DateTimeKind.Utc);
            var numeros = new string?[] { "10", "2", "OS-000010", "OS-000002", "100", "1", "OS-2026-10", "OS-2026-2", null };
            for (var i = 0; i < numeros.Length; i++)
            {
                ctx.OrdenesServicio.Add(new OrdenServicio
                {
                    Vehiculo = unidad,
                    Cliente = cliente,
                    NumeroOrden = numeros[i],
                    Estado = EstadoOrdenServicio.Entregada,
                    FechaApertura = baseFecha.AddDays(i),
                    FechaIngreso = baseFecha.AddDays(i),
                    Activo = true,
                });
            }

            await ctx.SaveChangesAsync();
            return true;
        });

        var asc = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .GetAllAsync(ordenarPor: "numeroOrden", direccion: "asc"));
        Assert.Equal(
            new string?[] { "1", "2", "10", "100", "OS-000002", "OS-000010", "OS-2026-2", "OS-2026-10", null },
            asc.Select(o => o.NumeroOrden).ToList());

        var desc = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .GetAllAsync(ordenarPor: "numeroOrden", direccion: "desc"));
        Assert.Equal(
            new string?[] { "OS-2026-10", "OS-2026-2", "OS-000010", "OS-000002", "100", "10", "2", "1", null },
            desc.Select(o => o.NumeroOrden).ToList());

        // Por defecto también organiza por número de OS (descendente)
        var porDefecto = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().GetAllAsync());
        Assert.Equal(desc.Select(o => o.NumeroOrden), porDefecto.Select(o => o.NumeroOrden));
    }

    [Fact]
    public async Task Al_cambiar_numero_de_OS_la_orden_se_reubica_en_el_listado()
    {
        var (_, v1) = await SembrarClienteYUnidadAsync("REU-001");
        var (_, v2) = await SembrarClienteYUnidadAsync("REU-002");

        var o1 = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(v1, null, null, NumeroOrden: "50")));
        var o2 = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(v2, null, null, NumeroOrden: "100")));
        Assert.True(o1.IsSuccess && o2.IsSuccess);

        var antes = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .GetAllAsync(ordenarPor: "numeroOrden", direccion: "asc"));
        Assert.Equal(new string?[] { "50", "100" }, antes.Select(o => o.NumeroOrden).ToList());

        // Cambiamos "50" a "200": ahora debe quedar después de "100"
        var editada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            o1.Data!.Id, new ActualizarOrdenServicioRequest(NumeroOrden: "200")));
        Assert.True(editada.IsSuccess, editada.Error);

        var despues = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .GetAllAsync(ordenarPor: "numeroOrden", direccion: "asc"));
        Assert.Equal(new string?[] { "100", "200" }, despues.Select(o => o.NumeroOrden).ToList());
    }

    // -------------------------------------------------------------------------
    // B y C. Fecha y hora de ingreso editables, zona horaria y consistencia
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Crea_orden_historica_con_fecha_y_hora_personalizada_sin_sobrescribir_con_ahora()
    {
        var (_, vehiculoId) = await SembrarClienteYUnidadAsync("HIS-001");
        var ingresoHistorico = new DateTime(2025, 11, 15, 14, 35, 0, DateTimeKind.Utc); // 09:35 hora Perú
        var entregaHistorica = new DateTime(2025, 11, 17, 23, 0, 0, DateTimeKind.Utc); // 18:00 hora Perú

        var creada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(
                VehiculoId: vehiculoId,
                TecnicoAsignadoId: null,
                Observaciones: "Orden histórica de talonario",
                FechaEstimadaEntrega: entregaHistorica,
                NumeroOrden: "890",
                FechaIngreso: ingresoHistorico)));

        Assert.True(creada.IsSuccess, creada.Error);
        Assert.Equal(ingresoHistorico, creada.Data!.FechaIngreso);
        Assert.Equal(entregaHistorica, creada.Data.FechaEstimadaEntrega);

        // Al recargar desde BD conserva exactamente fecha, hora y minuto
        var detalle = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().GetByIdAsync(creada.Data.Id));
        Assert.True(detalle.IsSuccess, detalle.Error);
        Assert.Equal(ingresoHistorico, detalle.Data!.FechaIngreso);
        Assert.Equal(DateTimeKind.Utc, detalle.Data.FechaIngreso!.Value.Kind);

        // El formato HTML de atención muestra la hora en Perú (UTC-5 -> 15/11/2025 09:35)
        var formato = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().GenerarFormatoAtencionAsync(creada.Data.Id));
        Assert.True(formato.IsSuccess, formato.Error);
        var html = FormatoAtencionHtmlBuilder.BuildHtml(formato.Data!);
        Assert.Contains("15/11/2025 09:35", html);
    }

    [Fact]
    public async Task Edita_fecha_y_hora_de_ingreso_persiste_audita_y_no_se_pierde_al_editar_otros_campos()
    {
        var (_, vehiculoId) = await SembrarClienteYUnidadAsync("FEC-001");
        var usuarioId = Guid.NewGuid();
        var ingresoInicial = new DateTime(2026, 11, 20, 15, 10, 0, DateTimeKind.Utc);

        var creada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(
                vehiculoId, null, "Obs inicial", NumeroOrden: "700", FechaIngreso: ingresoInicial), usuarioId));
        Assert.True(creada.IsSuccess, creada.Error);
        var ordenId = creada.Data!.Id;

        // 1. Cambiar fecha/hora de ingreso a una fecha real anterior
        var ingresoCorregido = new DateTime(2026, 11, 18, 13, 45, 0, DateTimeKind.Utc);
        var editadaFecha = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(FechaIngreso: ingresoCorregido),
            usuarioId: usuarioId));

        Assert.True(editadaFecha.IsSuccess, editadaFecha.Error);
        Assert.Equal(ingresoCorregido, editadaFecha.Data!.FechaIngreso);
        Assert.Equal("700", editadaFecha.Data.NumeroOrden);

        // 2. Actualizar otros datos sin enviar FechaIngreso ni NumeroOrden -> ambos se conservan intactos
        var editadaObs = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(Observaciones: "Observación actualizada"),
            usuarioId: usuarioId));

        Assert.True(editadaObs.IsSuccess, editadaObs.Error);
        Assert.Equal(ingresoCorregido, editadaObs.Data!.FechaIngreso);
        Assert.Equal("700", editadaObs.Data.NumeroOrden);
        Assert.Equal("Observación actualizada", editadaObs.Data.Observaciones);

        // 3. Verificar auditoría del cambio de fecha
        var logs = await _identity.ConAsync(sp => sp.GetRequiredService<ApplicationDbContext>()
            .EventosAuditoria.AsNoTracking()
            .Where(a => a.Entidad == "OrdenServicio" && a.EntidadId == ordenId.ToString() && a.Accion == "Actualizar")
            .ToListAsync());
        var log = Assert.Single(logs);
        Assert.Contains("FechaIngresoAnterior", log.Detalle);
        Assert.Contains("FechaIngresoNueva", log.Detalle);
    }

    [Fact]
    public async Task Rechaza_fecha_de_ingreso_futura_invalida_o_incoherente_con_entrega_y_salida()
    {
        var (_, vehiculoId) = await SembrarClienteYUnidadAsync("COH-001");

        // Fecha futura al crear
        var futura = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculoId, null, null, FechaIngreso: DateTime.UtcNow.AddHours(2))));
        Assert.Equal(ServiceResultStatus.ValidationError, futura.Status);

        // Año <= 1900 al crear
        var invalida = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(vehiculoId, null, null, FechaIngreso: new DateTime(1899, 12, 31, 0, 0, 0, DateTimeKind.Utc))));
        Assert.Equal(ServiceResultStatus.ValidationError, invalida.Status);

        // Entrega anterior al ingreso personalizado al crear
        var ingresoValido = new DateTime(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc);
        var entregaAnterior = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(
                vehiculoId, null, null,
                FechaEstimadaEntrega: ingresoValido.AddHours(-1),
                FechaIngreso: ingresoValido)));
        Assert.Equal(ServiceResultStatus.ValidationError, entregaAnterior.Status);

        // Crear orden válida con entrega 1 día después
        var entregaValida = ingresoValido.AddDays(1);
        var creada = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().CreateAperturaAsync(
            new AperturaOrdenServicioRequest(
                vehiculoId, null, null,
                FechaEstimadaEntrega: entregaValida,
                NumeroOrden: "800",
                FechaIngreso: ingresoValido)));
        Assert.True(creada.IsSuccess, creada.Error);

        var ordenId = creada.Data!.Id;

        // Al editar, no permite mover FechaIngreso después de la FechaEstimadaEntrega existente
        var incoherente = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(FechaIngreso: entregaValida.AddHours(2))));
        Assert.Equal(ServiceResultStatus.ValidationError, incoherente.Status);

        // Pero sí permite mover ambas coherentemente
        var nuevoIngreso = entregaValida.AddHours(2);
        var nuevaEntrega = nuevoIngreso.AddHours(4);
        var coherente = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(FechaIngreso: nuevoIngreso, FechaEstimadaEntrega: nuevaEntrega)));
        Assert.True(coherente.IsSuccess, coherente.Error);
        Assert.Equal(nuevoIngreso, coherente.Data!.FechaIngreso);
        Assert.Equal(nuevaEntrega, coherente.Data.FechaEstimadaEntrega);
    }

    [Fact]
    public async Task Compatibilidad_con_ordenes_historicas_y_filtro_por_rango_en_hora_Peru()
    {
        var ordenLegacyId = await _identity.ConAsync(async sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            var cliente = new Cliente { NombreCompleto = "Luis Paredes", Activo = true };
            var unidad = new Vehiculo { Cliente = cliente, Marca = "Yamaha", Modelo = "R15", Placa = "LEG-001", Activo = true };
            ctx.AddRange(cliente, unidad);

            // Orden legacy con FechaIngreso = MinValue (0001-01-01): respalda con FechaApertura
            var legacy = new OrdenServicio
            {
                Vehiculo = unidad,
                Cliente = cliente,
                NumeroOrden = "OS-000001",
                Estado = EstadoOrdenServicio.Abierta,
                FechaApertura = new DateTime(2026, 9, 10, 15, 0, 0, DateTimeKind.Utc), // 10/09 10:00 Perú
                FechaIngreso = DateTime.MinValue,
                Activo = true,
            };

            // Orden ingresada el 15/11/2026 a las 21:30 hora Perú = 16/11/2026 02:30 UTC
            var nocturnaPeru = new OrdenServicio
            {
                Vehiculo = unidad,
                Cliente = cliente,
                NumeroOrden = "OS-000002",
                Estado = EstadoOrdenServicio.Entregada,
                FechaApertura = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc), // Abierta en diciembre
                FechaIngreso = new DateTime(2026, 11, 16, 2, 30, 0, DateTimeKind.Utc), // Ingreso real 15/11 21:30 Perú
                Activo = true,
            };

            ctx.OrdenesServicio.AddRange(legacy, nocturnaPeru);
            await ctx.SaveChangesAsync();
            return legacy.Id;
        });

        // Filtrar el día 15/11/2026 (sin hora, Unspecified como llega del query string) incluye la orden nocturna de Perú
        var dia15 = new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Unspecified);
        var del15 = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .GetAllAsync(fechaDesde: dia15, fechaHasta: dia15));
        Assert.Equal(new string?[] { "OS-000002" }, del15.Select(o => o.NumeroOrden).ToList());

        // Filtrar diciembre NO incluye la orden de noviembre aunque su FechaApertura fuera en diciembre
        var dic = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var deDic = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .GetAllAsync(fechaDesde: dic, fechaHasta: dic));
        Assert.Empty(deDic);

        // La orden legacy puede corregirse asignándole una FechaIngreso real
        var fechaCorregida = new DateTime(2026, 9, 10, 14, 0, 0, DateTimeKind.Utc);
        var corregida = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenLegacyId, new ActualizarOrdenServicioRequest(FechaIngreso: fechaCorregida)));
        Assert.True(corregida.IsSuccess, corregida.Error);
        Assert.Equal(fechaCorregida, corregida.Data!.FechaIngreso);
    }

    // -------------------------------------------------------------------------
    // D. Edición acotada en estados terminales (Entregada y Cancelada) y permisos
    // -------------------------------------------------------------------------

    private async Task<Guid> SembrarOrdenEnEstadoAsync(
        EstadoOrdenServicio estado,
        string numeroOrden,
        DateTime fechaIngreso,
        DateTime? fechaSalida = null,
        DateTime? fechaCierre = null,
        DateTime? fechaEstimadaEntrega = null,
        string? observaciones = "Obs original")
    {
        return await _identity.ConAsync(async sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            var cliente = new Cliente { NombreCompleto = "Cliente Terminal", Activo = true };
            var unidad = new Vehiculo
            {
                Cliente = cliente,
                Marca = "Yamaha",
                Modelo = "NMAX",
                Placa = "TRM-" + Guid.NewGuid().ToString("N")[..4],
                Activo = true,
            };
            var orden = new OrdenServicio
            {
                Vehiculo = unidad,
                Cliente = cliente,
                NumeroOrden = numeroOrden,
                Estado = estado,
                FechaApertura = fechaIngreso,
                FechaIngreso = fechaIngreso,
                FechaSalida = fechaSalida,
                FechaCierre = fechaCierre,
                FechaEstimadaEntrega = fechaEstimadaEntrega,
                Observaciones = observaciones,
                MotivoFalla = "Falla original",
                Diagnostico = "Diagnóstico original",
                Activo = true,
            };
            ctx.AddRange(cliente, unidad, orden);
            await ctx.SaveChangesAsync();
            return orden.Id;
        });
    }

    [Theory]
    [InlineData(EstadoOrdenServicio.Entregada)]
    [InlineData(EstadoOrdenServicio.Cancelada)]
    public async Task Permite_editar_numero_y_fecha_de_ingreso_en_orden_entregada_o_cancelada_con_auditoria(
        EstadoOrdenServicio estadoTerminal)
    {
        var ingresoOriginal = new DateTime(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc);
        var cierre = new DateTime(2026, 11, 12, 22, 0, 0, DateTimeKind.Utc);
        var salida = estadoTerminal == EstadoOrdenServicio.Entregada ? cierre : (DateTime?)null;
        var estimadaCongelada = new DateTime(2026, 11, 10, 18, 0, 0, DateTimeKind.Utc);
        var usuarioId = Guid.NewGuid();

        var ordenId = await SembrarOrdenEnEstadoAsync(
            estadoTerminal,
            numeroOrden: $"TRM-{(int)estadoTerminal}-100",
            fechaIngreso: ingresoOriginal,
            fechaSalida: salida,
            fechaCierre: cierre,
            fechaEstimadaEntrega: estimadaCongelada);

        // Puede corregir número y fecha/hora de ingreso (incluso si supera la entrega estimada congelada, siempre que <= salida/cierre)
        var nuevoIngreso = new DateTime(2026, 11, 11, 14, 20, 0, DateTimeKind.Utc);
        var nuevoNumero = $"TRM-{(int)estadoTerminal}-105";

        var resultado = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .ActualizarIdentificacionAsync(
                ordenId,
                new ActualizarIdentificacionOrdenRequest(NumeroOrden: nuevoNumero, FechaIngreso: nuevoIngreso),
                usuarioId: usuarioId));

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(nuevoNumero, resultado.Data!.NumeroOrden);
        Assert.Equal(nuevoIngreso, resultado.Data.FechaIngreso);
        Assert.Equal(estadoTerminal.ToString(), resultado.Data.Estado);

        // Persistencia intacta de los demás campos y registro completo en auditoría (anterior, nuevo, usuario y fecha)
        var (guardada, logs) = await _identity.ConAsync(async sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            var o = await ctx.OrdenesServicio.AsNoTracking().SingleAsync(x => x.Id == ordenId);
            var a = await ctx.EventosAuditoria.AsNoTracking()
                .Where(e => e.Entidad == "OrdenServicio" && e.EntidadId == ordenId.ToString() && e.Accion == "Actualizar")
                .ToListAsync();
            return (o, a);
        });

        Assert.Equal(nuevoNumero, guardada.NumeroOrden);
        Assert.Equal(nuevoIngreso, guardada.FechaIngreso);
        Assert.Equal("Obs original", guardada.Observaciones);
        Assert.Equal("Falla original", guardada.MotivoFalla);
        Assert.Equal("Diagnóstico original", guardada.Diagnostico);
        Assert.Equal(usuarioId, guardada.ModificadoPorId);

        var log = Assert.Single(logs);
        Assert.Equal(usuarioId, log.UsuarioId);
        Assert.True(log.Fecha > DateTime.UtcNow.AddMinutes(-5));
        Assert.Contains($"TRM-{(int)estadoTerminal}-100", log.Detalle);
        Assert.Contains(nuevoNumero, log.Detalle);
        Assert.Contains("FechaIngresoAnterior", log.Detalle);
        Assert.Contains("FechaIngresoNueva", log.Detalle);
        Assert.Contains(estadoTerminal.ToString(), log.Detalle);
    }

    [Theory]
    [InlineData(EstadoOrdenServicio.Entregada)]
    [InlineData(EstadoOrdenServicio.Cancelada)]
    public async Task Orden_terminal_rechaza_modificar_otros_datos_y_exige_permiso_para_corregir_identificacion(
        EstadoOrdenServicio estadoTerminal)
    {
        var ingresoOriginal = new DateTime(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc);
        var cierre = new DateTime(2026, 11, 12, 22, 0, 0, DateTimeKind.Utc);
        var ordenId = await SembrarOrdenEnEstadoAsync(
            estadoTerminal,
            numeroOrden: $"BLK-{(int)estadoTerminal}-1",
            fechaIngreso: ingresoOriginal,
            fechaSalida: estadoTerminal == EstadoOrdenServicio.Entregada ? cierre : null,
            fechaCierre: cierre);

        // 1. Intentar cambiar otros datos (Observaciones, MotivoFalla o Diagnóstico) se rechaza incluso con permiso
        var intentaOtrosDatos = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(Observaciones: "Intento no autorizado", NumeroOrden: "BLK-NUEVO"),
            puedeCorregirCerradas: true));
        Assert.Equal(ServiceResultStatus.ValidationError, intentaOtrosDatos.Status);

        // 2. Intentar cambiar solo NumeroOrden por ActualizarAsync SIN permiso específico devuelve Forbidden
        var sinPermiso = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>().ActualizarAsync(
            ordenId,
            new ActualizarOrdenServicioRequest(NumeroOrden: "BLK-NUEVO"),
            puedeCorregirCerradas: false));
        Assert.Equal(ServiceResultStatus.Forbidden, sinPermiso.Status);

        // 3. Intentar fecha de ingreso posterior a cierre/salida se rechaza
        var ingresoDespuesDeCierre = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .ActualizarIdentificacionAsync(
                ordenId,
                new ActualizarIdentificacionOrdenRequest(FechaIngreso: cierre.AddHours(2))));
        Assert.Equal(ServiceResultStatus.ValidationError, ingresoDespuesDeCierre.Status);

        // 4. Ningún dato de la orden fue alterado
        var guardada = await _identity.ConAsync(sp => sp.GetRequiredService<ApplicationDbContext>()
            .OrdenesServicio.AsNoTracking().SingleAsync(o => o.Id == ordenId));
        Assert.Equal($"BLK-{(int)estadoTerminal}-1", guardada.NumeroOrden);
        Assert.Equal(ingresoOriginal, guardada.FechaIngreso);
        Assert.Equal("Obs original", guardada.Observaciones);
        Assert.Equal("Diagnóstico original", guardada.Diagnostico);
    }

    [Fact]
    public async Task Rechaza_duplicado_al_editar_numero_en_orden_cerrada()
    {
        var fecha = new DateTime(2026, 11, 10, 15, 0, 0, DateTimeKind.Utc);
        await SembrarOrdenEnEstadoAsync(EstadoOrdenServicio.Abierta, "OS-OCUPADO", fecha);
        var entregadaId = await SembrarOrdenEnEstadoAsync(
            EstadoOrdenServicio.Entregada, "OS-ENTREGADA", fecha, fechaSalida: fecha.AddDays(1), fechaCierre: fecha.AddDays(1));

        var conflicto = await _identity.ConAsync(sp => sp.GetRequiredService<OrdenServicioService>()
            .ActualizarIdentificacionAsync(entregadaId, new ActualizarIdentificacionOrdenRequest(NumeroOrden: "os-ocupado")));
        Assert.Equal(ServiceResultStatus.Conflict, conflicto.Status);
    }

    [Fact]
    public async Task Permiso_editar_identificacion_se_siembra_solo_para_Gerencia_y_Recepcion()
    {
        await _identity.SembrarRolesAsync();

        var rolesConPermiso = await _identity.ConAsync(sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            return ctx.RolPermisos
                .Where(rp => rp.Permiso.Codigo == PermisosDefinidos.OrdenesEditarIdentificacion && rp.Rol.Activo)
                .Select(rp => rp.Rol.Nombre)
                .ToListAsync();
        });

        Assert.Contains(RolesDefinidos.GerenciaAdmin, rolesConPermiso);
        Assert.Contains(RolesDefinidos.Recepcion, rolesConPermiso);
        Assert.DoesNotContain(RolesDefinidos.Tecnico, rolesConPermiso);
        Assert.DoesNotContain(RolesDefinidos.Vendedor, rolesConPermiso);
        Assert.DoesNotContain(RolesDefinidos.Cliente, rolesConPermiso);
    }
}

using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.BorradoresTrabajo;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Data.Seed;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Pruebas de integración reales contra una base de datos PostgreSQL local EFÍMERA y AISLADA
/// (<c>crm_borradores_ephemeral_&lt;id&gt;</c>), creada al iniciar la clase y eliminada al terminar.
/// Valida migración real, RolSeeder idempotente, bloqueos <c>SELECT ... FOR UPDATE</c> (A-04 y M-05),
/// concurrencia real sobre conexiones independientes y rollback transaccional de stock.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BorradoresTrabajoPostgresTests : IAsyncLifetime
{
    private const string PrefijoDbEfimera = "crm_borradores_ephemeral_";
    private const string MigracionAnterior = "20261217041134_AgregarDescuentoGlobal";
    private const string MigracionBorradores = "20261225021413_AgregarBorradoresTrabajoTecnico";

    private string _adminConnectionString = string.Empty;
    private string _ephemeralConnectionString = string.Empty;
    private string _ephemeralDbName = string.Empty;

    public async Task InitializeAsync()
    {
        var baseConn = ObtenerCadenaBaseLocal();
        var baseBuilder = new NpgsqlConnectionStringBuilder(baseConn);
        var host = baseBuilder.Host?.Trim().ToLowerInvariant();
        if (host is not ("localhost" or "127.0.0.1" or "::1"))
        {
            throw new InvalidOperationException($"[SEGURIDAD] Host no permitido para prueba aislada: '{host}'.");
        }

        _ephemeralDbName = $"{PrefijoDbEfimera}{Guid.NewGuid():N}"[..40];
        if (!_ephemeralDbName.StartsWith(PrefijoDbEfimera, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("[SEGURIDAD] Nombre de BD efímera inválido.");
        }

        var adminBuilder = new NpgsqlConnectionStringBuilder(baseConn) { Database = "postgres" };
        _adminConnectionString = adminBuilder.ConnectionString;

        var ephBuilder = new NpgsqlConnectionStringBuilder(baseConn) { Database = _ephemeralDbName };
        _ephemeralConnectionString = ephBuilder.ConnectionString;

        await using (var adminConn = new NpgsqlConnection(_adminConnectionString))
        {
            await adminConn.OpenAsync();
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_ephemeralDbName}\";", adminConn);
            await cmd.ExecuteNonQueryAsync();
        }

        await using var ctx = CrearContexto();
        await ctx.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_ephemeralDbName) || !_ephemeralDbName.StartsWith(PrefijoDbEfimera, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            await using var adminConn = new NpgsqlConnection(_adminConnectionString);
            await adminConn.OpenAsync();
            await using var terminate = new NpgsqlCommand(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @db AND pid <> pg_backend_pid();",
                adminConn);
            terminate.Parameters.AddWithValue("db", _ephemeralDbName);
            await terminate.ExecuteNonQueryAsync();

            await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_ephemeralDbName}\";", adminConn);
            await drop.ExecuteNonQueryAsync();
        }
        catch
        {
            // No bloquear finalización de pruebas si falló la creación inicial
        }
    }

    private ApplicationDbContext CrearContexto()
    {
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(_ephemeralConnectionString)
            .Options;
        return new ApplicationDbContext(opts);
    }

    private static (BorradorTrabajoService Service, ApplicationDbContext Db) CrearServicio(string connectionString)
    {
        var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        var db = new ApplicationDbContext(opts);
        var auditoria = new AuditoriaService(db);
        var configuracion = new ConfiguracionService(db);
        var ordenService = new OrdenServicioService(db, null!, configuracion, auditoria);
        var borradorService = new BorradorTrabajoService(db, ordenService, auditoria);
        return (borradorService, db);
    }

    private static string ObtenerCadenaBaseLocal()
    {
        var envConn = Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");
        if (!string.IsNullOrWhiteSpace(envConn))
        {
            return envConn;
        }

        var config = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddUserSecrets(typeof(ApplicationDbContext).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();

        return config.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=";
    }

    private async Task<(Guid GerenciaId, Guid TecnicoAId, Guid TecnicoBId, Guid OrdenAId, Guid OrdenBId, Guid ProdAId, Guid ProdBId)> SembrarBaseAsync()
    {
        await using var db = CrearContexto();
        await RolSeeder.SeedAsync(db);
        var roles = await db.Roles.ToDictionaryAsync(r => r.Nombre, r => r.Id);

        Usuario NuevoUsuario(string nombre, string email, string rol)
        {
            var u = new Usuario { Id = Guid.NewGuid(), UserName = email, Email = email, NombreCompleto = nombre, Activo = true };
            db.Usuarios.Add(u);
            db.UsuarioRoles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = roles[rol] });
            return u;
        }

        var sufijo = Guid.NewGuid().ToString("N")[..6];
        var gerencia = NuevoUsuario("Gerente PG", $"ger-{sufijo}@pg.local", RolesDefinidos.GerenciaAdmin);
        var tecA = NuevoUsuario("Tecnico A PG", $"teca-{sufijo}@pg.local", RolesDefinidos.Tecnico);
        var tecB = NuevoUsuario("Tecnico B PG", $"tecb-{sufijo}@pg.local", RolesDefinidos.Tecnico);

        var cliente = new Cliente
        {
            Id = Guid.NewGuid(),
            NombreCompleto = $"Cliente PG {sufijo}",
            DocumentoIdentidad = $"40{sufijo}",
            Activo = true
        };
        var vehiculo = new Vehiculo
        {
            Id = Guid.NewGuid(),
            ClienteId = cliente.Id,
            Marca = "Yamaha",
            Modelo = "MT-03",
            Placa = $"PG-{sufijo[..3]}",
            Activo = true
        };
        var osA = new OrdenServicio
        {
            Id = Guid.NewGuid(),
            NumeroOrden = $"OS-PG-A-{sufijo}",
            ClienteId = cliente.Id,
            VehiculoId = vehiculo.Id,
            TecnicoAsignadoId = tecA.Id,
            Estado = EstadoOrdenServicio.EnProceso,
            FechaIngreso = DateTime.UtcNow.AddHours(-2),
            FechaApertura = DateTime.UtcNow.AddHours(-2),
            Activo = true
        };
        var osB = new OrdenServicio
        {
            Id = Guid.NewGuid(),
            NumeroOrden = $"OS-PG-B-{sufijo}",
            ClienteId = cliente.Id,
            VehiculoId = vehiculo.Id,
            TecnicoAsignadoId = tecB.Id,
            Estado = EstadoOrdenServicio.EnProceso,
            FechaIngreso = DateTime.UtcNow.AddHours(-2),
            FechaApertura = DateTime.UtcNow.AddHours(-2),
            Activo = true
        };
        var cat = new CategoriaProducto
        {
            Id = Guid.NewGuid(),
            Nombre = $"Cat PG {sufijo}",
            Activo = true
        };
        var prodA = new Producto
        {
            Id = Guid.NewGuid(),
            CategoriaId = cat.Id,
            Codigo = $"PGA-{sufijo}",
            Nombre = "Filtro PG A",
            Unidad = "UND",
            PrecioVenta = 40m,
            PrecioIncluyeIgv = true,
            Costo = 18m,
            StockActual = 5,
            Tipo = TipoProducto.Repuesto,
            Activo = true
        };
        var prodB = new Producto
        {
            Id = Guid.NewGuid(),
            CategoriaId = cat.Id,
            Codigo = $"PGB-{sufijo}",
            Nombre = "Bujía PG B",
            Unidad = "UND",
            PrecioVenta = 30m,
            PrecioIncluyeIgv = true,
            Costo = 12m,
            StockActual = 5,
            Tipo = TipoProducto.Repuesto,
            Activo = true
        };

        db.AddRange(cliente, vehiculo, osA, osB, cat, prodA, prodB);
        await db.SaveChangesAsync();
        return (gerencia.Id, tecA.Id, tecB.Id, osA.Id, osB.Id, prodA.Id, prodB.Id);
    }

    [Fact]
    public async Task PG01_MigracionYRolSeeder_AplicaSobreBaseExistenteRevocaAgregarItemsATecnicoYEsIdempotente()
    {
        await using var ctx = CrearContexto();
        var migrator = ctx.Database.GetService<IMigrator>();

        // 1. Bajar a la migración inmediatamente anterior y simular base existente con Técnico teniendo ordenes.agregar_items
        await migrator.MigrateAsync(MigracionAnterior);
        await RolSeeder.SeedAsync(ctx);

        var rolTec = await ctx.Roles.SingleAsync(r => r.Nombre == RolesDefinidos.Tecnico);
        var permAgregar = await ctx.Permisos.SingleAsync(p => p.Codigo == PermisosDefinidos.OrdenesAgregarItems);
        if (!await ctx.RolPermisos.AnyAsync(rp => rp.RolId == rolTec.Id && rp.PermisoId == permAgregar.Id))
        {
            ctx.RolPermisos.Add(new RolPermiso { RolId = rolTec.Id, PermisoId = permAgregar.Id });
            await ctx.SaveChangesAsync();
        }

        // 2. Aplicar la migración nueva y correr RolSeeder dos veces (idempotencia)
        await migrator.MigrateAsync(MigracionBorradores);
        await RolSeeder.SeedAsync(ctx);
        await RolSeeder.SeedAsync(ctx);

        // 3. Verificar tablas e índices únicos reales en PostgreSQL
        await using (var conn = new NpgsqlConnection(_ephemeralConnectionString))
        {
            await conn.OpenAsync();
            await using var cmdTablas = new NpgsqlCommand(
                "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('BorradoresTrabajoOrden', 'ItemsBorradorTrabajoOrden', 'HistorialBorradoresTrabajoOrden');",
                conn);
            Assert.Equal(3, Convert.ToInt32(await cmdTablas.ExecuteScalarAsync()));

            await using var cmdIndices = new NpgsqlCommand(
                "SELECT COUNT(*) FROM pg_indexes WHERE schemaname = 'public' AND indexname IN ('IX_BorradoresTrabajoOrden_OrdenServicioId_NumeroSecuencia', 'IX_ItemsBorradorTrabajoOrden_DetalleServicioGeneradoId');",
                conn);
            Assert.Equal(2, Convert.ToInt32(await cmdIndices.ExecuteScalarAsync()));
        }

        // 4. Verificar matriz efectiva de permisos en BD real
        var permisosPorRol = await ctx.RolPermisos
            .Include(rp => rp.Rol)
            .Include(rp => rp.Permiso)
            .GroupBy(rp => rp.Rol.Nombre)
            .ToDictionaryAsync(g => g.Key, g => g.Select(x => x.Permiso.Codigo).ToHashSet());

        Assert.DoesNotContain(PermisosDefinidos.OrdenesAgregarItems, permisosPorRol[RolesDefinidos.Tecnico]);
        Assert.Contains(PermisosDefinidos.OrdenesBorradoresCrear, permisosPorRol[RolesDefinidos.Tecnico]);
        Assert.DoesNotContain(PermisosDefinidos.OrdenesBorradoresRevisar, permisosPorRol[RolesDefinidos.Tecnico]);

        Assert.Contains(PermisosDefinidos.OrdenesAgregarItems, permisosPorRol[RolesDefinidos.Recepcion]);
        Assert.DoesNotContain(PermisosDefinidos.OrdenesBorradoresCrear, permisosPorRol[RolesDefinidos.Recepcion]);
        Assert.DoesNotContain(PermisosDefinidos.OrdenesBorradoresVerTodos, permisosPorRol[RolesDefinidos.Recepcion]);
        Assert.DoesNotContain(PermisosDefinidos.OrdenesBorradoresRevisar, permisosPorRol[RolesDefinidos.Recepcion]);
        Assert.DoesNotContain(PermisosDefinidos.OrdenesBorradoresAplicar, permisosPorRol[RolesDefinidos.Recepcion]);

        Assert.Contains(PermisosDefinidos.OrdenesBorradoresVerTodos, permisosPorRol[RolesDefinidos.GerenciaAdmin]);
        Assert.Contains(PermisosDefinidos.OrdenesBorradoresRevisar, permisosPorRol[RolesDefinidos.GerenciaAdmin]);
        Assert.Contains(PermisosDefinidos.OrdenesBorradoresAplicar, permisosPorRol[RolesDefinidos.GerenciaAdmin]);
    }

    [Fact]
    public async Task PG02_M05_CreacionConcurrenteDeBorradores_SerializaConForUpdateYGeneraSecuenciasUnicas()
    {
        var (_, tecAId, _, osAId, _, _, _) = await SembrarBaseAsync();

        var tareas = Enumerable.Range(1, 6).Select(i => Task.Run(async () =>
        {
            var (svc, db) = CrearServicio(_ephemeralConnectionString);
            await using (db)
            {
                return await svc.CrearAsync(
                    osAId,
                    new CrearBorradorTrabajoRequest(
                        Titulo: $"Concurrente PG {i}",
                        Items: [new ItemBorradorTrabajoRequest(TipoConceptoBorrador.TrabajoRealizado, Descripcion: $"Trabajo {i}", Cantidad: 1m)]),
                    tecAId,
                    soloOrdenAsignada: true);
            }
        })).ToArray();

        var resultados = await Task.WhenAll(tareas);
        Assert.All(resultados, r => Assert.True(r.IsSuccess, $"Error inesperado: {r.Error}"));

        var secuencias = resultados.Select(r => r.Data!.NumeroSecuencia).OrderBy(x => x).ToList();
        Assert.Equal([1, 2, 3, 4, 5, 6], secuencias);
    }

    [Fact]
    public async Task PG03_A04_AplicacionConcurrenteConProductosEnOrdenInverso_BloqueoDeterministaYRollbackRealDeStock()
    {
        var (gerId, tecAId, tecBId, osAId, osBId, prodAId, prodBId) = await SembrarBaseAsync();

        Guid bor1Id, b1ItA, b1ItB, bor2Id, b2ItB, b2ItA;
        {
            var (svc, db) = CrearServicio(_ephemeralConnectionString);
            await using (db)
            {
                var r1 = await svc.CrearAsync(osAId, new CrearBorradorTrabajoRequest(
                    Items:
                    [
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodAId, Cantidad: 3m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodBId, Cantidad: 3m),
                    ],
                    EnviarARevision: true), tecAId, soloOrdenAsignada: true);
                var r2 = await svc.CrearAsync(osBId, new CrearBorradorTrabajoRequest(
                    Items:
                    [
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodBId, Cantidad: 3m),
                        new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodAId, Cantidad: 3m),
                    ],
                    EnviarARevision: true), tecBId, soloOrdenAsignada: true);

                Assert.True(r1.IsSuccess);
                Assert.True(r2.IsSuccess);
                bor1Id = r1.Data!.Id;
                b1ItA = r1.Data.Items[0].Id;
                b1ItB = r1.Data.Items[1].Id;
                bor2Id = r2.Data!.Id;
                b2ItB = r2.Data.Items[0].Id;
                b2ItA = r2.Data.Items[1].Id;

                Assert.True((await svc.RevisarAsync(bor1Id, new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar), gerId)).IsSuccess);
                Assert.True((await svc.RevisarAsync(bor2Id, new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar), gerId)).IsSuccess);
            }
        }

        // Dos conexiones PostgreSQL reales compitiendo con [ProdA, ProdB] vs [ProdB, ProdA] sobre stock=5 pidiendo 3 c/u
        var t1 = Task.Run(async () =>
        {
            var (svc, db) = CrearServicio(_ephemeralConnectionString);
            await using (db)
            {
                return await svc.AplicarAOrdenAsync(bor1Id, new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(b1ItA, TipoItemServicio.Repuesto, 3, ProductoId: prodAId),
                    new ItemAplicarBorradorRequest(b1ItB, TipoItemServicio.Repuesto, 3, ProductoId: prodBId),
                ]), gerId, puedeModificarPrecios: true);
            }
        });

        var t2 = Task.Run(async () =>
        {
            var (svc, db) = CrearServicio(_ephemeralConnectionString);
            await using (db)
            {
                return await svc.AplicarAOrdenAsync(bor2Id, new AplicarBorradorAOrdenRequest(
                [
                    new ItemAplicarBorradorRequest(b2ItB, TipoItemServicio.Repuesto, 3, ProductoId: prodBId),
                    new ItemAplicarBorradorRequest(b2ItA, TipoItemServicio.Repuesto, 3, ProductoId: prodAId),
                ]), gerId, puedeModificarPrecios: true);
            }
        });

        var res = await Task.WhenAll(t1, t2);
        Assert.Single(res, r => r.IsSuccess);
        Assert.Single(res, r => r.Status == ServiceResultStatus.ValidationError);

        await using var verif = CrearContexto();
        var stockA = (await verif.Productos.SingleAsync(p => p.Id == prodAId)).StockActual;
        var stockB = (await verif.Productos.SingleAsync(p => p.Id == prodBId)).StockActual;
        Assert.Equal(2, stockA);
        Assert.Equal(2, stockB);

        // Solo la OS ganadora tiene detalles (2) y movimientos (2); la perdedora queda en 0 tras rollback real
        var detallesOsA = await verif.DetallesServicio.CountAsync(d => d.OrdenServicioId == osAId && d.Activo);
        var detallesOsB = await verif.DetallesServicio.CountAsync(d => d.OrdenServicioId == osBId && d.Activo);
        Assert.Equal(2, detallesOsA + detallesOsB);
        Assert.True((detallesOsA == 2 && detallesOsB == 0) || (detallesOsA == 0 && detallesOsB == 2));
    }

    [Fact]
    public async Task PG04_AplicacionConcurrenteDelMismoBorrador_EsIdempotenteConForUpdateYEvitaDuplicados()
    {
        var (gerId, tecAId, _, osAId, _, prodAId, _) = await SembrarBaseAsync();

        Guid borId, itemId;
        {
            var (svc, db) = CrearServicio(_ephemeralConnectionString);
            await using (db)
            {
                var r = await svc.CrearAsync(osAId, new CrearBorradorTrabajoRequest(
                    Items: [new ItemBorradorTrabajoRequest(TipoConceptoBorrador.Repuesto, ProductoId: prodAId, Cantidad: 2m)],
                    EnviarARevision: true), tecAId, soloOrdenAsignada: true);
                borId = r.Data!.Id;
                itemId = r.Data.Items[0].Id;
                await svc.RevisarAsync(borId, new RevisarBorradorTrabajoRequest(AccionRevisionBorrador.Aprobar), gerId);
            }
        }

        var tareas = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            var (svc, db) = CrearServicio(_ephemeralConnectionString);
            await using (db)
            {
                return await svc.AplicarAOrdenAsync(borId, new AplicarBorradorAOrdenRequest(
                    [new ItemAplicarBorradorRequest(itemId, TipoItemServicio.Repuesto, 2, ProductoId: prodAId)]),
                    gerId, puedeModificarPrecios: true);
            }
        })).ToArray();

        var res = await Task.WhenAll(tareas);
        Assert.Single(res, r => r.IsSuccess);
        Assert.Single(res, r => r.Status == ServiceResultStatus.Conflict);

        await using var verif = CrearContexto();
        Assert.Equal(3, (await verif.Productos.SingleAsync(p => p.Id == prodAId)).StockActual);
        Assert.Equal(1, await verif.DetallesServicio.CountAsync(d => d.OrdenServicioId == osAId && d.Activo));
    }
}

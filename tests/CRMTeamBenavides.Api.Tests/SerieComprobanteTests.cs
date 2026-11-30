using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Data.Seed;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Correlativo del facturador con bloqueo de fila sobre <see cref="SerieComprobante"/>,
/// en reemplazo de MAX()+1. (El bloqueo FOR UPDATE solo aplica en PostgreSQL; aquí se
/// valida la lógica de reserva en memoria.)
/// </summary>
public class SerieComprobanteTests
{
    private static ApplicationDbContext CrearContexto() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    [Fact]
    public async Task SerieNueva_ArrancaEnUnoYEsCorrelativa()
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        var n1 = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");
        var n2 = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");
        var n3 = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");

        Assert.Equal(1, n1);
        Assert.Equal(2, n2);
        Assert.Equal(3, n3);
    }

    [Fact]
    public async Task SeriesDistintas_LlevanCorrelativosIndependientes()
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        var boleta = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");
        var factura = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Factura, "F001");

        Assert.Equal(1, boleta);
        Assert.Equal(1, factura);
    }

    [Fact]
    public async Task NumeroInicialConfigurado_ActuaComoPiso()
    {
        using var context = CrearContexto();
        context.SeriesComprobante.Add(new SerieComprobante
        {
            TipoComprobante = TipoComprobante.Factura,
            Serie = "F001",
            NumeroInicial = 923,
            UltimoNumero = 0,
            Activo = true
        });
        await context.SaveChangesAsync();

        var service = new SerieComprobanteService(context);
        var primero = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Factura, "F001");
        var segundo = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Factura, "F001");

        Assert.Equal(923, primero);
        Assert.Equal(924, segundo);
    }

    [Fact]
    public async Task ContadorNuevo_ContinuaDesdeComprobantesHeredados_SinColisionar()
    {
        using var context = CrearContexto();
        // Comprobante heredado sin contador de serie: la reserva debe continuar desde su número.
        context.Comprobantes.Add(new Comprobante
        {
            VentaId = Guid.NewGuid(),
            Tipo = "Boleta",
            Serie = "B001",
            Numero = "000050",
            Estado = "Emitido",
            Activo = true
        });
        await context.SaveChangesAsync();

        var service = new SerieComprobanteService(context);
        var siguiente = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");

        Assert.Equal(51, siguiente);
    }

    [Fact]
    public async Task Serie_SeNormalizaAMayusculas()
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        var n1 = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "b001");
        var n2 = await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");

        Assert.Equal(1, n1);
        Assert.Equal(2, n2);
        Assert.Single(context.SeriesComprobante.Where(s => s.Serie == "B001"));
    }

    [Fact]
    public async Task Reserva_SerieDeOtroLargo_SeRechaza()
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "BV001"));
    }

    // --- Números escritos a mano ---

    [Fact]
    public async Task NumeroManualMayor_SubeElContador()
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        Assert.Equal(1, await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001"));
        await service.RegistrarNumeroManualAsync(TipoComprobante.Boleta, "B001", "000100");

        Assert.Equal(101, await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001"));
    }

    [Fact]
    public async Task NumeroManualMenor_NoBajaElContador()
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");
        await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");
        await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");
        await service.RegistrarNumeroManualAsync(TipoComprobante.Boleta, "B001", "2");

        Assert.Equal(4, await service.ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001"));
    }

    [Theory]
    [InlineData("B001", "ABC")]
    [InlineData("BV001", "000500")]
    public async Task NumeroManualNoNumericoOSerieDeOtroLargo_NoCreaNiTocaContadores(string serie, string numero)
    {
        using var context = CrearContexto();
        var service = new SerieComprobanteService(context);

        await service.RegistrarNumeroManualAsync(TipoComprobante.Boleta, serie, numero);

        Assert.Empty(context.SeriesComprobante);
    }

    // --- Seeder ---

    [Fact]
    public async Task Seeder_SiembraLasCuatroSeries_YBc01EsNotaDeCredito()
    {
        using var context = CrearContexto();

        await SeriesComprobanteSeeder.SeedAsync(context);
        await SeriesComprobanteSeeder.SeedAsync(context);

        var series = context.SeriesComprobante
            .Select(s => new { s.TipoComprobante, s.Serie })
            .ToList();
        Assert.Equal(4, series.Count);
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.Factura && s.Serie == "F001");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.Boleta && s.Serie == "B001");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.NotaCredito && s.Serie == "FC01");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.NotaCredito && s.Serie == "BC01");
        Assert.All(context.SeriesComprobante, s => Assert.Equal(1, s.NumeroInicial));
    }

    [Fact]
    public async Task Seeder_ConComprobantesHeredados_NoReiniciaElCorrelativo()
    {
        using var context = CrearContexto();
        AgregarComprobanteHeredado(context, "Boleta", "B001", "000050");
        await context.SaveChangesAsync();

        await SeriesComprobanteSeeder.SeedAsync(context);
        var siguiente = await new SerieComprobanteService(context)
            .ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");

        Assert.Equal(51, siguiente);
    }

    [Fact]
    public async Task Seeder_ContadorSembradoEnCero_SeAlineaConLosHeredados()
    {
        using var context = CrearContexto();
        // Estado que dejó la primera versión del seeder: contador en 0 con boletas previas.
        context.SeriesComprobante.Add(new SerieComprobante
        {
            TipoComprobante = TipoComprobante.Boleta,
            Serie = "B001",
            NumeroInicial = 1,
            UltimoNumero = 0,
            Activo = true
        });
        AgregarComprobanteHeredado(context, "Boleta", "B001", "000050");
        await context.SaveChangesAsync();

        await SeriesComprobanteSeeder.SeedAsync(context);
        var siguiente = await new SerieComprobanteService(context)
            .ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B001");

        Assert.Equal(51, siguiente);
    }

    [Fact]
    public async Task Seeder_CorrigeBc01SembradaComoNotaDeDebitoSinUso()
    {
        using var context = CrearContexto();
        context.SeriesComprobante.Add(new SerieComprobante
        {
            TipoComprobante = TipoComprobante.NotaDebito,
            Serie = "BC01",
            NumeroInicial = 1,
            UltimoNumero = 0,
            Activo = true
        });
        await context.SaveChangesAsync();

        await SeriesComprobanteSeeder.SeedAsync(context);

        var bc01 = Assert.Single(context.SeriesComprobante.Where(s => s.Serie == "BC01"));
        Assert.Equal(TipoComprobante.NotaCredito, bc01.TipoComprobante);
    }

    // --- VentaService ---

    [Fact]
    public async Task RegistrarComprobante_NumeroManual_LaNumeracionAutomaticaContinuaDespues()
    {
        using var context = CrearContextoConTransacciones();
        var service = new VentaService(context, new SinAuditoria());
        var venta1 = await AgregarVentaConfirmadaAsync(context);
        var venta2 = await AgregarVentaConfirmadaAsync(context);

        var manual = await service.RegistrarComprobanteAsync(
            venta1.Id, new RegistrarComprobanteRequest("Boleta", Serie: "b001", Numero: "000100"));
        var automatico = await service.RegistrarComprobanteAsync(
            venta2.Id, new RegistrarComprobanteRequest("Boleta"));

        Assert.True(manual.IsSuccess);
        Assert.True(automatico.IsSuccess);
        Assert.Equal("B001", automatico.Data!.Serie);
        Assert.Equal("000101", automatico.Data.Numero);
    }

    [Fact]
    public async Task RegistrarComprobante_SerieDeOtroLargoSinNumero_SeRechazaConMensaje()
    {
        using var context = CrearContextoConTransacciones();
        var service = new VentaService(context, new SinAuditoria());
        var venta = await AgregarVentaConfirmadaAsync(context);

        var resultado = await service.RegistrarComprobanteAsync(
            venta.Id, new RegistrarComprobanteRequest("Boleta", Serie: "BV001"));

        Assert.False(resultado.IsSuccess);
        Assert.Empty(context.Comprobantes);
    }

    [Fact]
    public async Task RegistrarComprobante_SerieDeOtroLargoConNumero_SeRegistraComoAntes()
    {
        using var context = CrearContextoConTransacciones();
        var service = new VentaService(context, new SinAuditoria());
        var venta = await AgregarVentaConfirmadaAsync(context);

        var resultado = await service.RegistrarComprobanteAsync(
            venta.Id, new RegistrarComprobanteRequest("Boleta", Serie: "BV001", Numero: "12"));

        Assert.True(resultado.IsSuccess);
        Assert.Equal("BV001", resultado.Data!.Serie);
        Assert.Equal("12", resultado.Data.Numero);
        Assert.Empty(context.SeriesComprobante);
    }

    private sealed class SinAuditoria : IAuditoriaService
    {
        public Task RegistrarEventoAsync(Guid? usuarioId, string accion, string entidad, string entidadId, object? detalle = null, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private static ApplicationDbContext CrearContextoConTransacciones() =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options);

    private static void AgregarComprobanteHeredado(ApplicationDbContext context, string tipo, string serie, string numero) =>
        context.Comprobantes.Add(new Comprobante
        {
            VentaId = Guid.NewGuid(),
            Tipo = tipo,
            Serie = serie,
            Numero = numero,
            Estado = "Emitido",
            Activo = true
        });

    private static async Task<Venta> AgregarVentaConfirmadaAsync(ApplicationDbContext context)
    {
        var cliente = new Cliente
        {
            Id = Guid.NewGuid(),
            TipoDocumento = TipoDocumentoCliente.DNI,
            NumeroDocumento = Random.Shared.Next(10_000_000, 99_999_999).ToString(),
            NombreCompleto = "Cliente de prueba",
            Activo = true
        };
        var venta = new Venta
        {
            Id = Guid.NewGuid(),
            ClienteId = cliente.Id,
            Cliente = cliente,
            Fecha = DateTime.UtcNow,
            Estado = EstadoVenta.Confirmada,
            SubtotalGravado = 100m,
            MontoIgv = 18m,
            Total = 118m,
            Activo = true
        };
        context.Clientes.Add(cliente);
        context.Ventas.Add(venta);
        await context.SaveChangesAsync();
        return venta;
    }
}

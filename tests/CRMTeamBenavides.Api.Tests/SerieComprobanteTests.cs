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
    public async Task Seeder_SiembraLasSeisSeries03_ConNotasParaFacturasYBoletas()
    {
        using var context = CrearContexto();

        await SeriesComprobanteSeeder.SeedAsync(context);
        await SeriesComprobanteSeeder.SeedAsync(context);

        var series = context.SeriesComprobante
            .Select(s => new { s.TipoComprobante, s.Serie })
            .ToList();
        Assert.Equal(6, series.Count);
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.Factura && s.Serie == "F003");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.Boleta && s.Serie == "B003");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.NotaCredito && s.Serie == "FC03");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.NotaCredito && s.Serie == "BC03");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.NotaDebito && s.Serie == "FD03");
        Assert.Contains(series, s => s.TipoComprobante == TipoComprobante.NotaDebito && s.Serie == "BD03");
        Assert.All(context.SeriesComprobante, s => Assert.Equal(1, s.NumeroInicial));
    }

    [Fact]
    public async Task Seeder_ConComprobantesHeredados_NoReiniciaElCorrelativo()
    {
        using var context = CrearContexto();
        AgregarComprobanteHeredado(context, "Boleta", "B003", "000050");
        await context.SaveChangesAsync();

        await SeriesComprobanteSeeder.SeedAsync(context);
        var siguiente = await new SerieComprobanteService(context)
            .ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B003");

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
            Serie = "B003",
            NumeroInicial = 1,
            UltimoNumero = 0,
            Activo = true
        });
        AgregarComprobanteHeredado(context, "Boleta", "B003", "000050");
        await context.SaveChangesAsync();

        await SeriesComprobanteSeeder.SeedAsync(context);
        var siguiente = await new SerieComprobanteService(context)
            .ReservarSiguienteNumeroAsync(TipoComprobante.Boleta, "B003");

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
            venta1.Id, new RegistrarComprobanteRequest("Boleta", Serie: "b003", Numero: "000100"));
        var automatico = await service.RegistrarComprobanteAsync(
            venta2.Id, new RegistrarComprobanteRequest("Boleta"));

        Assert.True(manual.IsSuccess);
        Assert.True(automatico.IsSuccess);
        Assert.Equal("B003", automatico.Data!.Serie);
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

    [Theory]
    [InlineData(false, CondicionPagoComprobante.Contado)]
    [InlineData(true, CondicionPagoComprobante.Contado)]
    [InlineData(false, CondicionPagoComprobante.Credito)]
    [InlineData(true, CondicionPagoComprobante.Credito)]
    public async Task RegistrarComprobante_GuardaSnapshotYCuotasYLosDevuelveAlConsultar(bool detraccion, CondicionPagoComprobante condicion)
    {
        using var context = CrearContextoConTransacciones();
        var service = new VentaService(context, new SinAuditoria());
        var venta = await AgregarVentaConfirmadaAsync(context);
        context.EmisoresElectronicos.Add(new EmisorElectronico
        {
            CuentaDetracciones = "CUENTA-BN-DE-PRUEBA", MedioPagoDetraccionCodigo = "003", Activo = true
        });
        await context.SaveChangesAsync();
        var montoDetraccion = detraccion ? 14.16m : 0m;
        var neto = venta.Total - montoDetraccion;
        var vencimiento = HoraPeru.Hoy().AddDays(30);
        var cuotas = new CuotaComprobanteRequest[]
        {
            new(2, neto - 50m, vencimiento.AddMonths(1)), new(1, 50m, vencimiento)
        };

        var resultado = await service.RegistrarComprobanteAsync(venta.Id, new RegistrarComprobanteRequest(
            "Factura", TieneDetraccion: detraccion, CondicionPago: condicion, Cuotas: cuotas));

        Assert.True(resultado.IsSuccess, resultado.Error);
        var respuesta = resultado.Data!;
        Assert.Equal("F003", respuesta.Serie);
        Assert.Equal(condicion.ToString(), respuesta.CondicionPago);
        Assert.Equal(detraccion, respuesta.TieneDetraccion);
        Assert.Equal(detraccion ? "1001" : "0101", respuesta.CodigoTipoOperacion);
        Assert.Equal(detraccion ? 14.16m : (decimal?)null, respuesta.DetraccionMonto);
        Assert.Equal(detraccion ? 12m : (decimal?)null, respuesta.DetraccionPorcentaje);
        Assert.Equal(detraccion ? "CUENTA-BN-DE-PRUEBA" : null, respuesta.DetraccionCuentaBanco);
        Assert.Equal(detraccion ? "003" : null, respuesta.DetraccionMedioPagoCodigo);
        Assert.Equal(condicion == CondicionPagoComprobante.Credito ? neto : (decimal?)null, respuesta.MontoNetoPendiente);
        var esperadas = condicion == CondicionPagoComprobante.Credito
            ? cuotas.OrderBy(c => c.Numero).Select(c => new CuotaComprobanteResponse(c.Numero, c.Monto, c.FechaVencimiento)).ToArray()
            : Array.Empty<CuotaComprobanteResponse>();
        Assert.Equal(esperadas, respuesta.Cuotas);

        var emisor = await context.EmisoresElectronicos.SingleAsync();
        emisor.CuentaDetracciones = "OTRA-CUENTA-DE-PRUEBA";
        emisor.MedioPagoDetraccionCodigo = "001";
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var guardado = await context.Comprobantes.AsNoTracking().Include(c => c.Cuotas).SingleAsync();
        Assert.Equal(detraccion ? "020" : null, guardado.DetraccionCodigoBienServicio);
        Assert.Equal(detraccion ? "CUENTA-BN-DE-PRUEBA" : null, guardado.DetraccionCuentaBanco);
        Assert.Equal(detraccion ? "003" : null, guardado.DetraccionMedioPagoCodigo);
        Assert.Equal(esperadas.Length, guardado.Cuotas.Count);
        Assert.All(guardado.Cuotas, c =>
        {
            Assert.True(c.Activo);
            Assert.Equal(guardado.FechaCreacion, c.FechaCreacion);
            Assert.Equal(guardado.Id, c.ComprobanteId);
        });
        var consultado = await service.GetComprobanteAsync(venta.Id);
        Assert.True(consultado.IsSuccess);
        Assert.Equal(esperadas, consultado.Data!.Cuotas);
        Assert.Equal(respuesta.DetraccionCuentaBanco, consultado.Data.DetraccionCuentaBanco);
        context.ChangeTracker.Clear();
        var detalle = await service.GetByIdAsync(venta.Id);
        Assert.True(detalle.IsSuccess);
        Assert.Equal(esperadas, detalle.Data!.Comprobante!.Cuotas);
    }

    [Theory]
    [InlineData("Boleta", "CUENTA-BN-DE-PRUEBA", true, "solo se permite en facturas")]
    [InlineData("Factura", null, true, "Configura la cuenta de detracción del emisor")]
    [InlineData("Factura", "   ", true, "Configura la cuenta de detracción del emisor")]
    [InlineData("Factura", "CUENTA-BN-DE-PRUEBA", false, "Configura la cuenta de detracción del emisor")]
    public async Task RegistrarComprobante_Detraccion_RequiereFacturaYEmisorActivoConCuenta(
        string tipo, string? cuenta, bool activo, string error)
    {
        using var context = CrearContextoConTransacciones();
        var venta = await AgregarVentaConfirmadaAsync(context);
        if (cuenta is not null)
        {
            context.EmisoresElectronicos.Add(new EmisorElectronico { CuentaDetracciones = cuenta, Activo = activo });
            await context.SaveChangesAsync();
        }

        var resultado = await new VentaService(context, new SinAuditoria()).RegistrarComprobanteAsync(
            venta.Id, new RegistrarComprobanteRequest(tipo, TieneDetraccion: true));

        Assert.False(resultado.IsSuccess);
        Assert.Contains(error, resultado.Error);
        Assert.Empty(context.Comprobantes);
        Assert.Empty(context.SeriesComprobante);
    }

    [Theory]
    [InlineData(0, 1, false, "mayor que cero")]
    [InlineData(-100, 1, false, "mayor que cero")]
    [InlineData(11800, 0, false, "posterior a la fecha de emisión")]
    [InlineData(11800, -1, false, "posterior a la fecha de emisión")]
    [InlineData(11798, 1, false, "suma de las cuotas")]
    [InlineData(11802, 1, false, "suma de las cuotas")]
    [InlineData(11800, 1, true, "al menos una cuota")]
    public async Task RegistrarComprobante_Credito_RechazaCuotasInvalidasSinConsumirCorrelativo(
        int centimos, int dias, bool sinCuotas, string error)
    {
        using var context = CrearContextoConTransacciones();
        var venta = await AgregarVentaConfirmadaAsync(context);
        var cuotas = sinCuotas ? null : new CuotaComprobanteRequest[] { new(1, centimos / 100m, HoraPeru.Hoy().AddDays(dias)) };

        var resultado = await new VentaService(context, new SinAuditoria()).RegistrarComprobanteAsync(
            venta.Id, new RegistrarComprobanteRequest("Factura", CondicionPago: CondicionPagoComprobante.Credito, Cuotas: cuotas));

        Assert.False(resultado.IsSuccess);
        Assert.Contains(error, resultado.Error);
        Assert.Empty(context.Comprobantes);
        Assert.Empty(context.SeriesComprobante);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task RegistrarComprobante_Credito_ToleraUnCentimo(int diferenciaCentimos)
    {
        using var context = CrearContextoConTransacciones();
        var venta = await AgregarVentaConfirmadaAsync(context);
        var cuotas = new CuotaComprobanteRequest[] { new(1, venta.Total + diferenciaCentimos / 100m, HoraPeru.Hoy().AddDays(1)) };

        var resultado = await new VentaService(context, new SinAuditoria()).RegistrarComprobanteAsync(
            venta.Id, new RegistrarComprobanteRequest("Factura", CondicionPago: CondicionPagoComprobante.Credito, Cuotas: cuotas));

        Assert.True(resultado.IsSuccess, resultado.Error);
        Assert.Equal(venta.Total, resultado.Data!.MontoNetoPendiente);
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

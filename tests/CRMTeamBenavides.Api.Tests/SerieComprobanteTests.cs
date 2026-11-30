using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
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
}

using ClosedXML.Excel;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Exportacion;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Data.Seed;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CRMTeamBenavides.Api.Tests;

/// <summary>
/// Cobertura integral de descuentos globales en Ventas y Cotizaciones (SUNAT Catálogo 53 código 02):
/// monto fijo con IGV incluido, porcentaje sobre base gravada, ventas mixtas con gratuitas,
/// redondeos de céntimos, cotización → venta, liquidación de OS, permisos (403/Forbidden),
/// pagos y adelantos, no doble aplicación, congelado en comprobante, anulación, auditoría y reportes.
/// </summary>
public class DescuentoGlobalVentasTests
{
    private static ApplicationDbContext CrearContexto(string? nombreBase = null)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase(nombreBase ?? Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        var ctx = new ApplicationDbContext(options);
        if (!ctx.ConfiguracionesEmpresa.Any())
        {
            ctx.ConfiguracionesEmpresa.Add(new ConfiguracionEmpresa
            {
                RazonSocial = "Team Benavides S.R.L.",
                Ruc = "20601234567",
                NombreEmpresa = "Team Benavides Arequipa",
                MonedaBase = "PEN",
                PorcentajeIgv = 18.00m,
                Activo = true,
            });
            ctx.SaveChanges();
        }
        return ctx;
    }

    private static VentaService CrearServicio(ApplicationDbContext ctx, IPoliticaDescuentos? politica = null) =>
        new(ctx, new AuditoriaService(ctx), registroElectronico: null, politicaDescuentos: politica);

    private static async Task<(Guid ClienteId, Guid ProductoGravado100Id, Guid ProductoExonerado50Id, Guid GerenciaId, Guid VendedorId)>
        SembrarCatalogoBaseAsync(ApplicationDbContext ctx)
    {
        var cliente = new Cliente
        {
            NombreCompleto = "Cliente Descuentos",
            DocumentoIdentidad = "74829103",
            NumeroDocumento = "74829103",
            TipoDocumento = TipoDocumentoCliente.DNI,
            Activo = true,
        };
        var categoria = new CategoriaProducto { Nombre = "Repuestos", Activo = true };
        var prodGravado = new Producto
        {
            Codigo = "REP-100",
            Nombre = "Kit Arrastre (S/ 100 con IGV)",
            Categoria = categoria,
            PrecioVenta = 100.00m,
            PrecioIncluyeIgv = true,
            Costo = 50.00m,
            StockActual = 20,
            Activo = true,
        };
        var prodExonerado = new Producto
        {
            Codigo = "EXO-050",
            Nombre = "Artículo Exonerado (S/ 50)",
            Categoria = categoria,
            PrecioVenta = 50.00m,
            PrecioIncluyeIgv = false,
            Costo = 20.00m,
            StockActual = 20,
            Activo = true,
        };
        var gerencia = new Usuario
        {
            UserName = "gerencia@test.pe",
            Email = "gerencia@test.pe",
            NombreCompleto = "Ana Gerencia",
            Activo = true,
        };
        var vendedor = new Usuario
        {
            UserName = "vendedor@test.pe",
            Email = "vendedor@test.pe",
            NombreCompleto = "Luis Vendedor",
            Activo = true,
        };
        var efectivo = new MetodoPago { Codigo = "EFECTIVO", Nombre = "Efectivo", Activo = true };

        ctx.AddRange(cliente, categoria, prodGravado, prodExonerado, gerencia, vendedor, efectivo);
        await ctx.SaveChangesAsync();
        return (cliente.Id, prodGravado.Id, prodExonerado.Id, gerencia.Id, vendedor.Id);
    }

    // -------------------------------------------------------------------------
    // 1. Cálculo puro, fijo con IGV incluido, porcentaje, mixtas y redondeos
    // -------------------------------------------------------------------------

    [Theory]
    [InlineData(84.75, 15.25, 25.00, 21.19, 3.81, 63.56, 11.44, 75.00)]
    [InlineData(100.00, 18.00, 25.00, 21.19, 3.81, 78.81, 14.19, 93.00)]
    [InlineData(8.47, 1.53, 1.00, 0.84, 0.16, 7.63, 1.37, 9.00)]
    [InlineData(8.47, 1.53, 3.00, 2.54, 0.46, 5.93, 1.07, 7.00)]
    public void Calculo_descuento_fijo_con_IGV_incluido_descompone_exactamente_base_e_IGV(
        double baseBruta, double igvBruto, double fijo,
        double espDescBase, double espDescIgv, double espBaseNeta, double espIgvNeto, double espTotalNeto)
    {
        var brutos = new TotalesBrutosVenta((decimal)baseBruta, 0m, 0m, 0m, (decimal)igvBruto, 18m);
        var res = DescuentoGlobalCalculator.Calcular(brutos, new SolicitudDescuentoGlobal(TipoDescuento.MontoFijo, (decimal)fijo, "Ajuste comercial"));

        Assert.True(res.IsSuccess, res.Error);
        var d = res.Data!;
        Assert.Equal((decimal)fijo, d.MontoDescuento);
        Assert.Equal((decimal)espDescBase, d.MontoDescuentoBase);
        Assert.Equal((decimal)espDescIgv, d.MontoDescuentoIgv);
        Assert.Equal((decimal)espBaseNeta, d.SubtotalGravadoNeto);
        Assert.Equal((decimal)espIgvNeto, d.MontoIgvNeto);
        Assert.Equal((decimal)espTotalNeto, d.TotalNeto);
        Assert.Equal(DescuentoGlobalCalculator.CodigoSunatAfectaBase, d.CodigoDescuentoSunat);
        // Invariantes al céntimo
        Assert.Equal(d.MontoDescuento, d.MontoDescuentoBase + d.MontoDescuentoIgv);
        Assert.Equal(d.TotalNeto, d.SubtotalGravadoNeto + d.MontoIgvNeto);
        Assert.Equal(d.TotalBruto - d.MontoDescuento, d.TotalNeto);
    }

    [Fact]
    public void Calculo_porcentual_en_venta_mixta_con_gratuitas_solo_afecta_parte_gravada()
    {
        var brutos = new TotalesBrutosVenta(
            SubtotalGravadoBruto: 100.00m,
            SubtotalExonerado: 50.00m,
            SubtotalInafecto: 20.00m,
            SubtotalGratuito: 30.00m,
            IgvBruto: 18.00m,
            PorcentajeIgv: 18.00m);

        var res = DescuentoGlobalCalculator.Calcular(brutos, new SolicitudDescuentoGlobal(TipoDescuento.Porcentaje, 10m, "Promo cliente frecuente"));

        Assert.True(res.IsSuccess, res.Error);
        var d = res.Data!;
        Assert.Equal(188.00m, d.TotalBruto); // 118 + 50 + 20 (gratuitas no suman)
        Assert.Equal(11.80m, d.MontoDescuento); // 10 % de 118 gravado
        Assert.Equal(10.00m, d.MontoDescuentoBase);
        Assert.Equal(1.80m, d.MontoDescuentoIgv);
        Assert.Equal(90.00m, d.SubtotalGravadoNeto);
        Assert.Equal(16.20m, d.MontoIgvNeto);
        Assert.Equal(0.10000m, d.FactorDescuentoSunat);
        // Exonerado, inafecto y gratuito intactos
        Assert.Equal(50.00m, d.SubtotalExonerado);
        Assert.Equal(20.00m, d.SubtotalInafecto);
        Assert.Equal(30.00m, d.SubtotalGratuito);
        Assert.Equal(176.20m, d.TotalNeto);
    }

    [Fact]
    public void Calculo_porcentual_con_redondeo_de_centimos_mantiene_invariantes()
    {
        var brutos = new TotalesBrutosVenta(84.75m, 0m, 0m, 0m, 15.25m, 18m);

        var diez = DescuentoGlobalCalculator.Calcular(brutos, new SolicitudDescuentoGlobal(TipoDescuento.Porcentaje, 10m, "10% exacto"));
        Assert.True(diez.IsSuccess, diez.Error);
        Assert.Equal(10.00m, diez.Data!.MontoDescuento);
        Assert.Equal(90.00m, diez.Data.TotalNeto);
        Assert.Equal(8.48m, diez.Data.MontoDescuentoBase);
        Assert.Equal(1.52m, diez.Data.MontoDescuentoIgv);
        Assert.Equal(76.27m, diez.Data.SubtotalGravadoNeto);
        Assert.Equal(13.73m, diez.Data.MontoIgvNeto);

        var tercio = DescuentoGlobalCalculator.Calcular(brutos, new SolicitudDescuentoGlobal(TipoDescuento.Porcentaje, 33.33m, "Tercio"));
        Assert.True(tercio.IsSuccess, tercio.Error);
        Assert.Equal(tercio.Data!.MontoDescuento, tercio.Data.MontoDescuentoBase + tercio.Data.MontoDescuentoIgv);
        Assert.Equal(tercio.Data.TotalBruto - tercio.Data.MontoDescuento, tercio.Data.TotalNeto);
        Assert.Equal(tercio.Data.TotalNeto, tercio.Data.SubtotalGravadoNeto + tercio.Data.MontoIgvNeto);
    }

    [Fact]
    public void Rechaza_valores_invalidos_sin_motivo_100_porciento_o_mayor_a_parte_gravada()
    {
        var mixta = new TotalesBrutosVenta(100m, 200m, 0m, 50m, 18m, 18m); // total gravado 118, bruto 318
        var soloExonerada = new TotalesBrutosVenta(0m, 100m, 0m, 20m, 0m, 18m);

        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, -10m, "neg")).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, 0m, "cero")).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, 10m, "   ")).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, 10m, new string('a', 501))).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.Ninguno, 10m, null)).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new((TipoDescuento)99, 10m, "mal")).Status);

        // 100 % y >= total gravado (incluso si es menor al total bruto 318 en venta mixta)
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.Porcentaje, 100m, "total")).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.Porcentaje, 120m, "exceso")).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, 118.00m, "igual gravado")).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, 150.00m, "supera gravado")).Status);

        // Venta sin ítems gravados
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(soloExonerada, new(TipoDescuento.MontoFijo, 10m, "sin gravado")).Status);

        // Redondeo que deja gravado neto en 0.00
        var diezSoles = new TotalesBrutosVenta(8.47m, 0m, 0m, 0m, 1.53m, 18m);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(diezSoles, new(TipoDescuento.Porcentaje, 99.99m, "casi cien")).Status);

        // Política extensible futura (tope configurable por opción)
        var politicaConTope = new PoliticaDescuentosPorDefecto(new PoliticaDescuentosOptions { PorcentajeMaximoGlobal = 15m, MontoMaximoGlobal = 50m });
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.Porcentaje, 20m, "sobre tope"), politicaConTope).Status);
        Assert.Equal(ServiceResultStatus.ValidationError, DescuentoGlobalCalculator.Calcular(mixta, new(TipoDescuento.MontoFijo, 60m, "sobre tope monto"), politicaConTope).Status);
    }

    // -------------------------------------------------------------------------
    // 2. Permisos, creación, edición, no doble aplicación y cotización → venta
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Permiso_descuentos_aplicar_solo_pertenece_a_Gerencia_y_bloquea_con_Forbidden()
    {
        await using var ctx = CrearContexto();
        await RolSeeder.SeedAsync(ctx);
        var rolesConPermiso = await ctx.RolPermisos
            .Where(rp => rp.Permiso.Codigo == PermisosDefinidos.DescuentosAplicar && rp.Rol.Activo)
            .Select(rp => rp.Rol.Nombre)
            .ToListAsync();
        Assert.Equal(new[] { RolesDefinidos.GerenciaAdmin }, rolesConPermiso);

        var (clienteId, prodId, _, gerenciaId, vendedorId) = await SembrarCatalogoBaseAsync(ctx);
        var servicio = CrearServicio(ctx);

        // Sin permiso: rechaza al crear con descuento
        var sinPermisoCrear = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, null, [new(prodId, 1)], EsCotizacion: true,
                TipoDescuento: TipoDescuento.MontoFijo, ValorDescuento: 10m, MotivoDescuento: "Intento"),
            puedeAplicarDescuentos: false, usuarioId: vendedorId);
        Assert.Equal(ServiceResultStatus.Forbidden, sinPermisoCrear.Status);

        // Con permiso (Gerencia): crea cotización con descuento de S/ 20
        var cotiz = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, null, [new(prodId, 1)], EsCotizacion: true,
                TipoDescuento: TipoDescuento.MontoFijo, ValorDescuento: 20m, MotivoDescuento: "Autorizado gerencia"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(cotiz.IsSuccess, cotiz.Error);
        Assert.Equal(80.00m, cotiz.Data!.Total);
        Assert.Equal("Ana Gerencia", cotiz.Data.DescuentoAplicadoPorNombre);
        Assert.NotNull(cotiz.Data.FechaDescuento);

        // Sin permiso: no puede cambiar ni quitar descuento por PUT ni por AplicarDescuentoAsync
        var sinPermisoPut = await servicio.ActualizarAsync(
            cotiz.Data.Id,
            new ActualizarVentaRequest([new(prodId, 1)], TipoDescuento: TipoDescuento.Ninguno),
            puedeAplicarDescuentos: false, usuarioId: vendedorId);
        Assert.Equal(ServiceResultStatus.Forbidden, sinPermisoPut.Status);

        var sinPermisoPatch = await servicio.AplicarDescuentoAsync(
            cotiz.Data.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.MontoFijo, 30m, "Intento"),
            puedeAplicarDescuentos: false, usuarioId: vendedorId);
        Assert.Equal(ServiceResultStatus.Forbidden, sinPermisoPatch.Status);

        // Sin permiso: si edita solo cantidad sin enviar campos de descuento, conserva el descuento y recalcula desde bruto (2 × 100 - 20 = 180)
        var edicionCantidad = await servicio.ActualizarAsync(
            cotiz.Data.Id,
            new ActualizarVentaRequest([new(prodId, 2)]),
            puedeAplicarDescuentos: false, usuarioId: vendedorId);
        Assert.True(edicionCantidad.IsSuccess, edicionCantidad.Error);
        Assert.Equal(200.00m, edicionCantidad.Data!.SubtotalBruto);
        Assert.Equal(20.00m, edicionCantidad.Data.MontoDescuento);
        Assert.Equal(180.00m, edicionCantidad.Data.Total);
        Assert.Equal(gerenciaId, edicionCantidad.Data.DescuentoAplicadoPorId);
    }

    [Fact]
    public async Task Cotizacion_convertida_a_venta_conserva_descuento_y_es_idempotente_ante_cambios_de_IGV()
    {
        await using var ctx = CrearContexto();
        var (clienteId, prodGravadoId, prodExoId, gerenciaId, _) = await SembrarCatalogoBaseAsync(ctx);
        var servicio = CrearServicio(ctx);

        // Cotización mixta: 200 gravado (2×100 con IGV) + 50 exonerado + 100 gratuito (no suma)
        var cotiz = await servicio.CreateAsync(
            new CreateVentaRequest(
                clienteId,
                null,
                [
                    new(prodGravadoId, 2, null, null, TipoAfectacionIgv.Gravado),
                    new(prodExoId, 1, null, null, TipoAfectacionIgv.Exonerado),
                    new(prodGravadoId, 1, null, null, TipoAfectacionIgv.GravadoBonificaciones),
                ],
                EsCotizacion: true,
                TipoDescuento: TipoDescuento.MontoFijo,
                ValorDescuento: 25m,
                MotivoDescuento: "Redondeo comercial"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(cotiz.IsSuccess, cotiz.Error);
        Assert.Equal(250.00m, cotiz.Data!.SubtotalBruto);
        Assert.Equal(25.00m, cotiz.Data.MontoDescuento);
        Assert.Equal(225.00m, cotiz.Data.Total);
        Assert.Equal(50.00m, cotiz.Data.SubtotalExonerado);
        Assert.Equal(100.00m, cotiz.Data.SubtotalGratuito);

        // Aprobar la línea gratuita para poder confirmar la cotización
        var aprob = await servicio.AprobacionGerenciaAsync(
            cotiz.Data.Id,
            new Features.OrdenesServicio.AprobacionGerenciaRequest(EstadoAprobacionGerencia.Aprobado, "Ok"),
            gerenciaId);
        Assert.True(aprob.IsSuccess, aprob.Error);

        // Cambiar IGV global a futuro: la cotización ya persistida NO debe alterarse al confirmar ni consultar
        var config = await ctx.ConfiguracionesEmpresa.FirstAsync();
        config.PorcentajeIgv = 20.00m;
        await ctx.SaveChangesAsync();

        var confirmada = await servicio.ConfirmarCotizacionAsync(cotiz.Data.Id);
        Assert.True(confirmada.IsSuccess, confirmada.Error);
        Assert.Equal("Confirmada", confirmada.Data!.Estado);
        Assert.Equal(225.00m, confirmada.Data.Total);
        Assert.Equal(25.00m, confirmada.Data.MontoDescuento);
        Assert.Equal(18.00m, confirmada.Data.PorcentajeIgvDescuento);
        Assert.Equal(100.00m, confirmada.Data.SubtotalGratuito);

        // Re-aplicar exactamente el mismo descuento no duplica ni genera auditoría extra
        var logsAntes = await ctx.EventosAuditoria.CountAsync(e => e.Entidad == "Venta" && e.EntidadId == cotiz.Data.Id.ToString() && e.Accion == "AplicarDescuento");
        var idempotente = await servicio.AplicarDescuentoAsync(
            cotiz.Data.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.MontoFijo, 25m, "Redondeo comercial"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(idempotente.IsSuccess, idempotente.Error);
        Assert.Equal(225.00m, idempotente.Data!.Total);
        var logsDespues = await ctx.EventosAuditoria.CountAsync(e => e.Entidad == "Venta" && e.EntidadId == cotiz.Data.Id.ToString() && e.Accion == "AplicarDescuento");
        Assert.Equal(logsAntes, logsDespues);

        // Cambiar de fijo S/ 25 a porcentaje 10 % calcula desde el bruto (200 gravado -> 20 desc -> total 230), sin acumular
        var cambiado = await servicio.AplicarDescuentoAsync(
            cotiz.Data.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.Porcentaje, 10m, "Cambio a 10%"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(cambiado.IsSuccess, cambiado.Error);
        Assert.Equal(20.00m, cambiado.Data!.MontoDescuento);
        Assert.Equal(230.00m, cambiado.Data.Total);
    }

    // -------------------------------------------------------------------------
    // 3. Liquidación de OS, pagos/adelantos y congelado en comprobante
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Liquidacion_de_OS_con_descuento_y_adelantos_congela_en_comprobante_y_bloquea_edicion_posterior()
    {
        await using var ctx = CrearContexto();
        var (clienteId, prodId, _, gerenciaId, _) = await SembrarCatalogoBaseAsync(ctx);
        var efectivo = await ctx.MetodosPago.FirstAsync();
        var vehiculo = new Vehiculo { ClienteId = clienteId, Marca = "Yamaha", Modelo = "MT-03", Placa = "DSC-001", Activo = true };
        var orden = new OrdenServicio
        {
            ClienteId = clienteId,
            Vehiculo = vehiculo,
            NumeroOrden = "OS-DSC-01",
            Estado = EstadoOrdenServicio.Lista,
            Activo = true,
        };
        // Servicio gravado S/ 100 con IGV + repuesto gravado S/ 100 con IGV = S/ 200 bruto
        var (baseServ, igvServ, totServ, tasaServ) = OrdenServicioService.CalcularFinanzasLinea(1, PrecioLista.QuitarIgv(100m, 18m), TipoAfectacionIgv.Gravado, 18m, 100m);
        orden.Detalles.Add(new DetalleServicio
        {
            OrdenServicio = orden,
            Descripcion = "Mantenimiento mayor",
            TipoItem = TipoItemServicio.ManoDeObra,
            Cantidad = 1,
            PrecioUnitario = PrecioLista.QuitarIgv(100m, 18m),
            PrecioUnitarioConIgv = 100m,
            TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
            SubtotalGravado = baseServ,
            MontoIgv = igvServ,
            Total = totServ,
            PorcentajeIgvAplicado = tasaServ,
            Activo = true,
        });
        orden.Detalles.Add(new DetalleServicio
        {
            OrdenServicio = orden,
            ProductoId = prodId,
            Descripcion = "Kit Arrastre",
            TipoItem = TipoItemServicio.Repuesto,
            Cantidad = 1,
            PrecioUnitario = PrecioLista.QuitarIgv(100m, 18m),
            PrecioUnitarioConIgv = 100m,
            TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
            SubtotalGravado = baseServ,
            MontoIgv = igvServ,
            Total = totServ,
            PorcentajeIgvAplicado = tasaServ,
            Activo = true,
        });
        OrdenServicioService.RecalcularTotalesOrden(orden);

        // Adelanto previo de S/ 160 en la OS
        var adelanto = new Pago
        {
            OrdenServicio = orden,
            MetodoPago = efectivo,
            Monto = 160.00m,
            EsAnticipo = true,
            Activo = true,
        };
        ctx.AddRange(vehiculo, orden, adelanto);
        await ctx.SaveChangesAsync();

        var servicio = CrearServicio(ctx);

        // Intentar liquidar con S/ 50 de descuento (Total = 150 < adelanto 160) -> rechazado
        var excedeAdelanto = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, orden.Id, null, EsCotizacion: true,
                TipoDescuento: TipoDescuento.MontoFijo, ValorDescuento: 50m, MotivoDescuento: "Excede adelanto"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.Equal(ServiceResultStatus.ValidationError, excedeAdelanto.Status);

        // Liquidar como Cotización de OS con S/ 25 de descuento -> Total = 175, adelanto = 160, saldo = 15
        var liquidadaCotiz = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, orden.Id, null, EsCotizacion: true,
                TipoDescuento: TipoDescuento.MontoFijo, ValorDescuento: 25m, MotivoDescuento: "Cortesía taller"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(liquidadaCotiz.IsSuccess, liquidadaCotiz.Error);
        Assert.Equal(200.00m, liquidadaCotiz.Data!.SubtotalBruto);
        Assert.Equal(25.00m, liquidadaCotiz.Data.MontoDescuento);
        Assert.Equal(175.00m, liquidadaCotiz.Data.Total);
        Assert.Equal(160.00m, liquidadaCotiz.Data.TotalPagado);
        Assert.Equal(15.00m, liquidadaCotiz.Data.Saldo);
        Assert.Equal("Parcial", liquidadaCotiz.Data.EstadoPago);

        // Confirmar la cotización de OS -> pasa a Confirmada conservando exactamente el descuento y saldo
        var ventaConfirmada = await servicio.ConfirmarCotizacionAsync(liquidadaCotiz.Data.Id);
        Assert.True(ventaConfirmada.IsSuccess, ventaConfirmada.Error);
        Assert.Equal(175.00m, ventaConfirmada.Data!.Total);
        Assert.Equal(25.00m, ventaConfirmada.Data.MontoDescuento);
        Assert.Equal(15.00m, ventaConfirmada.Data.Saldo);

        // Registrar comprobante interno -> congela el descuento en Comprobante
        var comp = await servicio.RegistrarComprobanteAsync(
            ventaConfirmada.Data.Id,
            new RegistrarComprobanteRequest("Boleta", Serie: "001", Numero: "000123"),
            gerenciaId);
        Assert.True(comp.IsSuccess, comp.Error);
        Assert.Equal(25.00m, comp.Data!.MontoDescuentoGlobal);
        Assert.Equal(ventaConfirmada.Data.MontoDescuentoBase, comp.Data.MontoDescuentoBase);
        Assert.Equal(ventaConfirmada.Data.MontoDescuentoIgv, comp.Data.MontoDescuentoIgv);
        Assert.Equal("02", comp.Data.CodigoDescuentoSunat);
        Assert.Equal("Cortesía taller", comp.Data.MotivoDescuento);
        Assert.Equal(175.00m, comp.Data.Total);

        // Con comprobante ya emitido, no permite modificar ni quitar el descuento
        var bloqueado = await servicio.AplicarDescuentoAsync(
            ventaConfirmada.Data.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.Ninguno),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.Equal(ServiceResultStatus.ValidationError, bloqueado.Status);
    }

    // -------------------------------------------------------------------------
    // 4. Anulación, auditoría y consistencia de ReporteService y Excel
    // -------------------------------------------------------------------------

    [Fact]
    public async Task Reportes_rentabilidad_excel_y_anulacion_reflejan_descuento_global()
    {
        await using var ctx = CrearContexto();
        var (clienteId, prodGravadoId, _, gerenciaId, _) = await SembrarCatalogoBaseAsync(ctx);
        var servicio = CrearServicio(ctx);

        // Venta 1 confirmada: S/ 100 con IGV (base 84.75, costo 50), descuento S/ 25 (desc base 21.19) -> total 75, ingreso neto 63.56
        var v1 = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, null, [new(prodGravadoId, 1)], EsCotizacion: false,
                TipoDescuento: TipoDescuento.MontoFijo, ValorDescuento: 25m, MotivoDescuento: "Fidelización"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(v1.IsSuccess, v1.Error);

        // Venta 2 confirmada y luego anulada: no debe entrar a rentabilidad, pero sí conserva su historial de descuento
        var v2 = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, null, [new(prodGravadoId, 1)], EsCotizacion: false,
                TipoDescuento: TipoDescuento.Porcentaje, ValorDescuento: 10m, MotivoDescuento: "Venta anulada"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(v2.IsSuccess, v2.Error);
        var anulada = await servicio.AnularAsync(v2.Data!.Id, gerenciaId);
        Assert.True(anulada.IsSuccess, anulada.Error);
        Assert.Equal(10.00m, anulada.Data!.MontoDescuento);
        Assert.Equal(90.00m, anulada.Data.Total);

        var reportes = new ReporteService(ctx, new ExportacionExcelService());

        // Reporte de ventas incluye SubtotalBruto, MontoDescuento y Total
        var lista = await reportes.GetVentasAsync(null, null, EstadoVenta.Confirmada, null);
        var fila = Assert.Single(lista);
        Assert.Equal(100.00m, fila.SubtotalBruto);
        Assert.Equal(25.00m, fila.MontoDescuento);
        Assert.Equal(75.00m, fila.Total);

        // Rentabilidad excluye la anulada y descuenta MontoDescuentoBase (84.75 - 21.19 = 63.56; utilidad = 13.56)
        var rent = await reportes.GetRentabilidadAsync(null, null, null);
        Assert.Equal(63.56m, rent.Resumen.IngresosTotalesSinIgv);
        Assert.Equal(21.19m, rent.Resumen.DescuentosTotalesSinIgv);
        Assert.Equal(50.00m, rent.Resumen.CostoTotalHistorico);
        Assert.Equal(13.56m, rent.Resumen.UtilidadBrutaTotal);
        Assert.Equal(63.56m, rent.DetalleOperaciones.Single().IngresoNeto);
        Assert.Equal(63.56m, rent.DesglosePorTipo.Sum(t => t.IngresoNeto));
        Assert.Equal(63.56m, rent.RankingRepuestos.Sum(r => r.IngresoNeto));

        // Excel de ventas contiene columnas Subtotal (S/), Descuento (S/), Total (S/) y utilidad neta 13.56
        var excelBytes = await reportes.ExportarVentasExcelAsync(new FiltrosVentas(Estado: EstadoVenta.Confirmada), incluirFinanciero: true);
        using var wb = new XLWorkbook(new MemoryStream(excelBytes));
        var ws = wb.Worksheet("Ventas");
        Assert.Equal("Subtotal (S/)", ws.Cell(1, 9).GetString());
        Assert.Equal("Descuento (S/)", ws.Cell(1, 10).GetString());
        Assert.Equal("Total (S/)", ws.Cell(1, 11).GetString());
        Assert.Equal(100.00m, ws.Cell(2, 9).GetValue<decimal>());
        Assert.Equal(25.00m, ws.Cell(2, 10).GetValue<decimal>());
        Assert.Equal(75.00m, ws.Cell(2, 11).GetValue<decimal>());
        Assert.Equal(13.56m, ws.Cell(2, 15).GetValue<decimal>());

        // Auditoría de quitar descuento
        var quitado = await servicio.AplicarDescuentoAsync(
            v1.Data!.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.Ninguno),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(quitado.IsSuccess, quitado.Error);
        Assert.Equal(100.00m, quitado.Data!.Total);
        Assert.Equal(0m, quitado.Data.MontoDescuento);
        Assert.Null(quitado.Data.CodigoDescuentoSunat);

        var acciones = await ctx.EventosAuditoria
            .Where(e => e.Entidad == "Venta" && e.EntidadId == v1.Data.Id.ToString())
            .Select(e => e.Accion)
            .ToListAsync();
        Assert.Contains("AplicarDescuento", acciones);
        Assert.Contains("QuitarDescuento", acciones);
    }

    [Fact]
    public async Task Venta_anulada_no_acepta_descuento_y_liquidacion_directa_de_OS_acepta_PATCH_posterior()
    {
        await using var ctx = CrearContexto();
        var (clienteId, prodId, _, gerenciaId, _) = await SembrarCatalogoBaseAsync(ctx);
        var vehiculo = new Vehiculo { ClienteId = clienteId, Marca = "Yamaha", Modelo = "R15", Placa = "DSC-002", Activo = true };
        var orden = new OrdenServicio
        {
            ClienteId = clienteId,
            Vehiculo = vehiculo,
            NumeroOrden = "OS-DSC-02",
            Estado = EstadoOrdenServicio.Lista,
            Activo = true,
        };
        var (baseLinea, igvLinea, totLinea, tasaLinea) = OrdenServicioService.CalcularFinanzasLinea(1, 100m, TipoAfectacionIgv.Gravado, 18m);
        orden.Detalles.Add(new DetalleServicio
        {
            OrdenServicio = orden,
            Descripcion = "Cambio de embrague",
            TipoItem = TipoItemServicio.Servicio,
            Cantidad = 1,
            PrecioUnitario = 100m,
            TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
            SubtotalGravado = baseLinea,
            MontoIgv = igvLinea,
            Total = totLinea,
            PorcentajeIgvAplicado = tasaLinea,
            Activo = true,
        });
        OrdenServicioService.RecalcularTotalesOrden(orden);
        ctx.AddRange(vehiculo, orden);
        await ctx.SaveChangesAsync();

        var servicio = CrearServicio(ctx);

        // Liquidación directa (Confirmada) sin descuento inicial
        var ventaOs = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, orden.Id, null, EsCotizacion: false),
            puedeAplicarDescuentos: false, usuarioId: null);
        Assert.True(ventaOs.IsSuccess, ventaOs.Error);
        Assert.Equal(118.00m, ventaOs.Data!.Total);

        // Gerencia aplica S/ 18 de descuento vía PATCH antes de emitir comprobante -> Total exacto S/ 100.00
        var conDescuento = await servicio.AplicarDescuentoAsync(
            ventaOs.Data.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.MontoFijo, 18.00m, "Redondeo final"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(conDescuento.IsSuccess, conDescuento.Error);
        Assert.Equal(100.00m, conDescuento.Data!.Total);
        Assert.Equal(84.75m, conDescuento.Data.SubtotalGravado);
        Assert.Equal(15.25m, conDescuento.Data.MontoIgv);
        Assert.Equal("02", conDescuento.Data.CodigoDescuentoSunat);

        // Si se anula la venta, ya no permite modificar descuento
        var vAnular = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, null, [new(prodId, 1)], EsCotizacion: true),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        await servicio.AnularAsync(vAnular.Data!.Id, gerenciaId);
        var descEnAnulada = await servicio.AplicarDescuentoAsync(
            vAnular.Data.Id,
            new AplicarDescuentoVentaRequest(TipoDescuento.MontoFijo, 10m, "No debe"),
            puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.Equal(ServiceResultStatus.ValidationError, descEnAnulada.Status);
    }

    [Fact]
    public async Task Aprobacion_rechazada_de_precio_conserva_y_recalcula_descuento_global_desde_bruto()
    {
        await using var ctx = CrearContexto();
        var (clienteId, prodId, _, gerenciaId, _) = await SembrarCatalogoBaseAsync(ctx);
        var servicio = CrearServicio(ctx);

        // Cotización con precio modificado (S/ 150 en vez de lista S/ 100) y descuento global del 10 %
        var cotiz = await servicio.CreateAsync(
            new CreateVentaRequest(clienteId, null, [new(prodId, 1, PrecioUnitario: 150m)], EsCotizacion: true,
                TipoDescuento: TipoDescuento.Porcentaje, ValorDescuento: 10m, MotivoDescuento: "10% VIP"),
            puedeModificarPrecios: false, puedeAplicarDescuentos: true, usuarioId: gerenciaId);
        Assert.True(cotiz.IsSuccess, cotiz.Error);
        Assert.Equal(135.00m, cotiz.Data!.Total); // 150 - 15

        // Gerencia rechaza el precio modificado -> vuelve a S/ 100 de lista y mantiene el 10 % (Total = S/ 90.00)
        var solicitud = await ctx.SolicitudesAprobacion.SingleAsync(s => s.Entidad == "Venta" && s.EntidadId == cotiz.Data.Id.ToString());
        var aprobacionService = new AprobacionService(ctx, new AuditoriaService(ctx));
        var resRechazo = await aprobacionService.ResolverSolicitudAsync(
            solicitud.Id,
            new Features.Aprobaciones.ResolverSolicitudAprobacionRequest(EstadoAprobacionGerencia.Rechazado, "Usar precio de lista"),
            gerenciaId);
        Assert.True(resRechazo.IsSuccess, resRechazo.Error);

        var recargada = await servicio.GetByIdAsync(cotiz.Data.Id);
        Assert.True(recargada.IsSuccess, recargada.Error);
        Assert.Equal(100.00m, recargada.Data!.SubtotalBruto);
        Assert.Equal(10.00m, recargada.Data.MontoDescuento);
        Assert.Equal(90.00m, recargada.Data.Total);
    }

    [Fact]
    public async Task Orden_servicio_liquidada_con_descuento_refleja_saldo_neto_y_revierte_si_se_anula_venta()
    {
        using var identity = new IdentityDePrueba();
        await identity.ConAsync(async sp =>
        {
            var ctx = sp.GetRequiredService<ApplicationDbContext>();
            var (clienteId, prodId, _, gerenciaId, _) = await SembrarCatalogoBaseAsync(ctx);
            var metodo = new MetodoPago { Codigo = "YAPE_PLIN", Nombre = "Yape / Plin", Activo = true };
            var vehiculo = new Vehiculo
            {
                ClienteId = clienteId,
                Placa = "DSC-202",
                Marca = "Yamaha",
                Modelo = "MT-03",
                TipoUnidad = TipoUnidad.Motocicleta,
                TipoMedidor = TipoMedidor.Kilometraje,
                Activo = true,
            };
            var orden = new OrdenServicio
            {
                ClienteId = clienteId,
                Vehiculo = vehiculo,
                NumeroOrden = "OS-DESC-202",
                Estado = EstadoOrdenServicio.Lista,
                SubtotalGravado = 84.75m,
                MontoIgv = 15.25m,
                Total = 100.00m,
                Activo = true,
                Detalles =
                [
                    new DetalleServicio
                    {
                        ProductoId = prodId,
                        Descripcion = "Repuesto gravado",
                        TipoItem = TipoItemServicio.Repuesto,
                        Cantidad = 1,
                        PrecioUnitario = 84.75m,
                        TipoAfectacionIgv = TipoAfectacionIgv.Gravado,
                        PorcentajeIgvAplicado = 18m,
                        SubtotalGravado = 84.75m,
                        MontoIgv = 15.25m,
                        Total = 100.00m,
                        Activo = true,
                    }
                ]
            };
            ctx.AddRange(metodo, vehiculo, orden);
            await ctx.SaveChangesAsync();

            var ventas = CrearServicio(ctx);
            var ordenes = sp.GetRequiredService<OrdenServicioService>();

            var liquidada = await ventas.CreateAsync(
                new CreateVentaRequest(clienteId, orden.Id, null, EsCotizacion: false,
                    TipoDescuento: TipoDescuento.MontoFijo, ValorDescuento: 20m, MotivoDescuento: "Cortesía taller"),
                puedeAplicarDescuentos: true, usuarioId: gerenciaId);
            Assert.True(liquidada.IsSuccess, liquidada.Error);
            Assert.Equal(80.00m, liquidada.Data!.Total);

            // Pago total neto (S/ 80) -> la OS debe quedar Pagado con saldo 0 tanto en lista como en detalle
            ctx.Pagos.Add(new Pago
            {
                Monto = 80.00m,
                MetodoPagoId = metodo.Id,
                Fecha = DateTime.UtcNow,
                VentaId = liquidada.Data.Id,
                OrdenServicioId = orden.Id,
                UsuarioId = gerenciaId,
                Activo = true,
            });
            await ctx.SaveChangesAsync();

            var detalle = await ordenes.GetByIdAsync(orden.Id);
            Assert.True(detalle.IsSuccess, detalle.Error);
            Assert.Equal(100.00m, detalle.Data!.Total);
            Assert.Equal(20.00m, detalle.Data.MontoDescuentoVenta);
            Assert.Equal(16.95m, detalle.Data.MontoDescuentoBaseVenta);
            Assert.Equal(3.05m, detalle.Data.MontoDescuentoIgvVenta);
            Assert.Equal(12.20m, detalle.Data.MontoIgvVenta);
            Assert.Equal(80.00m, detalle.Data.TotalVenta);
            Assert.Equal(80.00m, detalle.Data.TotalPagado);
            Assert.Equal(0.00m, detalle.Data.Saldo);
            Assert.Equal("Pagado", detalle.Data.EstadoPago);

            var lista = await ordenes.GetAllAsync();
            var fila = Assert.Single(lista, o => o.Id == orden.Id);
            Assert.Equal(20.00m, fila.MontoDescuentoVenta);
            Assert.Equal(80.00m, fila.TotalVenta);
            Assert.Equal(0.00m, fila.Saldo);
            Assert.Equal("Pagado", fila.EstadoPago);

            // Si la venta descontada se anula (sin pagos activos), la OS vuelve a su total bruto
            var pago = await ctx.Pagos.SingleAsync(p => p.OrdenServicioId == orden.Id);
            pago.Activo = false;
            await ctx.SaveChangesAsync();
            var anulada = await ventas.AnularAsync(liquidada.Data.Id, gerenciaId);
            Assert.True(anulada.IsSuccess, anulada.Error);

            var trasAnular = await ordenes.GetByIdAsync(orden.Id);
            Assert.True(trasAnular.IsSuccess, trasAnular.Error);
            Assert.Equal(0.00m, trasAnular.Data!.MontoDescuentoVenta);
            Assert.Null(trasAnular.Data.TotalVenta);
            Assert.Equal(100.00m, trasAnular.Data.Saldo);
            Assert.Equal("Pendiente", trasAnular.Data.EstadoPago);
            return true;
        });
    }
}

using CRMTeamBenavides.Api.Services.ConsultaDocumento;
using CRMTeamBenavides.Api.Features.ConsultaDocumento;
using CRMTeamBenavides.Api.Features.Motos;
using System.Text;
using CRMTeamBenavides.Api.Configuration;
using CRMTeamBenavides.Api.Configuration.Autorizacion;
using CRMTeamBenavides.Api.Features.Auditoria;
using CRMTeamBenavides.Api.Features.Auth;
using CRMTeamBenavides.Api.Features.BorradoresTrabajo;
using CRMTeamBenavides.Api.Features.CajaChica;
using CRMTeamBenavides.Api.Features.CategoriasProducto;
using CRMTeamBenavides.Api.Features.Clientes;
using CRMTeamBenavides.Api.Features.Compras;
using CRMTeamBenavides.Api.Features.Configuracion;
using CRMTeamBenavides.Api.Features.Importaciones;
using CRMTeamBenavides.Api.Features.Notificaciones;
using CRMTeamBenavides.Api.Features.Inventario;
using CRMTeamBenavides.Api.Features.OrdenesServicio;
using CRMTeamBenavides.Api.Features.Permisos;
using CRMTeamBenavides.Api.Features.Roles;
using CRMTeamBenavides.Api.Features.Servicios;
using CRMTeamBenavides.Api.Features.Usuarios;
using CRMTeamBenavides.Api.Features.Vehiculos;
using CRMTeamBenavides.Api.Features.Chatbot;
using CRMTeamBenavides.Api.Features.Dashboard;
using CRMTeamBenavides.Api.Features.Reportes;
using CRMTeamBenavides.Api.Features.Portal;
using CRMTeamBenavides.Api.Features.Ventas;
using CRMTeamBenavides.Api.Features.Fotos;
using CRMTeamBenavides.Api.Features.Yamaha;
using CRMTeamBenavides.Api.Features.WhatsApp;
using CRMTeamBenavides.Api.Features.Citas;
using CRMTeamBenavides.Api.Features.PedidosLima;
using CRMTeamBenavides.Api.Features.Aprobaciones;
using CRMTeamBenavides.Api.Features.Facturacion;
using CRMTeamBenavides.Api.Services;
using CRMTeamBenavides.Api.Services.Almacenamiento;
using CRMTeamBenavides.Api.Services.Exportacion;
using CRMTeamBenavides.Api.Services.Facturacion;
using CRMTeamBenavides.Api.Services.Importacion;
using CRMTeamBenavides.Api.Services.Notificaciones;
using CRMTeamBenavides.Api.Services.Yamaha;
using CRMTeamBenavides.Api.Services.Yamaha.Exportadores;
using CRMTeamBenavides.Api.Services.WhatsApp;
using CRMTeamBenavides.Api.Services.WhatsApp.IA;
using CRMTeamBenavides.Data;
using CRMTeamBenavides.Data.Seed;
using CRMTeamBenavides.Api.Health;
using CRMTeamBenavides.Api.Middleware;
using CRMTeamBenavides.Domain.Entities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// Los comandos de consola (crear-gerencia, configurar-emisor) escriben en la terminal: sin el
// detalle de cada consulta de EF entre sus mensajes.
if (ComandoGerencia.EsComando(args) || ComandoEmisor.EsComando(args))
{
    builder.Logging.AddFilter((_, nivel) => nivel >= LogLevel.Warning);
}

const string CorsPolicyName = "AllowConfiguredOrigins";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();

builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicyName, policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
        else if (builder.Environment.IsDevelopment())
        {
            policy.SetIsOriginAllowed(_ => true)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
    });
});

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// Notificaciones: el interceptor detecta los eventos al guardar y deja los avisos
// en la cola dentro de la misma transacción; el proceso en segundo plano los envía.
builder.Services.Configure<NotificacionesOptions>(builder.Configuration.GetSection(NotificacionesOptions.Seccion));
builder.Services.AddSingleton<NotificacionesInterceptor>();
builder.Services.AddSingleton<IProveedorPush>(sp => PushFirebase.Crear(
    sp.GetRequiredService<IOptions<NotificacionesOptions>>().Value,
    sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddHostedService<EnvioNotificacionesService>();

builder.Services.AddDbContext<ApplicationDbContext>((sp, options) =>
    options
        .UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"))
        .AddInterceptors(sp.GetRequiredService<NotificacionesInterceptor>()));

// Hoy solo firman el token de restablecer contraseña, que se usa en la misma petición.
// En Docker la carpeta es un volumen, para que las llaves sigan después de reiniciar.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("CRMTeamBenavides");
var rutaLlaves = builder.Configuration["DataProtection:RutaLlaves"];
if (!string.IsNullOrWhiteSpace(rutaLlaves))
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(rutaLlaves));
}

builder.Services.AddProxyInverso(builder.Configuration);
builder.Services.AddLimiteLogin();

builder.Services
    .AddIdentityCore<Usuario>(options =>
    {
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredLength = 6;
        SeguridadLogin.ConfigurarBloqueo(options.Lockout);
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders()
    .AddErrorDescriber<SpanishIdentityErrorDescriber>();

var jwtOptionsBuilder = builder.Services
    .AddOptions<JwtSettings>()
    .Bind(builder.Configuration.GetSection(JwtSettings.SectionName))
    .Validate(settings => !string.IsNullOrWhiteSpace(settings.SecretKey),
        "JwtSettings:SecretKey es obligatorio.")
    .Validate(settings => builder.Environment.IsDevelopment() || ValidacionConfiguracionEntorno.EsSecretoValido(
            settings.SecretKey, ValidacionConfiguracionEntorno.LongitudMinimaJwtSecret),
        $"JwtSettings:SecretKey debe tener al menos {ValidacionConfiguracionEntorno.LongitudMinimaJwtSecret} caracteres, entropía suficiente y no contener marcadores placeholder.")
    .Validate(settings => !string.IsNullOrWhiteSpace(settings.Issuer),
        "JwtSettings:Issuer es obligatorio.")
    .Validate(settings => !string.IsNullOrWhiteSpace(settings.Audience),
        "JwtSettings:Audience es obligatorio.")
    .Validate(settings => settings.AccessTokenExpirationMinutes > 0,
        "JwtSettings:AccessTokenExpirationMinutes debe ser mayor que 0.")
    .Validate(settings => settings.RefreshTokenExpirationDays > 0,
        "JwtSettings:RefreshTokenExpirationDays debe ser mayor que 0.");

if (!EF.IsDesignTime)
{
    jwtOptionsBuilder.ValidateOnStart();
}

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtSettings>>((jwtBearerOptions, jwtSettingsOptions) =>
    {
        var jwtSettings = jwtSettingsOptions.Value;

        jwtBearerOptions.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidIssuer = jwtSettings.Issuer,
            ValidAudience = jwtSettings.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SecretKey)),
            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddSingleton<IAuthorizationHandler, PermissionAuthorizationHandler>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("SoloGerencia", policy =>
        policy.RequireRole(RolesDefinidos.GerenciaAdmin));

    options.AddPolicy(OrdenServicioEndpoints.PoliticaVerOrdenes, policy =>
        policy.Requirements.Add(new PermissionRequirement(PermisosDefinidos.OrdenesVerTodas, PermisosDefinidos.OrdenesVerAsignadas)));

    options.AddPolicy(OrdenServicioEndpoints.PoliticaVerPagosOrden, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.VentasVer,
            PermisosDefinidos.VentasCrear,
            PermisosDefinidos.CajaConsultar,
            PermisosDefinidos.PortalAcceso)));

    options.AddPolicy(FotoEndpoints.PoliticaGestionarFotos, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.OrdenesCrear,
            PermisosDefinidos.OrdenesEditar,
            PermisosDefinidos.OrdenesDiagnostico,
            PermisosDefinidos.OrdenesCambiarEstado)));

    options.AddPolicy(InventarioEndpoints.PoliticaVerCostos, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.InventarioEditar,
            PermisosDefinidos.InventarioAjustar,
            PermisosDefinidos.ComprasVer,
            PermisosDefinidos.ComprasRegistrar,
            PermisosDefinidos.ReportesVerFinancieros)));

    options.AddPolicy(BorradorTrabajoEndpoints.PoliticaVerBorradoresOrden, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.OrdenesBorradoresCrear,
            PermisosDefinidos.OrdenesBorradoresVerTodos)));

    options.AddPolicy(OrdenServicioEndpoints.PoliticaAprobacionCliente, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.OrdenesEditar,
            PermisosDefinidos.PortalAcceso,
            PermisosDefinidos.VentasCrear)));

    options.AddPolicy(OrdenServicioEndpoints.PoliticaModificarDetalles, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.OrdenesEditar,
            PermisosDefinidos.OrdenesAgregarItems)));

    options.AddPolicy(VentaEndpoints.PoliticaVerVentas, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.VentasVer,
            PermisosDefinidos.PortalAcceso)));
    options.AddPolicy(FacturacionEndpoints.PoliticaDistribuirComprobantes, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.VentasVer,
            PermisosDefinidos.CajaConsultar,
            PermisosDefinidos.ConfiguracionEditar)));

    // Completar DNI y RUC: quien registra o edita clientes, o registra compras (proveedores).
    options.AddPolicy(ConsultaDocumentoEndpoints.Politica, policy =>
        policy.Requirements.Add(new PermissionRequirement(
            PermisosDefinidos.ClientesCrear,
            PermisosDefinidos.ClientesEditar,
            PermisosDefinidos.ComprasRegistrar)));

    foreach (var permiso in PermisosDefinidos.Todos)
    {
        options.AddPolicy(permiso, policy =>
            policy.Requirements.Add(new PermissionRequirement(permiso)));
    }
});

builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IClienteService, ClienteService>();
builder.Services.AddScoped<IVehiculoService, VehiculoService>();
builder.Services.AddScoped<IRolService, RolService>();
builder.Services.AddScoped<IPermisoService, PermisoService>();
builder.Services.AddScoped<IUsuarioService, UsuarioService>();
builder.Services.AddScoped<IOrdenServicioService, OrdenServicioService>();
builder.Services.AddScoped<IBorradorTrabajoService, BorradorTrabajoService>();
builder.Services.AddScoped<ICategoriaProductoService, CategoriaProductoService>();
builder.Services.AddScoped<IInventarioService, InventarioService>();
builder.Services.AddScoped<MotosService>();
builder.Services.AddSingleton<IPoliticaDescuentos>(sp =>
{
    var opciones = builder.Configuration.GetSection(PoliticaDescuentosOptions.Seccion).Get<PoliticaDescuentosOptions>()
        ?? new PoliticaDescuentosOptions();
    return new PoliticaDescuentosPorDefecto(opciones);
});
builder.Services.AddScoped<IVentaService, VentaService>();
builder.Services.AddScoped<ISerieComprobanteService, SerieComprobanteService>();

// Facturación electrónica SUNAT (Mock por defecto; el envío real llega en el Paso 3).
builder.Services.AddFacturacionElectronica(builder.Configuration);
builder.Services.AddScoped<IPagoService, PagoService>();
builder.Services.AddScoped<IDashboardService, DashboardService>();
builder.Services.AddScoped<IReporteService, ReporteService>();
builder.Services.AddScoped<IChatbotService, ChatbotService>();
builder.Services.AddScoped<IConfiguracionService, ConfiguracionService>();
builder.Services.AddScoped<IServicioService, ServicioService>();
builder.Services.AddScoped<ICajaChicaService, CajaChicaService>();
builder.Services.AddScoped<IPortalService, PortalService>();
builder.Services.Configure<AlmacenamientoOptions>(builder.Configuration.GetSection(AlmacenamientoOptions.SectionName));
builder.Services.AddScoped<IAlmacenamientoArchivoService, AlmacenamientoLocalService>();
builder.Services.AddScoped<IFotoOrdenServicioService, FotoOrdenServicioService>();
builder.Services.AddScoped<IYamahaService, YamahaMockService>();
builder.Services.AddScoped<IYamahaDryRunService, YamahaDryRunService>();
builder.Services.AddSingleton<IYamahaMappingService, YamahaMappingService>();
builder.Services.AddScoped<IYamahaStockExporter, YamahaStockExporter>();
builder.Services.AddScoped<IYamahaVentasExporter, YamahaVentasExporter>();
builder.Services.AddScoped<IYamahaServicioTecnicoExporter, YamahaServicioTecnicoExporter>();
builder.Services.AddScoped<IYamahaWatermarkService, YamahaWatermarkService>();
builder.Services.AddScoped<IYamahaDistributedLock, PostgreSqlYamahaDistributedLock>();
builder.Services.AddScoped<IYamahaSyncOrchestrator, YamahaSyncOrchestrator>();
builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddHostedService<YamahaSyncBackgroundService>();
builder.Services.AddScoped<IExportacionExcelService, ExportacionExcelService>();
builder.Services.AddScoped<IImportadorExcelService, ImportadorExcelService>();
builder.Services.AddScoped<ICitaService, CitaService>();
builder.Services.AddScoped<IPedidoLimaService, PedidoLimaService>();
builder.Services.AddScoped<IAuditoriaService, AuditoriaService>();
builder.Services.AddScoped<IAprobacionService, AprobacionService>();
builder.Services.AddScoped<IProveedorService, ProveedorService>();
builder.Services.AddScoped<ICompraService, CompraService>();
builder.Services.AddScoped<INotificacionService, NotificacionService>();
builder.Services.AddScoped<GerenciaInicialService>();
builder.Services.AddScoped<ActivacionCuentaService>();

// ---------------------------------------------------------------------------
// Yamaha API — infraestructura del conector
// ---------------------------------------------------------------------------
// BaseUrl, AuthHeaderName y AuthHeaderValue deben proveerse en User Secrets o
// variables de entorno. No incluir secretos en appsettings.json.
// El esquema de autenticación exacto (API Key, Bearer, Basic, etc.) debe
// confirmarse con la documentación oficial de Yamaha antes de definir esos valores.
// Las operaciones de negocio reales se agregarán cuando el cliente entregue
// documentación, credenciales y permisos oficiales de Yamaha.
// ---------------------------------------------------------------------------
builder.Services
    .AddOptions<YamahaSettings>()
    .Bind(builder.Configuration.GetSection(YamahaSettings.SectionName));

// DNI y RUC con Decolecta: 5 segundos como máximo; si no responde, el nombre se escribe a mano.
builder.Services.AddMemoryCache();
builder.Services
    .AddOptions<DecolectaSettings>()
    .Bind(builder.Configuration.GetSection(DecolectaSettings.SectionName));
builder.Services.AddHttpClient<IConsultaDocumentoService, DecolectaConsultaDocumentoService>((serviceProvider, client) =>
{
    var settings = serviceProvider.GetRequiredService<IOptions<DecolectaSettings>>().Value;
    client.BaseAddress = new Uri(settings.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 5);
});

builder.Services
    .AddHttpClient<IYamahaApiClient, YamahaApiClient>((serviceProvider, client) =>
    {
        var settings = serviceProvider
            .GetRequiredService<IOptions<YamahaSettings>>()
            .Value;

        if (!string.IsNullOrWhiteSpace(settings.BaseUrl))
            client.BaseAddress = new Uri(settings.BaseUrl);

        client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 30);

        if (!string.IsNullOrWhiteSpace(settings.AuthHeaderName) &&
            !string.IsNullOrWhiteSpace(settings.AuthHeaderValue))
        {
            client.DefaultRequestHeaders.Add(settings.AuthHeaderName, settings.AuthHeaderValue);
        }
    })
    // Evita que LoggingHttpMessageHandler escriba la URI cruda con ?code={Function_Key} en los logs.
    .RemoveAllLoggers();

// ---------------------------------------------------------------------------
// WhatsApp Business Cloud API — infraestructura desacoplada (deshabilitada por defecto)
// ---------------------------------------------------------------------------
builder.Services
    .AddOptions<WhatsAppSettings>()
    .Bind(builder.Configuration.GetSection(WhatsAppSettings.SectionName));

builder.Services
    .AddOptions<WhatsAppAiSettings>()
    .Bind(builder.Configuration.GetSection(WhatsAppAiSettings.SectionName));

builder.Services.AddSingleton<MockWhatsAppProvider>();
builder.Services
    .AddHttpClient<MetaWhatsAppProvider>((serviceProvider, client) =>
    {
        var settings = serviceProvider.GetRequiredService<IOptions<WhatsAppSettings>>().Value;
        client.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 30);
    })
    // Evita que LoggingHttpMessageHandler registre encabezados Authorization Bearer o URLs sensibles.
    .RemoveAllLoggers();

builder.Services.AddScoped<IWhatsAppProvider>(sp =>
{
    var settings = sp.GetRequiredService<IOptionsMonitor<WhatsAppSettings>>().CurrentValue;
    // Si Provider=Meta, siempre resuelve MetaWhatsAppProvider (que rechaza en fail-closed si Enabled=false o faltan credenciales);
    // jamás cae silenciosamente a Mock cuando se pidió Meta.
    return settings.UsaProveedorMeta
        ? sp.GetRequiredService<MetaWhatsAppProvider>()
        : sp.GetRequiredService<MockWhatsAppProvider>();
});
builder.Services.AddSingleton<IWhatsAppVerificadorIdentidad, WhatsAppVerificadorIdentidadNoImplementado>();
builder.Services.AddScoped<IWhatsAppClienteIdentificacionService, WhatsAppClienteIdentificacionService>();
builder.Services.AddScoped<IWhatsAppCrmConsultaService, WhatsAppCrmConsultaService>();
builder.Services.AddScoped<IWhatsAppOutboxService, WhatsAppOutboxService>();

// Fase 3/4 — Inteligencia conversacional WhatsApp (deshabilitada por defecto: WhatsAppAi.Enabled = false, Provider = Mock)
builder.Services
    .AddHttpClient("WhatsAppAiExternal", (serviceProvider, client) =>
    {
        var aiSettings = serviceProvider.GetRequiredService<IOptions<WhatsAppAiSettings>>().Value;
        client.Timeout = TimeSpan.FromSeconds(aiSettings.ObtenerTimeoutSegundosSeguro());
    })
    // Evita que LoggingHttpMessageHandler registre API keys o encabezados Authorization en los logs.
    .RemoveAllLoggers();
builder.Services.AddSingleton<IWhatsAppIntentClassifier, WhatsAppIntentClassifier>();
builder.Services.AddSingleton<MockWhatsAppAiProvider>();
builder.Services.AddSingleton<DisabledExternalWhatsAppAiProvider>();
builder.Services.AddScoped<IWhatsAppAiProvider>(sp =>
{
    var aiSettings = sp.GetRequiredService<IOptionsMonitor<WhatsAppAiSettings>>().CurrentValue;
    return aiSettings.UsaProveedorMock
        ? sp.GetRequiredService<MockWhatsAppAiProvider>()
        : sp.GetRequiredService<DisabledExternalWhatsAppAiProvider>();
});
builder.Services.AddScoped<IWhatsAppAiCrmToolsFacade, WhatsAppAiCrmToolsFacade>();
builder.Services.AddScoped<IWhatsAppEscalamientoService, WhatsAppEscalamientoService>();
builder.Services.AddScoped<IWhatsAppConversacionOrquestador, WhatsAppConversacionOrquestador>();
builder.Services.AddScoped<IWhatsAppAutoResponder, WhatsAppAiAutoResponder>();

builder.Services.AddScoped<IWhatsAppWebhookService, WhatsAppWebhookService>();
builder.Services.AddScoped<IWhatsAppService, WhatsAppService>();
builder.Services.AddHostedService<WhatsAppOutboxBackgroundService>();

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

var app = builder.Build();

if (!EF.IsDesignTime)
{
    ValidacionConfiguracionEntorno.ValidarAlArrancar(app.Environment, app.Configuration);
}

// Primero: lo que sigue tiene que ver el HTTPS y la IP real que reenvía Caddy.
app.UseForwardedHeaders();
app.UseExceptionHandler();

// Configure the HTTP request pipeline and initial seeding.
using (var seedScope = app.Services.CreateScope())
{
    var dbContext = seedScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await RolSeeder.SeedAsync(dbContext);
    await MetodosPagoSeeder.SeedAsync(dbContext);
    await SeriesComprobanteSeeder.SeedAsync(dbContext);

    if (app.Environment.IsDevelopment())
    {
        app.MapOpenApi();
        await DevelopmentUserSeeder.SeedAsync(seedScope.ServiceProvider, app.Configuration);
        await FaqSeeder.SeedAsync(dbContext);
    }
}

// Con los roles ya sembrados, el comando hace lo suyo y termina sin levantar el servidor.
if (ComandoGerencia.EsComando(args))
{
    Environment.ExitCode = await ComandoGerencia.EjecutarAsync(app.Services, args);
    return;
}

if (ComandoEmisor.EsComando(args))
{
    Environment.ExitCode = await ComandoEmisor.EjecutarAsync(app.Services, args);
    return;
}

app.UseHttpsRedirection();
app.UseCors(CorsPolicyName);
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

// /health lo usa el healthcheck interno de Docker (entra por HTTP dentro del contenedor).
// /api/health es el mismo chequeo accesible desde fuera: Caddy solo reenvía /api/* a la API,
// así que un monitor externo contra /health recibiría la web estática con 200 aunque la API esté caída.
app.MapHealthChecks("/health");
app.MapHealthChecks("/api/health");

app.MapAuthEndpoints();
app.MapClienteEndpoints();
app.MapActivacionCuentaEndpoints();
app.MapVehiculoEndpoints();
app.MapRolEndpoints();
app.MapPermisoEndpoints();
app.MapUsuarioEndpoints();
app.MapOrdenServicioEndpoints();
app.MapBorradorTrabajoEndpoints();
app.MapCategoriaProductoEndpoints();
app.MapInventarioEndpoints();
app.MapMotoEndpoints();
app.MapConsultaDocumentoEndpoints();
app.MapVentaEndpoints();
app.MapFacturacionEndpoints();
app.MapDashboardEndpoints();
app.MapReporteEndpoints();
app.MapChatbotEndpoints();
app.MapConfiguracionEndpoints();
app.MapServicioEndpoints();
app.MapCajaChicaEndpoints();
app.MapAuditoriaEndpoints();
app.MapPortalEndpoints();
app.MapFotoEndpoints();
app.MapYamahaEndpoints();
app.MapWhatsAppEndpoints();
app.MapCitaEndpoints();
app.MapPedidoLimaEndpoints();
app.MapAprobacionEndpoints();
app.MapCompraEndpoints();
app.MapNotificacionEndpoints();
app.MapImportacionEndpoints();

app.Run();

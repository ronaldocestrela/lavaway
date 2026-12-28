using System.Text;
using CarWashSaaS.Api.Endpoints;
using CarWashSaaS.Api.Hubs;
using CarWashSaaS.Api.Logging;
using CarWashSaaS.Api.Middleware;
using CarWashSaaS.Api.Services;
using CarWashSaaS.Billing.Application;
using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Billing.Infrastructure;
using CarWashSaaS.Billing.Infrastructure.Gateways;
using CarWashSaaS.Billing.Infrastructure.Repositories;
using CarWashSaaS.Billing.Infrastructure.Security;
using CarWashSaaS.Billing.Infrastructure.Webhooks;
using CarWashSaaS.Identity.Application;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Identity.Infrastructure;
using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Application;
using CarWashSaaS.Tenants.Infrastructure;
using CarWashSaaS.WhatsApp.Application;
using CarWashSaaS.WhatsApp.Infrastructure;
using CarWashSaaS.WhatsApp.Infrastructure.Repositories;
using CarWashSaaS.WhatsApp.Infrastructure.Security;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;
using CarWashSaaS.YardOperations.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Minio;
using RabbitMQ.Client;
using Serilog;

DotEnvConfiguration.LoadFromRepository();

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, services, configuration) => configuration
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.WithPiiMasking());

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
var connectionString = builder.Configuration.GetConnectionString("CarWashSaaS")
    ?? DotEnvConfiguration.GetRequiredConnectionString();
var authority = builder.Configuration["Authentication:Authority"];
var audience = builder.Configuration["Authentication:Audience"];

if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrWhiteSpace(audience))
{
    throw new InvalidOperationException("Authentication:Authority and Authentication:Audience must be configured.");
}

var minioEndpoint = builder.Configuration["Storage:Minio:Endpoint"];
var minioAccessKey = builder.Configuration["Storage:Minio:AccessKey"];
var minioSecretKey = builder.Configuration["Storage:Minio:SecretKey"];
var minioBucket = builder.Configuration["Storage:Minio:Bucket"];
var rabbitMqUri = builder.Configuration["Messaging:RabbitMq:Uri"];
if (string.IsNullOrWhiteSpace(minioEndpoint) ||
    string.IsNullOrWhiteSpace(minioAccessKey) ||
    string.IsNullOrWhiteSpace(minioSecretKey) ||
    string.IsNullOrWhiteSpace(minioBucket))
{
    throw new InvalidOperationException("Storage:Minio endpoint, credentials, and bucket must be configured.");
}
if (!Uri.TryCreate(rabbitMqUri, UriKind.Absolute, out var rabbitMqConnectionUri) ||
    rabbitMqConnectionUri.Scheme is not ("amqp" or "amqps"))
{
    throw new InvalidOperationException("Messaging:RabbitMq:Uri must be a valid AMQP or AMQPS URI.");
}

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAppUrlResolver, AppUrlResolver>();
builder.Services.AddScoped<CurrentTenantAccessor>();
builder.Services.AddScoped<ICurrentTenantAccessor>(services => services.GetRequiredService<CurrentTenantAccessor>());
builder.Services.AddScoped<ITokenService, JwtTokenService>();
builder.Services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
builder.Services.AddScoped<ICustomRoleRepository, CustomRoleRepository>();
builder.Services.AddScoped<CustomRoleApplicationService>();
builder.Services.AddScoped<IIdentityUserRepository, IdentityUserRepository>();
builder.Services.AddScoped<IUserAccountProvisioner, UserAccountProvisionerAdapter>();
builder.Services.AddScoped<IdentityApplicationService>();
builder.Services.AddScoped<TenantOnboardingService>();
builder.Services.AddScoped<IAdministrativeAuditEventRepository, AdministrativeAuditEventRepository>();
builder.Services.AddScoped<IPlatformUserRepository, PlatformUserRepository>();
builder.Services.AddScoped<AuditTrailApplicationService>();
builder.Services.AddScoped<IAuditTrailService>(sp => sp.GetRequiredService<AuditTrailApplicationService>());
builder.Services.AddScoped<PlatformAuthApplicationService>();
builder.Services.AddScoped<IStoreProfileRepository, StoreProfileRepository>();
builder.Services.AddScoped<StoreProfileApplicationService>();
builder.Services.AddScoped<ITenantStoreProfileLookup>(sp => sp.GetRequiredService<StoreProfileApplicationService>());
builder.Services.AddScoped<ITenantRepository, TenantRepository>();
builder.Services.AddScoped<GlobalTenantApplicationService>();
builder.Services.AddScoped<IGlobalTenantLookup>(sp => sp.GetRequiredService<GlobalTenantApplicationService>());
builder.Services.AddScoped<ICampaignLinkRepository, CampaignLinkRepository>();
builder.Services.AddSingleton<IQrCodeGenerator, QrCodeGeneratorService>();
builder.Services.AddScoped<CampaignLinkApplicationService>();
builder.Services.AddScoped<TenantImpersonationApplicationService>();
builder.Services.AddScoped<IServiceRepository, ServiceRepository>();
builder.Services.AddScoped<ServiceCatalogApplicationService>();
builder.Services.AddScoped<ICustomerVehicleSearchRepository, CustomerVehicleSearchRepository>();
builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<IVehicleRepository, VehicleRepository>();
builder.Services.AddScoped<IWorkOrderRepository, WorkOrderRepository>();
builder.Services.AddScoped<IUnitOfWork, YardOperationsUnitOfWork>();
builder.Services.AddScoped<CustomerVehicleApplicationService>();
builder.Services.AddScoped<ICustomerDossierPdfGenerator, CustomerDossierPdfGenerator>();
builder.Services.AddScoped<CustomerDataExportService>();
builder.Services.AddScoped<CustomerLookupService>();
builder.Services.AddScoped<ICustomerLookup>(sp => sp.GetRequiredService<CustomerLookupService>());
builder.Services.AddScoped<IWorkOrderReceiptPdfGenerator, WorkOrderReceiptPdfGenerator>();
builder.Services.AddScoped<WorkOrderApplicationService>();
builder.Services.AddScoped<WorkOrderNotificationApplicationService>();
builder.Services.AddScoped<IVehicleInspectionRepository, VehicleInspectionRepository>();
builder.Services.AddScoped<VehicleInspectionApplicationService>();
builder.Services.AddScoped<InspectionPhotoRetentionApplicationService>();
builder.Services.AddScoped<IYardCapacityRepository, YardCapacityRepository>();
builder.Services.AddScoped<ITeamMemberRepository, TeamMemberRepository>();
builder.Services.AddScoped<ICommissionRuleRepository, CommissionRuleRepository>();
builder.Services.AddScoped<YardSetupApplicationService>();
builder.Services.AddScoped<IBookingRepository, BookingRepository>();
builder.Services.AddScoped<BookingApplicationService>();
builder.Services.AddScoped<ISchedulingBookingLookup>(sp => sp.GetRequiredService<BookingApplicationService>());
builder.Services.AddScoped<BookingReminderApplicationService>();
builder.Services.AddScoped<IReactivationCampaignRepository, ReactivationCampaignRepository>();
builder.Services.AddScoped<IFrequencyCappingService, FrequencyCappingService>();
builder.Services.AddScoped<AfterSalesApplicationService>();
builder.Services.AddScoped<IAfterSalesLookup>(sp => sp.GetRequiredService<AfterSalesApplicationService>());
builder.Services.AddScoped<ReactivationCampaignApplicationService>();
builder.Services.AddScoped<IWorkOrderPaymentLookup>(sp => sp.GetRequiredService<WorkOrderApplicationService>());
builder.Services.AddScoped<IWorkOrderPaymentSettlementService>(sp => sp.GetRequiredService<WorkOrderApplicationService>());
builder.Services.AddScoped<IPixChargeRepository, PixChargeRepository>();
builder.Services.AddScoped<IProcessedPaymentWebhookRepository, ProcessedPaymentWebhookRepository>();
builder.Services.AddScoped<IPaymentWebhookValidator, PaymentWebhookValidator>();
builder.Services.AddScoped<IPaymentCredentialsEncryptor, PaymentCredentialsEncryptor>();
builder.Services.AddScoped<ITenantPaymentGatewayConfigRepository, TenantPaymentGatewayConfigRepository>();
builder.Services.AddHttpClient<TenantPixGatewayResolver>();
builder.Services.AddHttpClient<TenantPaymentGatewayApplicationService>();
builder.Services.AddScoped<ITenantPixGatewayResolver, TenantPixGatewayResolver>();
builder.Services.AddScoped<TenantPaymentGatewayApplicationService>();
builder.Services.AddHttpClient<MercadoPagoPixGatewayProvider>();
builder.Services.AddScoped<IPixGatewayProvider, SimulatedPixGatewayProvider>();
builder.Services.AddScoped<PixBillingApplicationService>();
builder.Services.AddScoped<IPixBillingLookup>(sp => sp.GetRequiredService<PixBillingApplicationService>());
builder.Services.AddScoped<IUserDisplayNameResolver, UserDisplayNameResolver>();
builder.Services.AddScoped<ICashTransactionRepository, CashTransactionRepository>();
builder.Services.AddScoped<IDailyCashClosingRepository, DailyCashClosingRepository>();
builder.Services.AddScoped<CashRegisterApplicationService>();
builder.Services.AddScoped<CommissionApplicationService>();
builder.Services.AddScoped<ICommissionCalculationLookup>(sp => sp.GetRequiredService<CommissionApplicationService>());
builder.Services.AddScoped<ILoyaltyProgramRepository, LoyaltyProgramRepository>();
builder.Services.AddScoped<ICustomerLoyaltyRepository, CustomerLoyaltyRepository>();
builder.Services.AddScoped<LoyaltyApplicationService>();
builder.Services.AddScoped<ILoyaltyLookup>(sp => sp.GetRequiredService<LoyaltyApplicationService>());
builder.Services.AddScoped<ISubscriptionPlanRepository, SubscriptionPlanRepository>();
builder.Services.AddScoped<ICustomerSubscriptionRepository, CustomerSubscriptionRepository>();
builder.Services.AddScoped<IRecurringBillingGatewayProvider, SimulatedRecurringBillingGatewayProvider>();
builder.Services.AddScoped<SubscriptionApplicationService>();
builder.Services.AddScoped<ISubscriptionLookup>(sp => sp.GetRequiredService<SubscriptionApplicationService>());
builder.Services.AddScoped<ISubscriptionUsageService>(sp => sp.GetRequiredService<SubscriptionApplicationService>());

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("WebFrontend", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});
builder.Services.AddSingleton<PublicLandingPageService>();
builder.Services.AddScoped<ISaasPlanRepository, SaasPlanRepository>();
builder.Services.AddScoped<ITenantSaasSubscriptionRepository, TenantSaasSubscriptionRepository>();
builder.Services.AddScoped<ITenantQuotaUsageRepository, TenantQuotaUsageRepository>();
builder.Services.AddScoped<ISaasInvoiceRepository, SaasInvoiceRepository>();
builder.Services.AddScoped<IProcessedSaasWebhookEventRepository, ProcessedSaasWebhookEventRepository>();
builder.Services.Configure<StripeBillingOptions>(builder.Configuration.GetSection(StripeBillingOptions.SectionName));
if (!string.IsNullOrWhiteSpace(builder.Configuration["Stripe:SecretKey"]))
{
    builder.Services.AddScoped<ISaasBillingGatewayProvider, StripeSaasBillingGatewayProvider>();
}
else
{
    builder.Services.AddScoped<ISaasBillingGatewayProvider, SimulatedSaasBillingGatewayProvider>();
}
builder.Services.AddScoped<TenantPlanQuotaApplicationService>();
builder.Services.AddScoped<ITenantPlanQuotaLookup>(sp => sp.GetRequiredService<TenantPlanQuotaApplicationService>());
builder.Services.AddScoped<SaasBillingWebhookApplicationService>();
builder.Services.AddScoped<TenantSaasSubscriptionApplicationService>();
builder.Services.AddScoped<PlatformSaasBillingApplicationService>();
builder.Services.AddScoped<IPlatformBillingMetricsLookup, PlatformBillingMetricsService>();
builder.Services.AddScoped<IPlatformYardMetricsLookup, PlatformYardMetricsService>();
builder.Services.AddScoped<IPlatformWhatsAppObservabilityLookup, PlatformWhatsAppObservabilityService>();
builder.Services.AddScoped<PlatformObservabilityApplicationService>();
builder.Services.AddScoped<ITdeStatusChecker, SqlDatabaseTdeChecker>();
builder.Services.AddSignalR();
builder.Services.AddScoped<IYardRealtimeNotifier, SignalRYardRealtimeNotifier>();
builder.Services.AddScoped<IWhatsAppConnectionRepository, WhatsAppConnectionRepository>();
builder.Services.AddSingleton<IMinioClient>(_ => new MinioClient()
    .WithEndpoint(minioEndpoint)
    .WithCredentials(minioAccessKey, minioSecretKey)
    .WithSSL(builder.Configuration.GetValue<bool>("Storage:Minio:UseSSL"))
    .Build());
builder.Services.AddSingleton<ITenantObjectStorage>(services => new MinioTenantObjectStorage(
    services.GetRequiredService<IMinioClient>(), minioBucket));
builder.Services.AddScoped<TenantBrandingStorageService>();
builder.Services.AddSingleton<IConnectionFactory>(_ => new ConnectionFactory
{
    Uri = rabbitMqConnectionUri,
    AutomaticRecoveryEnabled = true
});
builder.Services.AddSingleton<IBackgroundQueue, RabbitMqBackgroundQueue>();
builder.Services.AddScoped<ITenantQueueMessageHandler, TenantBrandingAuditQueueHandler>();
builder.Services.AddHostedService<TenantQueueWorker>();
builder.Services.AddHostedService<BookingReminderHostedService>();
builder.Services.AddHostedService<AfterSalesSurveyHostedService>();
builder.Services.AddHostedService<ReactivationCampaignHostedService>();
builder.Services.AddHttpClient<IWhatsAppPairingProvider, EvolutionApiWhatsAppPairingProvider>((serviceProvider, client) =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["WhatsApp:EvolutionApi:BaseUrl"] ?? "http://localhost:8080/";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
});
builder.Services.AddHttpClient<IWhatsAppMessageSender, EvolutionApiWhatsAppMessageSender>((serviceProvider, client) =>
{
    var configuration = serviceProvider.GetRequiredService<IConfiguration>();
    var baseUrl = configuration["WhatsApp:EvolutionApi:BaseUrl"] ?? "http://localhost:8080/";
    client.BaseAddress = new Uri(baseUrl);
    client.DefaultRequestHeaders.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
});
builder.Services.AddScoped<IWhatsAppConnectionRepository, WhatsAppConnectionRepository>();
builder.Services.AddScoped<IWhatsAppConnectionIncidentRepository, WhatsAppConnectionIncidentRepository>();
builder.Services.AddScoped<IWhatsAppCredentialsEncryptor, WhatsAppCredentialsEncryptor>();
builder.Services.AddScoped<ITenantWhatsAppConfigRepository, TenantWhatsAppConfigRepository>();
builder.Services.AddScoped<IWhatsAppHealthAlertSender, SimulatedWhatsAppHealthAlertSender>();
builder.Services.AddScoped<IWhatsAppHealthCheckProvider>(sp => (EvolutionApiWhatsAppPairingProvider)sp.GetRequiredService<IWhatsAppPairingProvider>());
builder.Services.AddScoped<ITenantNotificationContactLookup>(sp => sp.GetRequiredService<GlobalTenantApplicationService>());
builder.Services.AddScoped<IOutboundWhatsAppMessageRepository, OutboundWhatsAppMessageRepository>();
builder.Services.AddScoped<ITenantWhatsAppQuotaRepository, TenantWhatsAppQuotaRepository>();
builder.Services.AddScoped<ICustomerCommunicationPreferenceRepository, CustomerCommunicationPreferenceRepository>();
builder.Services.AddScoped<ICustomerCommunicationPreferenceLookup, CustomerCommunicationPreferenceLookupService>();
builder.Services.AddScoped<ICustomerWhatsAppHistoryLookup, CustomerWhatsAppHistoryLookupService>();
builder.Services.AddScoped<IChatbotSessionRepository, ChatbotSessionRepository>();
builder.Services.AddScoped<WhatsAppConnectionApplicationService>();
builder.Services.AddScoped<PlatformWhatsAppHealthApplicationService>();
builder.Services.AddScoped<WhatsAppMessageApplicationService>();
builder.Services.AddScoped<ChatbotConversationEngine>();
builder.Services.AddScoped<IOutboundWhatsAppDispatcher>(sp => sp.GetRequiredService<WhatsAppMessageApplicationService>());
builder.Services.AddScoped<ITenantQueueMessageHandler, OutboundWhatsAppMessageQueueHandler>();
builder.Services.AddScoped<ITenantQueueMessageHandler, InboundWhatsAppMessageHandler>();
builder.Services.AddScoped<ITenantQueueMessageHandler, WorkOrderReadyNotificationQueueHandler>();
builder.Services.AddScoped<ITenantQueueMessageHandler, WorkOrderReceiptNotificationQueueHandler>();
builder.Services.AddHostedService<WhatsAppHealthMonitoringHostedService>();
builder.Services.AddHostedService<InspectionPhotoRetentionHostedService>();
builder.Services.AddScoped<BillingWebhookPurgeApplicationService>();
builder.Services.AddScoped<WhatsAppTransientDataPurgeApplicationService>();
builder.Services.AddHostedService<TransientDataRetentionHostedService>();

builder.Services.AddDbContext<TenantsDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "tenants")));
builder.Services.AddDbContext<IdentityModuleDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "identity")));
builder.Services.AddDbContext<YardOperationsDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "yard")));
builder.Services.AddDbContext<WhatsAppDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "whatsapp")));
builder.Services.AddDbContext<BillingDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "billing")));

var signingKey = builder.Configuration["Authentication:SigningKey"] ?? JwtTokenService.DefaultSigningKey;
var issuer = builder.Configuration["Authentication:Issuer"] ?? authority;

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 6;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<IdentityModuleDbContext>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        if (string.IsNullOrWhiteSpace(signingKey) && !string.IsNullOrWhiteSpace(authority))
        {
            options.Authority = authority;
        }

        options.Audience = audience;
        options.RequireHttpsMetadata = builder.Environment.IsProduction();
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            NameClaimType = "sub",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = CarWashSaaS.Api.Authentication.JwtQueryTokenEvents.HandleMessageReceivedAsync
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AuthorizationPolicyNames.Administrator,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ConfigureStore))));

    options.AddPolicy(AuthorizationPolicyNames.Receptionist,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.CreateWorkOrders)) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageCashier)) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageWorkOrders))));

    options.AddPolicy(AuthorizationPolicyNames.Operator,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
            ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.UpdateWorkOrderStatus))));

    options.AddPolicy(AuthorizationPolicyNames.CreateWorkOrders,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.CreateWorkOrders)) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageWorkOrders))));

    options.AddPolicy(AuthorizationPolicyNames.ViewCustomers,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
            ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ViewCustomers)) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageCustomers))));

    options.AddPolicy(AuthorizationPolicyNames.UpdateWorkOrderStatus,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
            ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.UpdateWorkOrderStatus)) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageWorkOrders))));

    options.AddPolicy(AuthorizationPolicyNames.ManageRoles,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageRoles)) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageUsers))));

    options.AddPolicy(AuthorizationPolicyNames.ManageCashier,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageCashier))));

    options.AddPolicy(AuthorizationPolicyNames.ManageServices,
        policy => policy.RequireAssertion(ctx =>
            ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
            ctx.User.HasClaim("permission", nameof(ShopPermission.ManageServices))));

    options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformSuperAdmin,
        policy => policy.RequireRole(PlatformRole.SuperAdmin.ToString()));
    options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformSupport,
        policy => policy.RequireRole(PlatformRole.PlatformSupport.ToString(), PlatformRole.SuperAdmin.ToString()));
    options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformBillingAdmin,
        policy => policy.RequireRole(PlatformRole.PlatformBillingAdmin.ToString(), PlatformRole.SuperAdmin.ToString()));
    options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformAuditor,
        policy => policy.RequireRole(PlatformRole.PlatformAuditor.ToString(), PlatformRole.SuperAdmin.ToString()));
    options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformUser,
        policy => policy.RequireRole(
            PlatformRole.SuperAdmin.ToString(),
            PlatformRole.PlatformSupport.ToString(),
            PlatformRole.PlatformBillingAdmin.ToString(),
            PlatformRole.PlatformAuditor.ToString()));

    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddCors(options => options.AddPolicy("Client", policy =>
{
    if (allowedOrigins.Length > 0 && !allowedOrigins.Contains("*"))
    {
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    }
    else
    {
        policy.SetIsOriginAllowed(_ => true).AllowAnyHeader().AllowAnyMethod().AllowCredentials();
    }
}));
builder.Services.AddOpenApi();

var app = builder.Build();

var shouldSeed = app.Environment.IsDevelopment()
    || app.Configuration.GetValue<bool>("SEED_DATABASE")
    || app.Configuration.GetValue<bool>("Seed:AutoSeedOnStartup")
    || string.Equals(Environment.GetEnvironmentVariable("SEED_DATABASE"), "true", StringComparison.OrdinalIgnoreCase);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

if (shouldSeed)
{
    try
    {
        await DevDatabaseSeeder.SeedAsync(app.Services);
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Failed to run database seeder.");
    }
}

app.UseHttpsRedirection();
app.UseCors("Client");
app.UseStaticFiles();
app.UseAuthentication();
app.UseMiddleware<TenantResolverMiddleware>();
app.UseAuthorization();

app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        var tenantAccessor = httpContext.RequestServices.GetService<CurrentTenantAccessor>();
        if (tenantAccessor?.TenantId is { } tenantId)
        {
            diagnosticContext.Set("TenantId", tenantId);
        }

        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var userId = httpContext.User.FindFirst("sub")?.Value;
            if (!string.IsNullOrWhiteSpace(userId))
            {
                diagnosticContext.Set("UserId", userId);
            }

            var userRealm = httpContext.User.FindFirst("user_realm")?.Value;
            if (!string.IsNullOrWhiteSpace(userRealm))
            {
                diagnosticContext.Set("UserRealm", userRealm);
            }
        }

        var rawPath = httpContext.Request.Path.Value ?? string.Empty;
        var sanitizedPath = PiiRegexMasker.MaskAllPiiInText(rawPath);
        diagnosticContext.Set("RequestPath", sanitizedPath);

        diagnosticContext.Set("TraceId", httpContext.TraceIdentifier);
        diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        diagnosticContext.Set("UserAgent", httpContext.Request.Headers.UserAgent.ToString());
    };
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

app.MapIdentityEndpoints();
app.MapPlatformEndpoints();
app.MapPlatformCampaignsEndpoints();
app.MapPlatformWhatsAppEndpoints();
app.MapPlatformObservabilityEndpoints();
app.MapWhatsAppEndpoints();
app.MapTenantEndpoints();
app.MapYardOperationsEndpoints();
app.MapSchedulingEndpoints();
app.MapAfterSalesEndpoints();
app.MapBillingEndpoints();
app.MapSaasBillingEndpoints();
app.MapPublicSeoEndpoints();
app.MapCashierEndpoints();
app.MapLoyaltyEndpoints();
app.MapSubscriptionEndpoints();
app.MapHub<YardHub>("/hubs/yard").RequireCors("Client");

try
{
    Log.Information("Starting Lavaway API Host...");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Lavaway API Host terminated unexpectedly.");
    throw;
}
finally
{
    Log.CloseAndFlush();
}


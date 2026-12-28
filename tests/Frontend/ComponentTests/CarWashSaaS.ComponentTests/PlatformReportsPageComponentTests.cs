using System.Net;
using System.Net.Http.Json;
using Bunit;
using CarWashSaaS.Client.Core;
using CarWashSaaS.Client.Web.Pages;
using CarWashSaaS.Shared.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.ComponentTests;

public sealed class PlatformReportsPageComponentTests : BunitContext
{
    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        public List<string> RequestedUris { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestedUris.Add(request.RequestUri?.PathAndQuery ?? string.Empty);
            return handler(request, cancellationToken);
        }
    }

    private void RegisterServices(StubHttpMessageHandler handler, string role = "SuperAdmin")
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        Services.AddSingleton(new PlatformObservabilityApiClient(httpClient));
        Services.AddSingleton<IToastService, ToastService>();

        var auth = this.AddAuthorization();
        auth.SetAuthorized("platform@lavaway.com");
        auth.SetRoles(role);
    }

    private static PlatformTenantHealthReportDto CreateSampleReport(IReadOnlyList<TenantHealthRowDto>? rows = null) => new(
        StartDate: new DateOnly(2026, 12, 1),
        EndDate: new DateOnly(2026, 12, 28),
        PreviousPeriodStartDate: new DateOnly(2026, 11, 3),
        PreviousPeriodEndDate: new DateOnly(2026, 11, 30),
        TotalTenants: 10,
        HighRiskCount: 2,
        WarningCount: 3,
        HealthyCount: 5,
        MrrAtRisk: 394m,
        ActiveTenantsRatePercentage: 80m,
        Tenants: rows ??
        [
            new TenantHealthRowDto(
                TenantId: Guid.NewGuid(),
                TenantName: "Lava Rápido Express",
                PlanTier: "Enterprise",
                SubscriptionStatus: "Delinquent",
                MonthlyPrice: 197m,
                WorkOrdersInPeriod: 4,
                PreviousPeriodWorkOrders: 20,
                WorkOrdersDeltaPercentage: -80m,
                LastWorkOrderAtUtc: new DateTimeOffset(2026, 12, 17, 15, 0, 0, TimeSpan.Zero),
                DaysSinceLastActivity: 11,
                WhatsAppStatus: "Offline",
                WhatsAppQuotaUsed: 120,
                WhatsAppQuotaLimit: 500,
                RiskLevel: TenantHealthRiskLevel.HighRisk,
                RiskReasons: ["Assinatura inadimplente", "11 dias sem OS"],
                TrialEndsAtUtc: null,
                TenantCreatedAtUtc: new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero)),
            new TenantHealthRowDto(
                TenantId: Guid.NewGuid(),
                TenantName: "Estética Prime",
                PlanTier: "Pro",
                SubscriptionStatus: "Active",
                MonthlyPrice: 127m,
                WorkOrdersInPeriod: 12,
                PreviousPeriodWorkOrders: 25,
                WorkOrdersDeltaPercentage: -52m,
                LastWorkOrderAtUtc: new DateTimeOffset(2026, 12, 27, 15, 0, 0, TimeSpan.Zero),
                DaysSinceLastActivity: 1,
                WhatsAppStatus: "Connected",
                WhatsAppQuotaUsed: 45,
                WhatsAppQuotaLimit: 200,
                RiskLevel: TenantHealthRiskLevel.Warning,
                RiskReasons: ["Queda de 52% nas OS"],
                TrialEndsAtUtc: null,
                TenantCreatedAtUtc: new DateTimeOffset(2026, 8, 1, 12, 0, 0, TimeSpan.Zero))
        ]);

    private static StubHttpMessageHandler CreateReportHandler(PlatformTenantHealthReportDto? report = null) =>
        new((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/platform/reports/tenant-health", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(report ?? CreateSampleReport())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

    [Fact]
    public void PlatformReportsPage_Should_Render_Kpis_Rows_Reasons_And_Tenant_Quick_Link()
    {
        var handler = CreateReportHandler();
        RegisterServices(handler);

        var cut = Render<PlatformReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Lava Rápido Express"));

        Assert.Contains("Alto Risco", cut.Markup);
        Assert.Contains("Atenção", cut.Markup);
        Assert.Contains("Saudáveis", cut.Markup);
        Assert.Contains("MRR em Risco", cut.Markup);
        Assert.Contains("394,00", cut.Markup);
        Assert.Contains("Assinatura inadimplente", cut.Markup);
        Assert.Contains("11 dias sem OS", cut.Markup);
        Assert.Contains("Queda de 52% nas OS", cut.Markup);

        var link = cut.Find("a.btn-tenant-action");
        Assert.Equal("platform/tenants?search=Lava%20R%C3%A1pido%20Express", link.GetAttribute("href"));
    }

    [Fact]
    public void PlatformReportsPage_Should_Send_Filter_And_Sort_Query_Parameters()
    {
        var handler = CreateReportHandler();
        RegisterServices(handler);

        var cut = Render<PlatformReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Lava Rápido Express"));

        cut.Find("select[aria-label='Filtrar por faixa de risco']").Change("HighRisk");
        cut.Find("select[aria-label='Filtrar por plano']").Change("Pro");
        cut.Find("select[aria-label='Filtrar por status']").Change("Delinquent");
        cut.Find("input[aria-label='Buscar estabelecimento por nome']").Change("Express");
        cut.Find("button[data-action='apply-filters']").Click();

        var lastFilterUri = handler.RequestedUris.Last();
        Assert.Contains("riskLevel=HighRisk", lastFilterUri);
        Assert.Contains("planTier=Pro", lastFilterUri);
        Assert.Contains("status=Delinquent", lastFilterUri);
        Assert.Contains("search=Express", lastFilterUri);

        // Ordenar por MRR (desc -> asc)
        cut.Find("button[data-sort='mrr']").Click();
        Assert.Contains("sortBy=mrr", handler.RequestedUris.Last());
        Assert.Contains("sortDir=desc", handler.RequestedUris.Last());

        cut.Find("button[data-sort='mrr']").Click();
        Assert.Contains("sortBy=mrr", handler.RequestedUris.Last());
        Assert.Contains("sortDir=asc", handler.RequestedUris.Last());
    }

    [Fact]
    public void PlatformReportsPage_Should_Render_Empty_State_When_No_Tenants_Match()
    {
        var handler = CreateReportHandler(CreateSampleReport(Array.Empty<TenantHealthRowDto>()));
        RegisterServices(handler);

        var cut = Render<PlatformReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Nenhum estabelecimento encontrado"));

        Assert.Contains("Nenhum estabelecimento encontrado", cut.Markup);
    }

    [Fact]
    public void PlatformReportsPage_Should_Render_Loading_And_Error_States()
    {
        var tcs = new TaskCompletionSource<HttpResponseMessage>();
        var loadingHandler = new StubHttpMessageHandler((_, _) => tcs.Task);
        RegisterServices(loadingHandler);

        var loadingCut = Render<PlatformReportsPage>();
        Assert.Contains("Consolidando saúde e risco de churn", loadingCut.Find("[role='status']").TextContent);

        var errorHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("Falha interna")
            }));

        using var secondContext = new BunitContext();
        var httpClient = new HttpClient(errorHandler) { BaseAddress = new Uri("https://localhost/") };
        secondContext.Services.AddSingleton(new PlatformObservabilityApiClient(httpClient));
        secondContext.Services.AddSingleton<IToastService, ToastService>();
        var auth = secondContext.AddAuthorization();
        auth.SetAuthorized("platform@lavaway.com");
        auth.SetRoles("SuperAdmin");

        var errorCut = secondContext.Render<PlatformReportsPage>();
        errorCut.WaitForState(() => errorCut.FindAll("[role='alert']").Count > 0);
        Assert.Contains("Não foi possível carregar o relatório de saúde da plataforma", errorCut.Find("[role='alert']").TextContent);
    }
}

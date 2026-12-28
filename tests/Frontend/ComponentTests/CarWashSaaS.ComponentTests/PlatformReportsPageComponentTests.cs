using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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

    [Fact]
    public void PlatformReportsPage_Export_Csv_And_Pdf_Should_Call_Endpoint_And_Trigger_Js_Download()
    {
        var csvBytes = Encoding.UTF8.GetBytes("\uFEFFTenant;Risco\r\nLava Rápido Express;Alto Risco\r\n");
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF");

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/platform/reports/tenant-health", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateSampleReport())
                });
            }

            if (path.EndsWith("/platform/reports/tenant-health/export", StringComparison.OrdinalIgnoreCase))
            {
                var isPdf = req.RequestUri.Query.Contains("format=pdf", StringComparison.OrdinalIgnoreCase);
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(isPdf ? pdfBytes : csvBytes)
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue(isPdf ? "application/pdf" : "text/csv");
                resp.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment")
                {
                    FileName = isPdf
                        ? "lavaway-saude-tenants-2026-12-01-a-2026-12-28.pdf"
                        : "lavaway-saude-tenants-2026-12-01-a-2026-12-28.csv"
                };
                return Task.FromResult(resp);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        RegisterServices(handler);
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = Render<PlatformReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Lava Rápido Express"));

        cut.Find("button[data-export-format='csv']").Click();
        cut.WaitForState(() => JSInterop.Invocations["downloadFileFromBase64"].Count == 1
            && !cut.Find("button[data-export-format='pdf']").HasAttribute("disabled"));

        var csvInvocation = JSInterop.Invocations["downloadFileFromBase64"][0];
        Assert.Equal("downloadFileFromBase64", csvInvocation.Identifier);
        Assert.Equal("lavaway-saude-tenants-2026-12-01-a-2026-12-28.csv", csvInvocation.Arguments[0]);
        Assert.Contains("text/csv", csvInvocation.Arguments[1]?.ToString());
        Assert.Equal(Convert.ToBase64String(csvBytes), csvInvocation.Arguments[2]);

        cut.Find("button[data-export-format='pdf']").Click();
        cut.WaitForState(() => JSInterop.Invocations["downloadFileFromBase64"].Count == 2
            && !cut.Find("button[data-export-format='pdf']").HasAttribute("disabled"));

        var pdfInvocation = JSInterop.Invocations["downloadFileFromBase64"][1];
        Assert.Equal("lavaway-saude-tenants-2026-12-01-a-2026-12-28.pdf", pdfInvocation.Arguments[0]);
        Assert.Contains("application/pdf", pdfInvocation.Arguments[1]?.ToString());
        Assert.Equal(Convert.ToBase64String(pdfBytes), pdfInvocation.Arguments[2]);
    }

    [Fact]
    public void PlatformReportsPage_Export_Failure_Should_Show_Error_Toast_And_Not_Invoke_Js()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/platform/reports/tenant-health", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateSampleReport())
                });
            }

            if (path.EndsWith("/platform/reports/tenant-health/export", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("Erro na exportação")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        RegisterServices(handler);
        JSInterop.SetupVoid("downloadFileFromBase64", _ => true);

        var toastService = (ToastService)Services.GetRequiredService<IToastService>();
        var cut = Render<PlatformReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Lava Rápido Express"));

        cut.Find("button[data-export-format='csv']").Click();
        cut.WaitForState(() => toastService.Toasts.Any(t => t.Level == ToastLevel.Error));

        Assert.Empty(JSInterop.Invocations["downloadFileFromBase64"]);
        Assert.Contains(toastService.Toasts, t => t.Level == ToastLevel.Error && t.Message.Contains("Não foi possível exportar"));
    }
}

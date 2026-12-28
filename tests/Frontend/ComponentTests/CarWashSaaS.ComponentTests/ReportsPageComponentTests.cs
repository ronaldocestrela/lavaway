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

public sealed class ReportsPageComponentTests : BunitContext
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

    private void RegisterServices(StubHttpMessageHandler handler, string role)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };
        Services.AddSingleton(new ReportsApiClient(httpClient));
        Services.AddSingleton(new CashierApiClient(httpClient));
        Services.AddSingleton<IToastService, ToastService>();

        var auth = this.AddAuthorization();
        auth.SetAuthorized("user@lavaway.com");
        auth.SetRoles(role);
    }

    private static FinancialReportSummaryDto CreateSummary(bool isManagerial) => new(
        StartDate: new DateOnly(2026, 12, 1),
        EndDate: new DateOnly(2026, 12, 28),
        PreviousPeriodStartDate: isManagerial ? new DateOnly(2026, 11, 3) : null,
        PreviousPeriodEndDate: isManagerial ? new DateOnly(2026, 11, 30) : null,
        IsManagerialView: isManagerial,
        TotalIncome: new MetricComparisonDto(12500m, 10000m, isManagerial ? 25m : null),
        AverageTicket: new MetricComparisonDto(125m, 100m, isManagerial ? 25m : null),
        IncomeTransactionsCount: new MetricComparisonDto(100m, 100m, isManagerial ? 0m : null),
        TotalSupplies: new MetricComparisonDto(500m, 400m, isManagerial ? 25m : null),
        TotalBleeds: new MetricComparisonDto(800m, 1000m, isManagerial ? -20m : null),
        NetCashFlow: new MetricComparisonDto(12200m, 9400m, isManagerial ? 29.79m : null),
        TotalCommissions: isManagerial ? new MetricComparisonDto(1500m, 1200m, 25m) : null,
        NetOperationalResult: isManagerial ? new MetricComparisonDto(10200m, 7800m, 30.77m) : null,
        CommissionRuleNotice: isManagerial ? "Comissões calculadas pela regra vigente." : null,
        DailySeries:
        [
            new FinancialDailySeriesPointDto(new DateOnly(2026, 12, 27), 1500m, 100m, 0m, 1400m),
            new FinancialDailySeriesPointDto(new DateOnly(2026, 12, 28), 2000m, 200m, 100m, 1900m)
        ],
        PaymentMethodBreakdown:
        [
            new PaymentMethodBreakdownDto("Pix", "Pix", 7500m, 60, 60m),
            new PaymentMethodBreakdownDto("CreditCard", "Cartão de Crédito", 5000m, 40, 40m)
        ],
        ClosedDaysCount: 2,
        DaysWithDivergenceCount: 1,
        TotalDivergenceAmount: -35m);

    private static IReadOnlyList<FinancialClosingRowDto> CreateClosings() =>
    [
        new FinancialClosingRowDto(
            Id: Guid.NewGuid(),
            ClosingDate: new DateOnly(2026, 12, 28),
            Status: "Closed",
            ClosedAtUtc: new DateTimeOffset(2026, 12, 28, 22, 0, 0, TimeSpan.Zero),
            ClosedByUserName: "Maria Admin",
            TotalIncome: 2000m,
            ExpectedCashInDrawer: 400m,
            ActualCashInDrawer: 365m,
            CashDifference: -35m,
            Notes: "Diferença de troco")
    ];

    private static PagedFinancialTransactionsDto CreateTransactions() => new(
        Items:
        [
            new FinancialTransactionRowDto(
                Id: Guid.NewGuid(),
                OccurredAtUtc: new DateTimeOffset(2026, 12, 28, 15, 0, 0, TimeSpan.Zero),
                OccurredAtBrazil: new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.FromHours(-3)),
                Type: "Income",
                PaymentMethod: "Pix",
                Amount: 120m,
                Description: "Lavagem Completa SUV",
                WorkOrderId: Guid.NewGuid(),
                RegisteredByUserName: "Carlos Caixa",
                ExternalReference: null)
        ],
        Page: 1,
        PageSize: 20,
        TotalCount: 1,
        TotalPages: 1);

    private static StubHttpMessageHandler CreateFinancialHandler(
        bool isManagerial = true,
        IReadOnlyList<FinancialClosingRowDto>? closings = null,
        PagedFinancialTransactionsDto? transactions = null)
    {
        return new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/reports/financial/summary", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateSummary(isManagerial))
                });
            }

            if (path.EndsWith("/reports/financial/closings", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(closings ?? CreateClosings())
                });
            }

            if (path.EndsWith("/reports/financial/transactions", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(transactions ?? CreateTransactions())
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
    }

    [Fact]
    public void ReportsPage_Administrator_Should_Render_Managerial_Kpis_Charts_Export_And_Details()
    {
        var handler = CreateFinancialHandler(isManagerial: true);
        RegisterServices(handler, "Administrator");

        var cut = Render<ReportsPage>();

        cut.WaitForState(() => cut.Markup.Contains("Resultado Gerencial"));

        Assert.NotEmpty(cut.FindAll("button[data-export-format='csv']"));
        Assert.NotEmpty(cut.FindAll("button[data-export-format='pdf']"));
        Assert.Contains("Receita Bruta", cut.Markup);
        Assert.Contains("12.500,00", cut.Markup);
        Assert.Contains("Comissões do Período", cut.Markup);
        Assert.Contains("Resultado Líquido", cut.Markup);
        Assert.Contains("Evolução Diária do Caixa", cut.Markup);
        Assert.Contains("Formas de Pagamento", cut.Markup);
        Assert.NotEmpty(cut.FindAll("tr.row-divergent"));
        Assert.Contains("Diferença de troco", cut.Markup);

        // Alterna para aba Extrato Detalhado
        cut.Find("button[data-detail-tab='transactions']").Click();
        Assert.Contains("Lavagem Completa SUV", cut.Markup);
        Assert.Contains("Carlos Caixa", cut.Markup);
    }

    [Fact]
    public void ReportsPage_Receptionist_Should_Hide_Managerial_Block_Charts_And_ExportMenu()
    {
        var handler = CreateFinancialHandler(isManagerial: false);
        RegisterServices(handler, "Receptionist");

        var cut = Render<ReportsPage>();

        cut.WaitForState(() => cut.Markup.Contains("Visão Operacional"));

        Assert.Empty(cut.FindAll("button[data-export-format='csv']"));
        Assert.Empty(cut.FindAll("button[data-export-format='pdf']"));
        Assert.DoesNotContain("Resultado Gerencial", cut.Markup);
        Assert.DoesNotContain("Comissões do Período", cut.Markup);
        Assert.DoesNotContain("Evolução Diária do Caixa", cut.Markup);
        Assert.Contains("Fluxo de Caixa", cut.Markup);
    }

    [Fact]
    public void ReportsPage_Operator_Should_Render_Own_Commissions_And_Not_Call_Financial_Endpoints()
    {
        var commissionReport = new CommissionReportDto(
            StartDate: new DateOnly(2026, 12, 1),
            EndDate: new DateOnly(2026, 12, 28),
            TotalRevenue: 900m,
            TotalCommission: 180m,
            TotalServicesCount: 6,
            Collaborators:
            [
                new TeamMemberCommissionSummaryDto(
                    TeamMemberId: Guid.NewGuid(),
                    FullName: "João Lavador",
                    Role: "Operator",
                    ServicesCount: 6,
                    TotalRevenue: 900m,
                    TotalCommission: 180m,
                    Items:
                    [
                        new CommissionItemDetailDto(
                            WorkOrderId: Guid.NewGuid(),
                            CustomerName: "Ana Paula",
                            LicensePlate: "ABC1D23",
                            ServiceName: "Lavagem Detalhada",
                            ServiceAmount: 150m,
                            CommissionPercentage: 20m,
                            CommissionAmount: 30m,
                            CompletedAtUtc: new DateTimeOffset(2026, 12, 28, 16, 30, 0, TimeSpan.Zero))
                    ])
            ]);

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/yard/commissions/report", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(commissionReport)
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        });

        RegisterServices(handler, "Operator");

        var cut = Render<ReportsPage>();

        cut.WaitForState(() => cut.Markup.Contains("Minhas Comissões"));

        Assert.Contains("Minhas Comissões &amp; Produção", cut.Markup);
        Assert.Contains("ABC1D23", cut.Markup);
        Assert.Contains("Lavagem Detalhada", cut.Markup);
        Assert.Contains("180,00", cut.Markup);
        Assert.DoesNotContain(handler.RequestedUris, u => u.Contains("/reports/financial/", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReportsPage_Should_Filter_Closings_When_OnlyDivergent_Toggled()
    {
        var handler = CreateFinancialHandler(isManagerial: true);
        RegisterServices(handler, "Administrator");

        var cut = Render<ReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Somente com divergência"));

        cut.Find("input[type='checkbox']").Change(true);

        Assert.Contains(handler.RequestedUris, u => u.Contains("onlyDivergent=true", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReportsPage_Should_Render_Empty_States_When_No_Closings_Or_Transactions()
    {
        var handler = CreateFinancialHandler(
            isManagerial: true,
            closings: Array.Empty<FinancialClosingRowDto>(),
            transactions: new PagedFinancialTransactionsDto(Array.Empty<FinancialTransactionRowDto>(), 1, 20, 0, 0));

        RegisterServices(handler, "Administrator");

        var cut = Render<ReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Nenhum fechamento encontrado"));

        Assert.Contains("Nenhum fechamento encontrado", cut.Markup);

        cut.Find("button[data-detail-tab='transactions']").Click();
        Assert.Contains("Nenhuma movimentação encontrada", cut.Markup);
    }

    [Fact]
    public void ReportsPage_Should_Show_Loading_State_While_Awaiting_Api()
    {
        var tcs = new TaskCompletionSource<HttpResponseMessage>();
        var handler = new StubHttpMessageHandler((_, _) => tcs.Task);
        RegisterServices(handler, "Administrator");

        var cut = Render<ReportsPage>();

        Assert.Contains("Carregando dados do relatório", cut.Find("[role='status']").TextContent);
    }

    [Fact]
    public void ReportsPage_Should_Show_Error_Alert_When_Api_Fails()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("Erro interno")
            }));

        RegisterServices(handler, "Administrator");

        var cut = Render<ReportsPage>();
        cut.WaitForState(() => cut.FindAll("[role='alert']").Count > 0);

        Assert.Contains("Não foi possível carregar o relatório", cut.Find("[role='alert']").TextContent);
    }

    [Fact]
    public void ReportsPage_Export_Csv_And_Pdf_Should_Call_Endpoint_And_Trigger_Js_Download()
    {
        var csvBytes = Encoding.UTF8.GetBytes("\uFEFFData;Valor\r\n28/12/2026;120,00\r\n");
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n%%EOF");

        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/reports/financial/summary", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateSummary(true))
                });
            }

            if (path.EndsWith("/reports/financial/closings", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateClosings())
                });
            }

            if (path.EndsWith("/reports/financial/transactions", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateTransactions())
                });
            }

            if (path.EndsWith("/reports/financial/export", StringComparison.OrdinalIgnoreCase))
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
                        ? "lavaway-financeiro-2026-12-01-a-2026-12-28.pdf"
                        : "lavaway-financeiro-2026-12-01-a-2026-12-28.csv"
                };
                return Task.FromResult(resp);
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        RegisterServices(handler, "Administrator");
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = Render<ReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Resultado Gerencial"));

        cut.Find("button[data-export-format='csv']").Click();
        cut.WaitForState(() => JSInterop.Invocations["downloadFileFromBase64"].Count == 1
            && !cut.Find("button[data-export-format='pdf']").HasAttribute("disabled"));

        var csvInvocation = JSInterop.Invocations["downloadFileFromBase64"][0];
        Assert.Equal("downloadFileFromBase64", csvInvocation.Identifier);
        Assert.Equal("lavaway-financeiro-2026-12-01-a-2026-12-28.csv", csvInvocation.Arguments[0]);
        Assert.Contains("text/csv", csvInvocation.Arguments[1]?.ToString());
        Assert.Equal(Convert.ToBase64String(csvBytes), csvInvocation.Arguments[2]);

        cut.Find("button[data-export-format='pdf']").Click();
        cut.WaitForState(() => JSInterop.Invocations["downloadFileFromBase64"].Count == 2
            && !cut.Find("button[data-export-format='pdf']").HasAttribute("disabled"));

        var pdfInvocation = JSInterop.Invocations["downloadFileFromBase64"][1];
        Assert.Equal("lavaway-financeiro-2026-12-01-a-2026-12-28.pdf", pdfInvocation.Arguments[0]);
        Assert.Contains("application/pdf", pdfInvocation.Arguments[1]?.ToString());
        Assert.Equal(Convert.ToBase64String(pdfBytes), pdfInvocation.Arguments[2]);
    }

    [Fact]
    public void ReportsPage_Export_Failure_Should_Show_Error_Toast_And_Not_Invoke_Js()
    {
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path.EndsWith("/reports/financial/summary", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateSummary(true))
                });
            }

            if (path.EndsWith("/reports/financial/closings", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateClosings())
                });
            }

            if (path.EndsWith("/reports/financial/transactions", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(CreateTransactions())
                });
            }

            if (path.EndsWith("/reports/financial/export", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("Erro ao gerar arquivo")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        RegisterServices(handler, "Administrator");
        JSInterop.SetupVoid("downloadFileFromBase64", _ => true);

        var toastService = (ToastService)Services.GetRequiredService<IToastService>();
        var cut = Render<ReportsPage>();
        cut.WaitForState(() => cut.Markup.Contains("Resultado Gerencial"));

        cut.Find("button[data-export-format='pdf']").Click();
        cut.WaitForState(() => toastService.Toasts.Any(t => t.Level == ToastLevel.Error));

        Assert.Empty(JSInterop.Invocations["downloadFileFromBase64"]);
        Assert.Contains(toastService.Toasts, t => t.Level == ToastLevel.Error && t.Message.Contains("Não foi possível exportar"));
    }
}

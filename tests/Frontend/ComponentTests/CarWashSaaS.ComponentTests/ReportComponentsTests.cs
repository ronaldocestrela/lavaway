using Bunit;
using CarWashSaaS.Client.Components.Reports;
using CarWashSaaS.Client.Core;
using CarWashSaaS.Client.Web.Layout;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.ComponentTests;

public sealed class ReportComponentsTests : BunitContext
{
    private readonly TenantPlanStateService _planState;

    public ReportComponentsTests()
    {
        _planState = new TenantPlanStateService(new SaasBillingApiClient(new HttpClient()));
        Services.AddSingleton(_planState);
    }

    [Fact]
    public void ReportPeriodFilter_Should_Render_All_Presets_And_Default_To_CurrentMonth()
    {
        var referenceToday = new DateOnly(2026, 12, 28);

        var cut = Render<ReportPeriodFilter>(parameters => parameters
            .Add(p => p.ReferenceToday, referenceToday));

        Assert.Contains("Hoje", cut.Markup);
        Assert.Contains("7d", cut.Markup);
        Assert.Contains("30d", cut.Markup);
        Assert.Contains("Mês atual", cut.Markup);
        Assert.Contains("Mês anterior", cut.Markup);
        Assert.Contains("Personalizado", cut.Markup);
        Assert.Contains("01/12/2026 — 28/12/2026", cut.Markup);
        Assert.Contains("28 dias", cut.Markup);
    }

    [Theory]
    [InlineData("Today", "2026-12-28", "2026-12-28", ReportFilterPreset.Today)]
    [InlineData("Last7Days", "2026-12-22", "2026-12-28", ReportFilterPreset.Last7Days)]
    [InlineData("Last30Days", "2026-11-29", "2026-12-28", ReportFilterPreset.Last30Days)]
    [InlineData("PreviousMonth", "2026-11-01", "2026-11-30", ReportFilterPreset.PreviousMonth)]
    public void ReportPeriodFilter_Should_Emit_Expected_Range_When_Preset_Clicked(
        string presetAttr,
        string expectedStart,
        string expectedEnd,
        ReportFilterPreset expectedPreset)
    {
        var referenceToday = new DateOnly(2026, 12, 28);
        ReportPeriodSelection? emitted = null;

        var cut = Render<ReportPeriodFilter>(parameters => parameters
            .Add(p => p.ReferenceToday, referenceToday)
            .Add(p => p.OnPeriodChanged, sel => emitted = sel));

        cut.Find($"button[data-preset='{presetAttr}']").Click();

        Assert.NotNull(emitted);
        Assert.Equal(DateOnly.Parse(expectedStart), emitted!.StartDate);
        Assert.Equal(DateOnly.Parse(expectedEnd), emitted.EndDate);
        Assert.Equal(expectedPreset, emitted.Preset);
    }

    [Fact]
    public void ReportPeriodFilter_Should_Show_Validation_Error_When_StartDate_After_EndDate()
    {
        var called = false;

        var cut = Render<ReportPeriodFilter>(parameters => parameters
            .Add(p => p.StartDate, new DateOnly(2026, 12, 20))
            .Add(p => p.EndDate, new DateOnly(2026, 12, 10))
            .Add(p => p.OnPeriodChanged, _ => called = true));

        var alert = cut.Find("[role='alert']");
        Assert.Contains("não pode ser posterior", alert.TextContent);
        Assert.True(cut.Find("button.period-apply-btn").HasAttribute("disabled"));

        cut.Find("button.period-apply-btn").Click();
        Assert.False(called);
    }

    [Fact]
    public void ReportPeriodFilter_Should_Show_Validation_Error_When_Range_Exceeds_365_Days()
    {
        var called = false;

        var cut = Render<ReportPeriodFilter>(parameters => parameters
            .Add(p => p.StartDate, new DateOnly(2025, 12, 28))
            .Add(p => p.EndDate, new DateOnly(2026, 12, 28)) // 366 dias inclusivos
            .Add(p => p.OnPeriodChanged, _ => called = true));

        var alert = cut.Find("[role='alert']");
        Assert.Contains("365 dias", alert.TextContent);
        Assert.True(cut.Find("button.period-apply-btn").HasAttribute("disabled"));
        Assert.False(called);
    }

    [Fact]
    public void ReportPeriodFilter_Should_Accept_Exact_365_Days_Boundary()
    {
        ReportPeriodSelection? emitted = null;

        var cut = Render<ReportPeriodFilter>(parameters => parameters
            .Add(p => p.StartDate, new DateOnly(2025, 12, 29))
            .Add(p => p.EndDate, new DateOnly(2026, 12, 28)) // 365 dias inclusivos
            .Add(p => p.OnPeriodChanged, sel => emitted = sel));

        Assert.Empty(cut.FindAll("[role='alert']"));
        Assert.False(cut.Find("button.period-apply-btn").HasAttribute("disabled"));

        cut.Find("button.period-apply-btn").Click();

        Assert.NotNull(emitted);
        Assert.Equal(365, emitted!.TotalDays);
    }

    [Fact]
    public void ReportKpiCard_Should_Format_Currency_PtBr_And_Render_Delta_And_Tooltip()
    {
        var cut = Render<ReportKpiCard>(parameters => parameters
            .Add(p => p.Title, "Receita Bruta")
            .Add(p => p.NumericValue, 1250.50m)
            .Add(p => p.ValueFormat, ReportKpiFormat.Currency)
            .Add(p => p.DeltaPercentage, 12.5m)
            .Add(p => p.Tooltip, "Total de entradas no período selecionado"));

        Assert.Contains("Receita Bruta", cut.Markup);
        Assert.Contains("1.250,50", cut.Markup);
        Assert.Contains("+12,5%", cut.Markup);
        Assert.NotEmpty(cut.FindAll(".kpi-delta-positive"));
        Assert.Contains("Total de entradas no período selecionado", cut.Find("[role='tooltip']").TextContent);
    }

    [Fact]
    public void ReportKpiCard_Should_Invert_Delta_Colors_When_Configured()
    {
        var cut = Render<ReportKpiCard>(parameters => parameters
            .Add(p => p.Title, "Sangrias")
            .Add(p => p.NumericValue, 300m)
            .Add(p => p.DeltaPercentage, -15.2m)
            .Add(p => p.InvertDeltaColors, true));

        Assert.Contains("-15,2%", cut.Markup);
        Assert.NotEmpty(cut.FindAll(".kpi-delta-positive"));
    }

    [Fact]
    public void ReportKpiCard_Should_Render_Neutral_Badge_For_Zero_Delta()
    {
        var cut = Render<ReportKpiCard>(parameters => parameters
            .Add(p => p.Title, "Ticket Médio")
            .Add(p => p.NumericValue, 85m)
            .Add(p => p.DeltaPercentage, 0m));

        Assert.Contains("0,0%", cut.Markup);
        Assert.NotEmpty(cut.FindAll(".kpi-delta-neutral"));
    }

    [Fact]
    public void ReportExportMenu_Should_Invoke_Csv_And_Pdf_Callbacks()
    {
        var csvCalled = false;
        var pdfCalled = false;

        var cut = Render<ReportExportMenu>(parameters => parameters
            .Add(p => p.OnExportCsv, () => csvCalled = true)
            .Add(p => p.OnExportPdf, () => pdfCalled = true));

        cut.Find("button[data-export-format='csv']").Click();
        cut.Find("button[data-export-format='pdf']").Click();

        Assert.True(csvCalled);
        Assert.True(pdfCalled);
    }

    [Fact]
    public void ReportExportMenu_Should_Disable_Buttons_And_Show_Loading_While_Exporting()
    {
        var cut = Render<ReportExportMenu>(parameters => parameters
            .Add(p => p.IsExportingPdf, true));

        var csvBtn = cut.Find("button[data-export-format='csv']");
        var pdfBtn = cut.Find("button[data-export-format='pdf']");

        Assert.True(csvBtn.HasAttribute("disabled"));
        Assert.True(pdfBtn.HasAttribute("disabled"));
        Assert.Equal("true", pdfBtn.GetAttribute("aria-busy"));
        Assert.Contains("Gerando PDF...", pdfBtn.TextContent);
    }

    [Fact]
    public void ReportTimeSeriesChart_Should_Render_Svg_Bars_And_Line_Modes()
    {
        var points = new[]
        {
            new ReportTimeSeriesPoint("01/12", 1200m, 200m),
            new ReportTimeSeriesPoint("02/12", 1850m, 150m),
            new ReportTimeSeriesPoint("03/12", 950m, 100m)
        };

        var barCut = Render<ReportTimeSeriesChart>(parameters => parameters
            .Add(p => p.Title, "Evolução Diária")
            .Add(p => p.Points, points)
            .Add(p => p.Mode, ReportTimeSeriesMode.Bar));

        Assert.Equal(3, barCut.FindAll("rect.chart-bar-primary").Count);
        Assert.Equal(3, barCut.FindAll("rect.chart-bar-secondary").Count);

        var lineCut = Render<ReportTimeSeriesChart>(parameters => parameters
            .Add(p => p.Title, "Evolução Diária")
            .Add(p => p.Points, points)
            .Add(p => p.Mode, ReportTimeSeriesMode.Line));

        Assert.Single(lineCut.FindAll("polyline.chart-line-primary"));
        Assert.Single(lineCut.FindAll("polyline.chart-line-secondary"));
        Assert.Equal(3, lineCut.FindAll("circle.chart-dot").Count);
    }

    [Fact]
    public void ReportTimeSeriesChart_Should_Render_Empty_State_When_No_Points()
    {
        var cut = Render<ReportTimeSeriesChart>(parameters => parameters
            .Add(p => p.Title, "Evolução Diária")
            .Add(p => p.Points, Array.Empty<ReportTimeSeriesPoint>()));

        Assert.Contains("Sem dados para o período selecionado.", cut.Find("[role='status']").TextContent);
    }

    [Fact]
    public void ReportDistributionChart_Should_Render_Bars_And_Switch_To_Donut()
    {
        var items = new[]
        {
            new ReportDistributionItem("Pix", 600m, 60m, 12),
            new ReportDistributionItem("Crédito", 400m, 40m, 8)
        };

        var cut = Render<ReportDistributionChart>(parameters => parameters
            .Add(p => p.Title, "Formas de Pagamento")
            .Add(p => p.Items, items)
            .Add(p => p.Mode, ReportDistributionMode.HorizontalBars));

        Assert.Equal(2, cut.FindAll("li.bar-row").Count);
        Assert.Contains("Pix", cut.Markup);
        Assert.Contains("60,0%", cut.Markup);

        cut.FindAll("button.mode-btn").Single(b => b.TextContent.Contains("Rosca")).Click();

        Assert.Equal(2, cut.FindAll("circle.donut-segment").Count);
        Assert.Contains("1.000,00", cut.Find(".donut-center-value").TextContent);
    }

    [Theory]
    [InlineData("Administrator")]
    [InlineData("Receptionist")]
    [InlineData("Operator")]
    public void NavMenu_Should_Show_Shop_Reports_Link_For_Shop_Roles(string role)
    {
        var auth = this.AddAuthorization();
        auth.SetAuthorized("user@lavaway.com");
        auth.SetRoles(role);

        var cut = Render<NavMenu>();

        Assert.NotEmpty(cut.FindAll("a[href='reports']"));
        Assert.Empty(cut.FindAll("a[href='platform/reports']"));
    }

    [Theory]
    [InlineData("SuperAdmin")]
    [InlineData("PlatformSupport")]
    [InlineData("PlatformBillingAdmin")]
    [InlineData("PlatformAuditor")]
    public void NavMenu_Should_Show_Platform_Reports_Link_For_Platform_Metrics_Roles(string role)
    {
        var auth = this.AddAuthorization();
        auth.SetAuthorized("ops@lavaway.com");
        auth.SetRoles(role);

        var cut = Render<NavMenu>();

        Assert.NotEmpty(cut.FindAll("a[href='platform/reports']"));
        Assert.Contains("Saúde &amp; Churn", cut.Markup);
    }
}

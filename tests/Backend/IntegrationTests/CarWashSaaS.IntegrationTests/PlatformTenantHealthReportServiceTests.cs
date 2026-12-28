using CarWashSaaS.Api.Services;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.IntegrationTests;

public sealed class PlatformTenantHealthReportServiceTests
{
    private static readonly DateTimeOffset FixedNowUtc = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero); // 12:00 BRT

    private sealed class FakeTenantsLookup(IReadOnlyList<TenantHealthBasicSnapshotDto> items) : IPlatformTenantHealthTenantsLookup
    {
        public Task<IReadOnlyList<TenantHealthBasicSnapshotDto>> ListTenantSnapshotsAsync(CancellationToken ct = default) =>
            Task.FromResult(items);
    }

    private sealed class FakeBillingLookup(IReadOnlyDictionary<Guid, TenantHealthBillingSnapshotDto> map) : IPlatformTenantHealthBillingLookup
    {
        public Task<IReadOnlyDictionary<Guid, TenantHealthBillingSnapshotDto>> GetTenantBillingSnapshotsAsync(CancellationToken ct = default) =>
            Task.FromResult(map);
    }

    private sealed class FakeYardLookup(IReadOnlyDictionary<Guid, TenantHealthYardSnapshotDto> map) : IPlatformTenantHealthYardLookup
    {
        public DateTimeOffset? LastCurrentStartUtc { get; private set; }
        public DateTimeOffset? LastCurrentEndUtc { get; private set; }
        public DateTimeOffset? LastPreviousStartUtc { get; private set; }
        public DateTimeOffset? LastPreviousEndUtc { get; private set; }

        public Task<IReadOnlyDictionary<Guid, TenantHealthYardSnapshotDto>> GetTenantYardSnapshotsAsync(
            DateTimeOffset currentStartUtc,
            DateTimeOffset currentEndUtc,
            DateTimeOffset previousStartUtc,
            DateTimeOffset previousEndUtc,
            CancellationToken ct = default)
        {
            LastCurrentStartUtc = currentStartUtc;
            LastCurrentEndUtc = currentEndUtc;
            LastPreviousStartUtc = previousStartUtc;
            LastPreviousEndUtc = previousEndUtc;
            return Task.FromResult(map);
        }
    }

    private sealed class FakeWhatsAppLookup(IReadOnlyDictionary<Guid, TenantHealthWhatsAppSnapshotDto> map) : IPlatformTenantHealthWhatsAppLookup
    {
        public Task<IReadOnlyDictionary<Guid, TenantHealthWhatsAppSnapshotDto>> GetTenantWhatsAppSnapshotsAsync(
            DateOnly referenceDateBrazil,
            CancellationToken ct = default) =>
            Task.FromResult(map);
    }

    [Theory]
    [InlineData("Delinquent", "Inadimplente")]
    [InlineData("GracePeriod", "Assinatura em carência")]
    public void Classifier_ShouldMarkHighRisk_WhenSubscriptionIsDelinquentOrGracePeriod(
        string status,
        string expectedReason)
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: status,
            tenantCreatedAtUtc: FixedNowUtc.AddDays(-60),
            trialEndsAtUtc: null,
            workOrdersInPeriod: 30,
            previousPeriodWorkOrders: 30,
            lastWorkOrderAtUtc: FixedNowUtc.AddHours(-2),
            whatsAppIsConfigured: true,
            whatsAppConnectionStatus: "Connected",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.HighRisk, result.RiskLevel);
        Assert.Contains(expectedReason, result.Reasons);
    }

    [Fact]
    public void Classifier_ShouldMarkHighRisk_WhenActiveTenantHas7OrMoreDaysWithoutWorkOrdersAfter48h()
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: "Active",
            tenantCreatedAtUtc: FixedNowUtc.AddDays(-30),
            trialEndsAtUtc: null,
            workOrdersInPeriod: 0,
            previousPeriodWorkOrders: 10,
            lastWorkOrderAtUtc: FixedNowUtc.AddDays(-11),
            whatsAppIsConfigured: false,
            whatsAppConnectionStatus: "NotConfigured",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.HighRisk, result.RiskLevel);
        Assert.Equal(11, result.DaysSinceLastActivity);
        Assert.Contains("11 dias sem OS", result.Reasons);
    }

    [Fact]
    public void Classifier_ShouldNotMarkHighRiskForInactivity_WhenAccountIsYoungerThan48Hours()
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: "Trial",
            tenantCreatedAtUtc: FixedNowUtc.AddHours(-24),
            trialEndsAtUtc: FixedNowUtc.AddDays(13),
            workOrdersInPeriod: 0,
            previousPeriodWorkOrders: 0,
            lastWorkOrderAtUtc: null,
            whatsAppIsConfigured: false,
            whatsAppConnectionStatus: "NotConfigured",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.Healthy, result.RiskLevel);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void Classifier_ShouldMarkWarning_WhenWorkOrdersDropMoreThan40Percent_WithPreviousBaseAtLeast5()
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: "Active",
            tenantCreatedAtUtc: FixedNowUtc.AddDays(-60),
            trialEndsAtUtc: null,
            workOrdersInPeriod: 2,
            previousPeriodWorkOrders: 10,
            lastWorkOrderAtUtc: FixedNowUtc.AddDays(-1),
            whatsAppIsConfigured: true,
            whatsAppConnectionStatus: "Connected",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.Warning, result.RiskLevel);
        Assert.Equal(-80m, result.WorkOrdersDeltaPercentage);
        Assert.Contains("Queda de 80% nas OS", result.Reasons);
    }

    [Fact]
    public void Classifier_ShouldNotMarkWarningForDrop_WhenPreviousPeriodHasFewerThan5WorkOrders()
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: "Active",
            tenantCreatedAtUtc: FixedNowUtc.AddDays(-60),
            trialEndsAtUtc: null,
            workOrdersInPeriod: 1,
            previousPeriodWorkOrders: 4,
            lastWorkOrderAtUtc: FixedNowUtc.AddDays(-1),
            whatsAppIsConfigured: false,
            whatsAppConnectionStatus: "NotConfigured",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.Healthy, result.RiskLevel);
        Assert.Empty(result.Reasons);
    }

    [Fact]
    public void Classifier_ShouldMarkWarning_WhenTrialExpiresWithin3Days()
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: "Trial",
            tenantCreatedAtUtc: FixedNowUtc.AddDays(-11),
            trialEndsAtUtc: FixedNowUtc.AddDays(2),
            workOrdersInPeriod: 12,
            previousPeriodWorkOrders: 10,
            lastWorkOrderAtUtc: FixedNowUtc.AddHours(-4),
            whatsAppIsConfigured: false,
            whatsAppConnectionStatus: "NotConfigured",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.Warning, result.RiskLevel);
        Assert.Contains("Trial expira em 2d", result.Reasons);
    }

    [Fact]
    public void Classifier_ShouldMarkWarning_WhenWhatsAppIsConfiguredAndOffline()
    {
        var result = TenantHealthRiskClassifier.Classify(
            subscriptionStatus: "Active",
            tenantCreatedAtUtc: FixedNowUtc.AddDays(-30),
            trialEndsAtUtc: null,
            workOrdersInPeriod: 15,
            previousPeriodWorkOrders: 14,
            lastWorkOrderAtUtc: FixedNowUtc.AddHours(-3),
            whatsAppIsConfigured: true,
            whatsAppConnectionStatus: "Offline",
            nowUtc: FixedNowUtc);

        Assert.Equal(TenantHealthRiskLevel.Warning, result.RiskLevel);
        Assert.Contains("WhatsApp offline", result.Reasons);
    }

    [Fact]
    public async Task GetTenantHealthReportAsync_ShouldAggregateKpis_ExcludeCanceledByDefault_AndSortByRiskAndMrr()
    {
        var idHigh = Guid.NewGuid();
        var idWarn = Guid.NewGuid();
        var idHealthy = Guid.NewGuid();
        var idCanceled = Guid.NewGuid();

        var tenants = new List<TenantHealthBasicSnapshotDto>
        {
            new(idHealthy, "Lava Bem Saudável", "Active", FixedNowUtc.AddDays(-90)),
            new(idWarn, "Estética Atenção", "Active", FixedNowUtc.AddDays(-60)),
            new(idHigh, "Auto Spa Crítico", "Active", FixedNowUtc.AddDays(-45)),
            new(idCanceled, "Lava Cancelado", "Canceled", FixedNowUtc.AddDays(-120))
        };

        var billing = new Dictionary<Guid, TenantHealthBillingSnapshotDto>
        {
            [idHealthy] = new(idHealthy, "Pro", "Active", 199m, null),
            [idWarn] = new(idWarn, "Enterprise", "Active", 399m, null),
            [idHigh] = new(idHigh, "Pro", "Delinquent", 249m, null),
            [idCanceled] = new(idCanceled, "Starter", "Canceled", 99m, null)
        };

        var yard = new Dictionary<Guid, TenantHealthYardSnapshotDto>
        {
            [idHealthy] = new(idHealthy, 25, 20, FixedNowUtc.AddHours(-5)),
            [idWarn] = new(idWarn, 10, 10, FixedNowUtc.AddHours(-3)),
            [idHigh] = new(idHigh, 0, 15, FixedNowUtc.AddDays(-10)),
            [idCanceled] = new(idCanceled, 0, 0, null)
        };

        var whatsApp = new Dictionary<Guid, TenantHealthWhatsAppSnapshotDto>
        {
            [idHealthy] = new(idHealthy, true, "Connected", 50, 500),
            [idWarn] = new(idWarn, true, "Offline", 10, 500),
            [idHigh] = new(idHigh, false, "NotConfigured", 0, 0)
        };

        var yardLookup = new FakeYardLookup(yard);
        var service = new PlatformTenantHealthReportService(
            new FakeTenantsLookup(tenants),
            new FakeBillingLookup(billing),
            yardLookup,
            new FakeWhatsAppLookup(whatsApp),
            () => FixedNowUtc);

        var result = await service.GetTenantHealthReportAsync(new PlatformTenantHealthQuery());

        Assert.True(result.IsSuccess);
        var report = result.Value!;
        Assert.Equal(new DateOnly(2026, 12, 1), report.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 28), report.EndDate);
        Assert.Equal(3, report.TotalTenants); // Canceled excluded by default
        Assert.Equal(1, report.HighRiskCount);
        Assert.Equal(1, report.WarningCount);
        Assert.Equal(1, report.HealthyCount);
        Assert.Equal(648m, report.MrrAtRisk); // 249 (HighRisk) + 399 (Warning)
        Assert.Equal(66.67m, report.ActiveTenantsRatePercentage); // 2 of 3 had WO > 0

        // Default sort: HighRisk -> Warning -> Healthy
        Assert.Equal(idHigh, report.Tenants[0].TenantId);
        Assert.Equal(idWarn, report.Tenants[1].TenantId);
        Assert.Equal(idHealthy, report.Tenants[2].TenantId);
    }

    [Fact]
    public async Task GetTenantHealthReportAsync_ShouldSupportFiltersAndSorting()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var idCanceled = Guid.NewGuid();

        var tenants = new List<TenantHealthBasicSnapshotDto>
        {
            new(id1, "Alpha Wash", "Active", FixedNowUtc.AddDays(-40)),
            new(id2, "Beta Detail", "Active", FixedNowUtc.AddDays(-40)),
            new(idCanceled, "Gamma Cancelado", "Canceled", FixedNowUtc.AddDays(-40))
        };

        var billing = new Dictionary<Guid, TenantHealthBillingSnapshotDto>
        {
            [id1] = new(id1, "Pro", "Active", 150m, null),
            [id2] = new(id2, "Enterprise", "Active", 500m, null),
            [idCanceled] = new(idCanceled, "Pro", "Canceled", 150m, null)
        };

        var yard = new Dictionary<Guid, TenantHealthYardSnapshotDto>
        {
            [id1] = new(id1, 10, 10, FixedNowUtc.AddHours(-2)),
            [id2] = new(id2, 20, 20, FixedNowUtc.AddHours(-1))
        };

        var service = new PlatformTenantHealthReportService(
            new FakeTenantsLookup(tenants),
            new FakeBillingLookup(billing),
            new FakeYardLookup(yard),
            new FakeWhatsAppLookup(new Dictionary<Guid, TenantHealthWhatsAppSnapshotDto>()),
            () => FixedNowUtc);

        // Filter by PlanTier + SortBy mrr desc
        var byPlan = await service.GetTenantHealthReportAsync(new PlatformTenantHealthQuery(
            PlanTier: "Enterprise",
            SortBy: "mrr",
            SortDir: "desc"));

        Assert.True(byPlan.IsSuccess);
        Assert.Single(byPlan.Value!.Tenants);
        Assert.Equal("Beta Detail", byPlan.Value.Tenants[0].TenantName);

        // Explicit Status=Canceled includes canceled tenants
        var canceledOnly = await service.GetTenantHealthReportAsync(new PlatformTenantHealthQuery(
            Status: "Canceled"));

        Assert.True(canceledOnly.IsSuccess);
        Assert.Single(canceledOnly.Value!.Tenants);
        Assert.Equal("Gamma Cancelado", canceledOnly.Value.Tenants[0].TenantName);
    }

    [Fact]
    public async Task GetTenantHealthReportAsync_ShouldRejectDateRangeExceeding365Days()
    {
        var service = new PlatformTenantHealthReportService(
            new FakeTenantsLookup([]),
            new FakeBillingLookup(new Dictionary<Guid, TenantHealthBillingSnapshotDto>()),
            new FakeYardLookup(new Dictionary<Guid, TenantHealthYardSnapshotDto>()),
            new FakeWhatsAppLookup(new Dictionary<Guid, TenantHealthWhatsAppSnapshotDto>()),
            () => FixedNowUtc);

        var result = await service.GetTenantHealthReportAsync(new PlatformTenantHealthQuery(
            StartDate: new DateOnly(2025, 1, 1),
            EndDate: new DateOnly(2026, 1, 1)));

        Assert.False(result.IsSuccess);
        Assert.Equal(ReportDateRangeValidator.DateRangeTooLongCode, result.Error!.Code);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }
}

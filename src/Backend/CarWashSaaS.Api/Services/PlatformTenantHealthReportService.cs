using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services;

public sealed class PlatformTenantHealthReportService(
    IPlatformTenantHealthTenantsLookup tenantsLookup,
    IPlatformTenantHealthBillingLookup billingLookup,
    IPlatformTenantHealthYardLookup yardLookup,
    IPlatformTenantHealthWhatsAppLookup whatsAppLookup,
    Func<DateTimeOffset>? utcNowProvider = null)
{
    private readonly Func<DateTimeOffset> _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);

    public async Task<Result<PlatformTenantHealthReportDto>> GetTenantHealthReportAsync(
        PlatformTenantHealthQuery? query,
        CancellationToken ct = default)
    {
        var effectiveQuery = query ?? new PlatformTenantHealthQuery();
        var nowUtc = _utcNowProvider();
        var todayBrazil = DateOnly.FromDateTime(BrazilTime.ToBrazilTime(nowUtc).DateTime);

        var rangeResult = ReportDateRangeValidator.ValidateAndResolve(
            new DateRangeQuery(effectiveQuery.StartDate, effectiveQuery.EndDate, effectiveQuery.Preset),
            todayBrazil);

        if (!rangeResult.IsSuccess)
        {
            return Result<PlatformTenantHealthReportDto>.Failure(rangeResult.Error!);
        }

        var currentRange = rangeResult.Value!;
        var previousRange = currentRange.GetPreviousPeriod();

        var tenantsTask = tenantsLookup.ListTenantSnapshotsAsync(ct);
        var billingTask = billingLookup.GetTenantBillingSnapshotsAsync(ct);
        var yardTask = yardLookup.GetTenantYardSnapshotsAsync(
            currentRange.StartUtc,
            currentRange.EndUtc,
            previousRange.StartUtc,
            previousRange.EndUtc,
            ct);
        var whatsAppTask = whatsAppLookup.GetTenantWhatsAppSnapshotsAsync(todayBrazil, ct);

        await Task.WhenAll(tenantsTask, billingTask, yardTask, whatsAppTask);

        var tenants = await tenantsTask;
        var billingByTenant = await billingTask;
        var yardByTenant = await yardTask;
        var whatsAppByTenant = await whatsAppTask;

        var rows = new List<TenantHealthRowDto>(tenants.Count);

        foreach (var tenant in tenants)
        {
            billingByTenant.TryGetValue(tenant.TenantId, out var billing);
            yardByTenant.TryGetValue(tenant.TenantId, out var yard);
            whatsAppByTenant.TryGetValue(tenant.TenantId, out var whatsApp);

            var planTier = billing?.PlanTier ?? "None";
            var subscriptionStatus = billing?.SubscriptionStatus ?? tenant.TenantStatus;
            var monthlyPrice = billing?.MonthlyPrice ?? 0m;
            var trialEndsAtUtc = billing?.TrialEndsAtUtc;

            var workOrdersInPeriod = yard?.WorkOrdersInPeriod ?? 0;
            var previousPeriodWorkOrders = yard?.PreviousPeriodWorkOrders ?? 0;
            var lastWorkOrderAtUtc = yard?.LastWorkOrderAtUtc;

            var whatsAppIsConfigured = whatsApp?.IsConfigured ?? false;
            var whatsAppStatus = whatsAppIsConfigured
                ? (whatsApp?.ConnectionStatus ?? "Offline")
                : "NotConfigured";
            var whatsAppQuotaUsed = whatsApp?.QuotaUsed ?? 0;
            var whatsAppQuotaLimit = whatsApp?.QuotaLimit ?? 0;

            var isCanceled = string.Equals(subscriptionStatus, "Canceled", StringComparison.OrdinalIgnoreCase);
            var explicitlyRequestingCanceled =
                effectiveQuery.IncludeCanceled ||
                string.Equals(effectiveQuery.Status, "Canceled", StringComparison.OrdinalIgnoreCase);

            if (isCanceled && !explicitlyRequestingCanceled)
            {
                continue;
            }

            var classification = TenantHealthRiskClassifier.Classify(
                subscriptionStatus,
                tenant.CreatedAtUtc,
                trialEndsAtUtc,
                workOrdersInPeriod,
                previousPeriodWorkOrders,
                lastWorkOrderAtUtc,
                whatsAppIsConfigured,
                whatsAppStatus,
                nowUtc);

            rows.Add(new TenantHealthRowDto(
                TenantId: tenant.TenantId,
                TenantName: tenant.TenantName,
                PlanTier: planTier,
                SubscriptionStatus: subscriptionStatus,
                MonthlyPrice: monthlyPrice,
                WorkOrdersInPeriod: workOrdersInPeriod,
                PreviousPeriodWorkOrders: previousPeriodWorkOrders,
                WorkOrdersDeltaPercentage: classification.WorkOrdersDeltaPercentage,
                LastWorkOrderAtUtc: lastWorkOrderAtUtc,
                DaysSinceLastActivity: classification.DaysSinceLastActivity,
                WhatsAppStatus: whatsAppStatus,
                WhatsAppQuotaUsed: whatsAppQuotaUsed,
                WhatsAppQuotaLimit: whatsAppQuotaLimit,
                RiskLevel: classification.RiskLevel,
                RiskReasons: classification.Reasons,
                TrialEndsAtUtc: trialEndsAtUtc,
                TenantCreatedAtUtc: tenant.CreatedAtUtc));
        }

        var filtered = ApplyFilters(rows, effectiveQuery);
        var sorted = ApplySorting(filtered, effectiveQuery.SortBy, effectiveQuery.SortDir);

        var totalTenants = sorted.Count;
        var highRiskCount = sorted.Count(r => r.RiskLevel == TenantHealthRiskLevel.HighRisk);
        var warningCount = sorted.Count(r => r.RiskLevel == TenantHealthRiskLevel.Warning);
        var healthyCount = sorted.Count(r => r.RiskLevel == TenantHealthRiskLevel.Healthy);
        var mrrAtRisk = sorted
            .Where(r => r.RiskLevel is TenantHealthRiskLevel.HighRisk or TenantHealthRiskLevel.Warning)
            .Sum(r => r.MonthlyPrice);
        var activeTenantsCount = sorted.Count(r => r.WorkOrdersInPeriod > 0);
        var activeTenantsRatePercentage = totalTenants == 0
            ? 0m
            : Math.Round((activeTenantsCount / (decimal)totalTenants) * 100m, 2, MidpointRounding.AwayFromZero);

        return Result<PlatformTenantHealthReportDto>.Success(new PlatformTenantHealthReportDto(
            StartDate: currentRange.StartDate,
            EndDate: currentRange.EndDate,
            PreviousPeriodStartDate: previousRange.StartDate,
            PreviousPeriodEndDate: previousRange.EndDate,
            TotalTenants: totalTenants,
            HighRiskCount: highRiskCount,
            WarningCount: warningCount,
            HealthyCount: healthyCount,
            MrrAtRisk: mrrAtRisk,
            ActiveTenantsRatePercentage: activeTenantsRatePercentage,
            Tenants: sorted));
    }

    private static List<TenantHealthRowDto> ApplyFilters(
        List<TenantHealthRowDto> rows,
        PlatformTenantHealthQuery query)
    {
        IEnumerable<TenantHealthRowDto> filtered = rows;

        if (query.RiskLevel.HasValue)
        {
            filtered = filtered.Where(r => r.RiskLevel == query.RiskLevel.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.PlanTier))
        {
            var planFilter = query.PlanTier.Trim();
            filtered = filtered.Where(r => string.Equals(r.PlanTier, planFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Status))
        {
            var statusFilter = query.Status.Trim();
            filtered = filtered.Where(r => string.Equals(r.SubscriptionStatus, statusFilter, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            filtered = filtered.Where(r => r.TenantName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        return filtered.ToList();
    }

    private static List<TenantHealthRowDto> ApplySorting(
        List<TenantHealthRowDto> rows,
        string? sortBy,
        string? sortDir)
    {
        var key = sortBy?.Trim().ToLowerInvariant() ?? "risk";
        var isAscending = string.IsNullOrWhiteSpace(sortDir)
            ? key == "name"
            : string.Equals(sortDir.Trim(), "asc", StringComparison.OrdinalIgnoreCase);

        IOrderedEnumerable<TenantHealthRowDto> ordered = key switch
        {
            "mrr" => isAscending
                ? rows.OrderBy(r => r.MonthlyPrice).ThenByDescending(r => (int)r.RiskLevel)
                : rows.OrderByDescending(r => r.MonthlyPrice).ThenByDescending(r => (int)r.RiskLevel),
            "inactivity" => isAscending
                ? rows.OrderBy(r => r.DaysSinceLastActivity ?? -1).ThenByDescending(r => (int)r.RiskLevel)
                : rows.OrderByDescending(r => r.DaysSinceLastActivity ?? -1).ThenByDescending(r => (int)r.RiskLevel),
            "delta" => isAscending
                ? rows.OrderBy(r => r.WorkOrdersDeltaPercentage ?? decimal.MinValue).ThenByDescending(r => (int)r.RiskLevel)
                : rows.OrderByDescending(r => r.WorkOrdersDeltaPercentage ?? decimal.MinValue).ThenByDescending(r => (int)r.RiskLevel),
            "name" => isAscending
                ? rows.OrderBy(r => r.TenantName, StringComparer.OrdinalIgnoreCase)
                : rows.OrderByDescending(r => r.TenantName, StringComparer.OrdinalIgnoreCase),
            _ => isAscending
                ? rows.OrderBy(r => (int)r.RiskLevel)
                    .ThenBy(r => r.MonthlyPrice)
                    .ThenBy(r => r.TenantName, StringComparer.OrdinalIgnoreCase)
                : rows.OrderByDescending(r => (int)r.RiskLevel)
                    .ThenByDescending(r => r.MonthlyPrice)
                    .ThenByDescending(r => r.DaysSinceLastActivity ?? -1)
                    .ThenBy(r => r.TenantName, StringComparer.OrdinalIgnoreCase)
        };

        return ordered.ToList();
    }
}

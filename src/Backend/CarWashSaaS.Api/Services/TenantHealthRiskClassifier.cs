using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services;

public sealed record TenantHealthClassificationResult(
    TenantHealthRiskLevel RiskLevel,
    IReadOnlyList<string> Reasons,
    int? DaysSinceLastActivity,
    decimal? WorkOrdersDeltaPercentage);

/// <summary>
/// Motor transparente de classificação de saúde, engajamento e risco de churn por tenant (Fase R3.1).
/// </summary>
public static class TenantHealthRiskClassifier
{
    public const int HighRiskInactivityDays = 7;
    public const int NewAccountGraceHours = 48;
    public const int WarningMinPreviousWorkOrders = 5;
    public const decimal WarningDropThresholdPercentage = -40m;
    public const int WarningTrialExpiryDays = 3;

    public static TenantHealthClassificationResult Classify(
        string subscriptionStatus,
        DateTimeOffset tenantCreatedAtUtc,
        DateTimeOffset? trialEndsAtUtc,
        int workOrdersInPeriod,
        int previousPeriodWorkOrders,
        DateTimeOffset? lastWorkOrderAtUtc,
        bool whatsAppIsConfigured,
        string whatsAppConnectionStatus,
        DateTimeOffset nowUtc)
    {
        var daysSinceLastActivity = CalculateDaysSinceLastActivity(lastWorkOrderAtUtc, tenantCreatedAtUtc, nowUtc);
        var deltaPercentage = CalculateWorkOrdersDeltaPercentage(workOrdersInPeriod, previousPeriodWorkOrders);

        if (string.Equals(subscriptionStatus, "Canceled", StringComparison.OrdinalIgnoreCase))
        {
            return new TenantHealthClassificationResult(
                TenantHealthRiskLevel.Healthy,
                ["Assinatura cancelada"],
                daysSinceLastActivity,
                deltaPercentage);
        }

        var reasons = new List<string>();
        var isHighRisk = false;
        var isWarning = false;

        // 1. Regras de Alto Risco (HighRisk)
        if (string.Equals(subscriptionStatus, "Delinquent", StringComparison.OrdinalIgnoreCase))
        {
            isHighRisk = true;
            reasons.Add("Inadimplente");
        }
        else if (string.Equals(subscriptionStatus, "GracePeriod", StringComparison.OrdinalIgnoreCase))
        {
            isHighRisk = true;
            reasons.Add("Assinatura em carência");
        }

        var isActiveOrTrial =
            string.Equals(subscriptionStatus, "Active", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(subscriptionStatus, "Trial", StringComparison.OrdinalIgnoreCase);

        var accountAge = nowUtc - tenantCreatedAtUtc;
        if (isActiveOrTrial &&
            accountAge >= TimeSpan.FromHours(NewAccountGraceHours) &&
            daysSinceLastActivity >= HighRiskInactivityDays)
        {
            isHighRisk = true;
            reasons.Add(lastWorkOrderAtUtc.HasValue
                ? $"{daysSinceLastActivity} dias sem OS"
                : $"{daysSinceLastActivity} dias sem criar OS");
        }

        // 2. Regras de Atenção (Warning)
        if (previousPeriodWorkOrders >= WarningMinPreviousWorkOrders &&
            deltaPercentage.HasValue &&
            deltaPercentage.Value < WarningDropThresholdPercentage)
        {
            isWarning = true;
            var dropAbs = Math.Abs(Math.Round(deltaPercentage.Value, 0, MidpointRounding.AwayFromZero));
            reasons.Add($"Queda de {dropAbs}% nas OS");
        }

        if (string.Equals(subscriptionStatus, "Trial", StringComparison.OrdinalIgnoreCase) &&
            trialEndsAtUtc.HasValue)
        {
            var remaining = trialEndsAtUtc.Value - nowUtc;
            if (remaining <= TimeSpan.FromDays(WarningTrialExpiryDays))
            {
                isWarning = true;
                if (remaining <= TimeSpan.Zero)
                {
                    reasons.Add("Trial expirado");
                }
                else
                {
                    var remainingDays = Math.Max(1, (int)Math.Ceiling(remaining.TotalDays));
                    reasons.Add($"Trial expira em {remainingDays}d");
                }
            }
        }

        if (whatsAppIsConfigured && IsWhatsAppOffline(whatsAppConnectionStatus))
        {
            isWarning = true;
            reasons.Add("WhatsApp offline");
        }

        var riskLevel = isHighRisk
            ? TenantHealthRiskLevel.HighRisk
            : isWarning
                ? TenantHealthRiskLevel.Warning
                : TenantHealthRiskLevel.Healthy;

        return new TenantHealthClassificationResult(
            riskLevel,
            reasons,
            daysSinceLastActivity,
            deltaPercentage);
    }

    private static int CalculateDaysSinceLastActivity(
        DateTimeOffset? lastWorkOrderAtUtc,
        DateTimeOffset tenantCreatedAtUtc,
        DateTimeOffset nowUtc)
    {
        var referenceUtc = lastWorkOrderAtUtc ?? tenantCreatedAtUtc;
        var elapsed = nowUtc - referenceUtc;
        return elapsed <= TimeSpan.Zero ? 0 : (int)Math.Floor(elapsed.TotalDays);
    }

    private static decimal? CalculateWorkOrdersDeltaPercentage(int current, int previous)
    {
        if (previous == 0)
        {
            return current == 0 ? 0m : null;
        }

        var rawDelta = ((current - previous) / (decimal)previous) * 100m;
        return Math.Round(rawDelta, 2, MidpointRounding.AwayFromZero);
    }

    private static bool IsWhatsAppOffline(string? connectionStatus)
    {
        if (string.IsNullOrWhiteSpace(connectionStatus))
        {
            return true;
        }

        return !string.Equals(connectionStatus, "Connected", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(connectionStatus, "Online", StringComparison.OrdinalIgnoreCase);
    }
}

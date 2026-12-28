using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.Billing.Infrastructure.Repositories;

public sealed class PlatformTenantHealthBillingLookup(BillingDbContext dbContext)
    : IPlatformTenantHealthBillingLookup
{
    public async Task<IReadOnlyDictionary<Guid, TenantHealthBillingSnapshotDto>> GetTenantBillingSnapshotsAsync(
        CancellationToken ct = default)
    {
        var rows = await dbContext.TenantSaasSubscriptions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(s => new
            {
                s.TenantId,
                s.PlanTier,
                s.Status,
                s.MonthlyPrice,
                s.CurrentPeriodEndUtc,
                s.UpdatedAtUtc
            })
            .ToListAsync(ct);

        return rows
            .GroupBy(s => s.TenantId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var latest = g.OrderByDescending(x => x.UpdatedAtUtc).First();
                    return new TenantHealthBillingSnapshotDto(
                        TenantId: latest.TenantId,
                        PlanTier: latest.PlanTier.ToString(),
                        SubscriptionStatus: latest.Status.ToString(),
                        MonthlyPrice: latest.MonthlyPrice,
                        TrialEndsAtUtc: latest.Status == TenantSubscriptionStatus.Trial
                            ? latest.CurrentPeriodEndUtc
                            : null);
                });
    }
}

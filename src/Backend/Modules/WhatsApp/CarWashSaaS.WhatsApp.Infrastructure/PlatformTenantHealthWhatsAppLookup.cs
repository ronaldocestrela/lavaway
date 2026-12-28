using CarWashSaaS.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.WhatsApp.Infrastructure;

public sealed class PlatformTenantHealthWhatsAppLookup(WhatsAppDbContext dbContext)
    : IPlatformTenantHealthWhatsAppLookup
{
    public async Task<IReadOnlyDictionary<Guid, TenantHealthWhatsAppSnapshotDto>> GetTenantWhatsAppSnapshotsAsync(
        DateOnly referenceDateBrazil,
        CancellationToken ct = default)
    {
        var connections = await dbContext.WhatsAppConnections
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(c => new
            {
                c.TenantId,
                c.Status,
                c.UpdatedAt
            })
            .ToListAsync(ct);

        var quotas = await dbContext.TenantWhatsAppQuotas
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Select(q => new
            {
                q.TenantId,
                q.SentToday,
                q.MaxMessagesPerDay,
                q.CurrentDayWindowUtc,
                q.UpdatedAt
            })
            .ToListAsync(ct);

        var latestConnections = connections
            .GroupBy(c => c.TenantId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.UpdatedAt).First());

        var latestQuotas = quotas
            .GroupBy(q => q.TenantId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(x => x.UpdatedAt).First());

        var tenantIds = latestConnections.Keys
            .Union(latestQuotas.Keys)
            .ToList();

        var result = new Dictionary<Guid, TenantHealthWhatsAppSnapshotDto>(tenantIds.Count);

        foreach (var tenantId in tenantIds)
        {
            var hasConnection = latestConnections.TryGetValue(tenantId, out var conn);
            var hasQuota = latestQuotas.TryGetValue(tenantId, out var quota);

            var quotaUsed = hasQuota && quota!.CurrentDayWindowUtc.ToBrazilDateOnly() == referenceDateBrazil
                ? quota.SentToday
                : 0;
            var quotaLimit = hasQuota ? quota!.MaxMessagesPerDay : 0;

            result[tenantId] = new TenantHealthWhatsAppSnapshotDto(
                TenantId: tenantId,
                IsConfigured: hasConnection,
                ConnectionStatus: hasConnection ? conn!.Status.ToString() : "NotConfigured",
                QuotaUsed: quotaUsed,
                QuotaLimit: quotaLimit);
        }

        return result;
    }
}

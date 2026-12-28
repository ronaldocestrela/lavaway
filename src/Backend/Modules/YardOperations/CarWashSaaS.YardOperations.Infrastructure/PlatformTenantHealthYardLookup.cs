using CarWashSaaS.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.YardOperations.Infrastructure;

public sealed class PlatformTenantHealthYardLookup(YardOperationsDbContext dbContext)
    : IPlatformTenantHealthYardLookup
{
    public async Task<IReadOnlyDictionary<Guid, TenantHealthYardSnapshotDto>> GetTenantYardSnapshotsAsync(
        DateTimeOffset currentStartUtc,
        DateTimeOffset currentEndUtc,
        DateTimeOffset previousStartUtc,
        DateTimeOffset previousEndUtc,
        CancellationToken ct = default)
    {
        var aggregated = await dbContext.WorkOrders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .GroupBy(w => w.TenantId)
            .Select(g => new TenantHealthYardSnapshotDto(
                g.Key,
                g.Count(w => w.CreatedAtUtc >= currentStartUtc && w.CreatedAtUtc <= currentEndUtc),
                g.Count(w => w.CreatedAtUtc >= previousStartUtc && w.CreatedAtUtc <= previousEndUtc),
                g.Max(w => (DateTimeOffset?)w.CreatedAtUtc)))
            .ToListAsync(ct);

        return aggregated.ToDictionary(x => x.TenantId);
    }
}

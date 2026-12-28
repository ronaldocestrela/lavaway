using CarWashSaaS.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.Tenants.Infrastructure;

public sealed class PlatformTenantHealthTenantsLookup(TenantsDbContext dbContext)
    : IPlatformTenantHealthTenantsLookup
{
    public async Task<IReadOnlyList<TenantHealthBasicSnapshotDto>> ListTenantSnapshotsAsync(
        CancellationToken ct = default)
    {
        return await dbContext.Tenants
            .AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new TenantHealthBasicSnapshotDto(
                t.Id,
                t.Name,
                t.Status.ToString(),
                t.CreatedAtUtc))
            .ToListAsync(ct);
    }
}

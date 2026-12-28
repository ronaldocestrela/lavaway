using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Application;
using CarWashSaaS.Tenants.Domain;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.Tenants.Infrastructure;

public sealed class StoreOperatingHoursRepository(
    TenantsDbContext dbContext,
    ICurrentTenantAccessor? currentTenantAccessor = null) : IStoreOperatingHoursRepository
{
    public async Task<IReadOnlyList<StoreOperatingDay>> GetByTenantIdAsync(Guid tenantId, CancellationToken ct = default)
    {
        EnsureTenantContext(tenantId);
        return await dbContext.StoreOperatingHours
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(d => d.TenantId == tenantId)
            .ToListAsync(ct);
    }

    public async Task ReplaceForTenantAsync(Guid tenantId, IReadOnlyList<StoreOperatingDay> days, CancellationToken ct = default)
    {
        EnsureTenantContext(tenantId);

        var existing = await dbContext.StoreOperatingHours
            .IgnoreQueryFilters()
            .Where(d => d.TenantId == tenantId)
            .ToListAsync(ct);

        if (existing.Count > 0)
        {
            dbContext.StoreOperatingHours.RemoveRange(existing);
            await dbContext.SaveChangesAsync(ct);
        }

        await dbContext.StoreOperatingHours.AddRangeAsync(days, ct);
        await dbContext.SaveChangesAsync(ct);
    }

    private void EnsureTenantContext(Guid tenantId)
    {
        if (currentTenantAccessor?.TenantId is null && currentTenantAccessor is CurrentTenantAccessor mutableAccessor)
        {
            mutableAccessor.SetTenant(tenantId);
        }
    }
}

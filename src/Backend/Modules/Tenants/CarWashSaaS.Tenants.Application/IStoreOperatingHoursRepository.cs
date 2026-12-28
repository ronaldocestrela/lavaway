using CarWashSaaS.Tenants.Domain;

namespace CarWashSaaS.Tenants.Application;

public interface IStoreOperatingHoursRepository
{
    Task<IReadOnlyList<StoreOperatingDay>> GetByTenantIdAsync(Guid tenantId, CancellationToken ct = default);
    Task ReplaceForTenantAsync(Guid tenantId, IReadOnlyList<StoreOperatingDay> days, CancellationToken ct = default);
}

using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.YardOperations.Infrastructure;

public sealed class WorkOrderRepository(YardOperationsDbContext dbContext) : IWorkOrderRepository
{
    public Task<WorkOrder?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default) =>
        dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .FirstOrDefaultAsync(order => order.TenantId == tenantId && order.Id == id, ct);

    public async Task<IReadOnlyCollection<WorkOrder>> ListRecentAsync(Guid tenantId, int limit = 20, CancellationToken ct = default) =>
        await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId)
            .OrderByDescending(order => order.CreatedAtUtc)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IReadOnlyCollection<WorkOrder>> ListActiveAsync(Guid tenantId, CancellationToken ct = default)
    {
        var cutoff = DateTimeOffset.UtcNow.AddDays(-2);
        return await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId &&
                            !order.PickedUpAtUtc.HasValue &&
                            (order.Status != WorkOrderStatus.ReadyForPickup || order.CreatedAtUtc >= cutoff))
            .OrderBy(order => order.CreatedAtUtc)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyCollection<WorkOrder>> GetWorkOrdersPendingSurveyAsync(Guid tenantId, DateTimeOffset cutoff, CancellationToken ct = default) =>
        await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId &&
                            order.PickedUpAtUtc.HasValue &&
                            order.PickedUpAtUtc.Value <= cutoff &&
                            !order.SurveySentAtUtc.HasValue)
            .OrderBy(order => order.PickedUpAtUtc)
            .ToListAsync(ct);

    public async Task<WorkOrder?> GetLatestCompletedOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
    {
        var matchingCustomerIds = await GetMatchingCustomerIdsByPhoneAsync(tenantId, customerPhone, ct);
        if (matchingCustomerIds.Count == 0) return null;

        return await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId &&
                            matchingCustomerIds.Contains(order.CustomerId) &&
                            order.PickedUpAtUtc.HasValue)
            .OrderByDescending(order => order.PickedUpAtUtc)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<WorkOrder?> GetLatestPendingSurveyOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
    {
        var matchingCustomerIds = await GetMatchingCustomerIdsByPhoneAsync(tenantId, customerPhone, ct);
        if (matchingCustomerIds.Count == 0) return null;

        return await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId &&
                            matchingCustomerIds.Contains(order.CustomerId) &&
                            order.SurveySentAtUtc.HasValue &&
                            !order.SurveyRating.HasValue &&
                            order.SurveyFeedback != "[Ignorado: Cliente com Opt-out ativo]")
            .OrderByDescending(order => order.SurveySentAtUtc)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<WorkOrder?> GetActiveOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default)
    {
        var matchingCustomerIds = await GetMatchingCustomerIdsByPhoneAsync(tenantId, customerPhone, ct);
        if (matchingCustomerIds.Count == 0) return null;

        return await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId &&
                            matchingCustomerIds.Contains(order.CustomerId) &&
                            !order.PickedUpAtUtc.HasValue)
            .OrderByDescending(order => order.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);
    }

    private async Task<List<Guid>> GetMatchingCustomerIdsByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct)
    {
        var phoneCandidates = Customer.GetCandidateNormalizedPhones(customerPhone);
        if (phoneCandidates.Count == 0) return [];

        return await dbContext.Customers
            .Where(c => c.TenantId == tenantId &&
                        (phoneCandidates.Contains(c.NormalizedPhone) || phoneCandidates.Contains(c.Phone)))
            .Select(c => c.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyCollection<WorkOrder>> ListSurveysAsync(Guid tenantId, int limit = 50, CancellationToken ct = default) =>
        await dbContext.WorkOrders
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .Where(order => order.TenantId == tenantId && order.SurveySentAtUtc.HasValue)
            .OrderByDescending(order => order.SurveySentAtUtc)
            .Take(limit)
            .ToListAsync(ct);

    public async Task<IReadOnlyCollection<WorkOrder>> ListForCommissionReportAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        Guid? operatorId = null,
        CancellationToken ct = default)
    {
        var query = dbContext.WorkOrders
            .AsNoTracking()
            .Include(order => order.Items)
            .Where(order => order.TenantId == tenantId &&
                            (order.AssignedOperatorId.HasValue || order.AssignedSecondaryOperatorId.HasValue) &&
                            ((order.PaidAtUtc.HasValue && order.PaidAtUtc.Value >= startUtc && order.PaidAtUtc.Value <= endUtc) ||
                             (!order.PaidAtUtc.HasValue && order.CreatedAtUtc >= startUtc && order.CreatedAtUtc <= endUtc)));

        if (operatorId.HasValue)
        {
            query = query.Where(order => order.AssignedOperatorId == operatorId.Value || order.AssignedSecondaryOperatorId == operatorId.Value);
        }

        return await query.OrderByDescending(order => order.CreatedAtUtc).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<WorkOrder>> ListForPlatformMetricsAsync(
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        Guid? tenantId = null,
        CancellationToken ct = default)
    {
        var query = dbContext.WorkOrders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(order => order.Items)
            .Where(order => (order.PickedUpAtUtc.HasValue && order.PickedUpAtUtc.Value >= fromUtc && order.PickedUpAtUtc.Value <= toUtc) ||
                            (order.CreatedAtUtc >= fromUtc && order.CreatedAtUtc <= toUtc));

        if (tenantId.HasValue)
        {
            query = query.Where(order => order.TenantId == tenantId.Value);
        }

        return await query.OrderByDescending(order => order.CreatedAtUtc).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<WorkOrder>> GetByCustomerIdAsync(Guid tenantId, Guid customerId, CancellationToken ct = default) =>
        await dbContext.WorkOrders
            .AsNoTracking()
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Where(order => order.TenantId == tenantId && order.CustomerId == customerId)
            .OrderByDescending(order => order.CreatedAtUtc)
            .ToListAsync(ct);

    public Task<WorkOrder?> GetByTrackingTokenAsync(string trackingToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(trackingToken)) return Task.FromResult<WorkOrder?>(null);
        var cleanToken = trackingToken.Trim();
        return dbContext.WorkOrders
            .IgnoreQueryFilters()
            .Include(order => order.Items)
            .Include(order => order.StatusHistory)
            .Include(order => order.PostServicePhotos)
            .FirstOrDefaultAsync(order => order.TrackingToken == cleanToken, ct);
    }

    public async Task AddAsync(WorkOrder workOrder, CancellationToken ct = default) =>
        await dbContext.WorkOrders.AddAsync(workOrder, ct);

    public void Update(WorkOrder workOrder) =>
        dbContext.WorkOrders.Update(workOrder);
}

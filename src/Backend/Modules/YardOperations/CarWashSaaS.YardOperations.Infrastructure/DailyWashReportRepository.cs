using CarWashSaaS.YardOperations.Application;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.YardOperations.Infrastructure;

public sealed class DailyWashReportRepository(YardOperationsDbContext dbContext) : IDailyWashReportRepository
{
    public async Task<IReadOnlyList<DailyWashOrderProjection>> GetOrderProjectionsByPeriodAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default)
    {
        return await dbContext.WorkOrders
            .AsNoTracking()
            .Where(order =>
                order.TenantId == tenantId &&
                order.CreatedAtUtc >= startUtc &&
                order.CreatedAtUtc <= endUtc)
            .Select(order => new DailyWashOrderProjection(
                order.CreatedAtUtc,
                order.Status,
                order.PickedUpAtUtc))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DailyWashDayOrderProjection>> GetDayOrdersAsync(
        Guid tenantId,
        DateTimeOffset dayStartUtc,
        DateTimeOffset dayEndUtc,
        CancellationToken ct = default)
    {
        var rows = await (
            from order in dbContext.WorkOrders.AsNoTracking()
            join vehicle in dbContext.Vehicles.AsNoTracking()
                on new { order.TenantId, VehicleId = order.VehicleId }
                equals new { vehicle.TenantId, VehicleId = vehicle.Id } into vehicleGroup
            from vehicle in vehicleGroup.DefaultIfEmpty()
            join customer in dbContext.Customers.AsNoTracking()
                on new { order.TenantId, CustomerId = order.CustomerId }
                equals new { customer.TenantId, CustomerId = customer.Id } into customerGroup
            from customer in customerGroup.DefaultIfEmpty()
            where order.TenantId == tenantId &&
                  order.CreatedAtUtc >= dayStartUtc &&
                  order.CreatedAtUtc <= dayEndUtc
            orderby order.CreatedAtUtc descending
            select new
            {
                order.Id,
                order.CreatedAtUtc,
                LicensePlate = vehicle != null ? vehicle.Plate : "-",
                VehicleSize = vehicle != null ? vehicle.Size : Domain.VehicleSize.HatchSedan,
                CustomerName = customer != null ? customer.Name : "-",
                ServiceNames = order.Items.Select(item => item.ServiceName).ToList(),
                order.AssignedOperatorName,
                order.AssignedSecondaryOperatorName,
                order.Status,
                order.PickedUpAtUtc
            })
            .ToListAsync(ct);

        return rows
            .Select(row => new DailyWashDayOrderProjection(
                row.Id,
                row.CreatedAtUtc,
                row.LicensePlate,
                row.VehicleSize,
                row.CustomerName,
                row.ServiceNames,
                row.AssignedOperatorName,
                row.AssignedSecondaryOperatorName,
                row.Status,
                row.PickedUpAtUtc))
            .ToList();
    }
}

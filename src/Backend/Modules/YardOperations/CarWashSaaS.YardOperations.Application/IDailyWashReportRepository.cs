using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.YardOperations.Application;

public sealed record DailyWashOrderProjection(
    DateTimeOffset CreatedAtUtc,
    WorkOrderStatus Status,
    DateTimeOffset? PickedUpAtUtc);

public sealed record DailyWashDayOrderProjection(
    Guid WorkOrderId,
    DateTimeOffset CreatedAtUtc,
    string LicensePlate,
    VehicleSize VehicleSize,
    string CustomerName,
    IReadOnlyList<string> ServiceNames,
    string? AssignedOperatorName,
    string? AssignedSecondaryOperatorName,
    WorkOrderStatus Status,
    DateTimeOffset? PickedUpAtUtc);

public interface IDailyWashReportRepository
{
    Task<IReadOnlyList<DailyWashOrderProjection>> GetOrderProjectionsByPeriodAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default);

    Task<IReadOnlyList<DailyWashDayOrderProjection>> GetDayOrdersAsync(
        Guid tenantId,
        DateTimeOffset dayStartUtc,
        DateTimeOffset dayEndUtc,
        CancellationToken ct = default);
}

using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.YardOperations.Application;

public sealed class DailyWashReportApplicationService(IDailyWashReportRepository repository)
{
    public const string InvalidStatusFilterCode = "Reports.InvalidWashStatusFilter";

    public async Task<Result<DailyWashReportDto>> GetDailyReportAsync(
        Guid tenantId,
        DateRangeQuery? query,
        string? statusFilter = null,
        DateOnly? referenceToday = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<DailyWashReportDto>.Failure(new Error(
                "Reports.InvalidTenant",
                "Tenant inválido para consulta do relatório.",
                ErrorType.Unauthorized));
        }

        var normalizedStatus = DailyWashStatusFilter.Normalize(statusFilter);
        if (normalizedStatus is null)
        {
            return Result<DailyWashReportDto>.Failure(new Error(
                InvalidStatusFilterCode,
                "Filtro de status inválido. Utilize 'all', 'completed' ou 'in_progress'.",
                ErrorType.Validation));
        }

        var rangeResult = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday);
        if (!rangeResult.IsSuccess)
        {
            return Result<DailyWashReportDto>.Failure(rangeResult.Error!);
        }

        var currentRange = rangeResult.Value!;
        var previousRange = currentRange.GetPreviousPeriod();

        var currentProjections = await repository.GetOrderProjectionsByPeriodAsync(
            tenantId,
            currentRange.StartUtc,
            currentRange.EndUtc,
            ct);

        var previousProjections = await repository.GetOrderProjectionsByPeriodAsync(
            tenantId,
            previousRange.StartUtc,
            previousRange.EndUtc,
            ct);

        var filteredCurrent = FilterByStatus(currentProjections, normalizedStatus);
        var filteredPreviousCount = FilterByStatus(previousProjections, normalizedStatus).Count;

        var groupedByDate = filteredCurrent
            .GroupBy(order => DateOnly.FromDateTime(order.CreatedAtUtc.ToBrazilTime().DateTime))
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var total = g.Count();
                    var completed = g.Count(o => o.Status == WorkOrderStatus.ReadyForPickup);
                    var pickedUp = g.Count(o => o.PickedUpAtUtc.HasValue);
                    var inProgress = g.Count(o => o.Status != WorkOrderStatus.ReadyForPickup);
                    return new DailyWashRowDto(g.Key, total, completed, pickedUp, inProgress);
                });

        var dailySeries = new List<DailyWashRowDto>(currentRange.TotalDays);
        for (var date = currentRange.StartDate; date <= currentRange.EndDate; date = date.AddDays(1))
        {
            dailySeries.Add(groupedByDate.TryGetValue(date, out var row)
                ? row
                : new DailyWashRowDto(date, 0, 0, 0, 0));
        }

        var totalCurrent = filteredCurrent.Count;
        var activeDaysCount = dailySeries.Count(row => row.TotalCount > 0);
        var averagePerActiveDay = activeDaysCount > 0
            ? Math.Round((decimal)totalCurrent / activeDaysCount, 1, MidpointRounding.AwayFromZero)
            : 0m;

        var completedCount = filteredCurrent.Count(o => o.Status == WorkOrderStatus.ReadyForPickup);
        var pickedUpCount = filteredCurrent.Count(o => o.PickedUpAtUtc.HasValue);
        var inProgressCount = filteredCurrent.Count(o => o.Status != WorkOrderStatus.ReadyForPickup);

        return Result<DailyWashReportDto>.Success(new DailyWashReportDto(
            StartDate: currentRange.StartDate,
            EndDate: currentRange.EndDate,
            PreviousPeriodStartDate: previousRange.StartDate,
            PreviousPeriodEndDate: previousRange.EndDate,
            TotalDays: currentRange.TotalDays,
            Preset: currentRange.Preset,
            StatusFilter: normalizedStatus,
            TotalWashes: MetricComparisonDto.Create(totalCurrent, filteredPreviousCount),
            ActiveDaysCount: activeDaysCount,
            AverageWashesPerActiveDay: averagePerActiveDay,
            CompletedCount: completedCount,
            PickedUpCount: pickedUpCount,
            InProgressCount: inProgressCount,
            DailySeries: dailySeries));
    }

    public async Task<Result<DailyWashDayOrdersDto>> GetDayOrdersAsync(
        Guid tenantId,
        DateOnly date,
        string? statusFilter = null,
        CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<DailyWashDayOrdersDto>.Failure(new Error(
                "Reports.InvalidTenant",
                "Tenant inválido para consulta do relatório.",
                ErrorType.Unauthorized));
        }

        var normalizedStatus = DailyWashStatusFilter.Normalize(statusFilter);
        if (normalizedStatus is null)
        {
            return Result<DailyWashDayOrdersDto>.Failure(new Error(
                InvalidStatusFilterCode,
                "Filtro de status inválido. Utilize 'all', 'completed' ou 'in_progress'.",
                ErrorType.Validation));
        }

        var dayStartUtc = date.StartOfDayUtc();
        var dayEndUtc = date.EndOfDayUtc();

        var dayOrders = await repository.GetDayOrdersAsync(tenantId, dayStartUtc, dayEndUtc, ct);

        var filteredOrders = dayOrders
            .Where(order => MatchesStatusFilter(order.Status, normalizedStatus))
            .OrderByDescending(order => order.CreatedAtUtc)
            .Select(order => new DailyWashOrderItemDto(
                WorkOrderId: order.WorkOrderId,
                CreatedAtUtc: order.CreatedAtUtc,
                CreatedAtBrazil: order.CreatedAtUtc.ToBrazilTime(),
                LicensePlate: order.LicensePlate,
                VehicleSize: order.VehicleSize.ToString(),
                CustomerName: order.CustomerName,
                ServicesSummary: order.ServiceNames.Count == 0
                    ? "-"
                    : string.Join(", ", order.ServiceNames),
                OperatorName: FormatOperatorNames(order.AssignedOperatorName, order.AssignedSecondaryOperatorName),
                Status: order.Status.ToString(),
                PickedUpAtUtc: order.PickedUpAtUtc))
            .ToArray();

        return Result<DailyWashDayOrdersDto>.Success(new DailyWashDayOrdersDto(
            Date: date,
            StatusFilter: normalizedStatus,
            TotalCount: filteredOrders.Length,
            Orders: filteredOrders));
    }

    private static List<DailyWashOrderProjection> FilterByStatus(
        IReadOnlyList<DailyWashOrderProjection> projections,
        string normalizedStatus)
    {
        if (normalizedStatus == DailyWashStatusFilter.All)
        {
            return projections as List<DailyWashOrderProjection> ?? [.. projections];
        }

        return projections
            .Where(order => MatchesStatusFilter(order.Status, normalizedStatus))
            .ToList();
    }

    private static bool MatchesStatusFilter(WorkOrderStatus status, string normalizedStatus) =>
        normalizedStatus switch
        {
            DailyWashStatusFilter.Completed => status == WorkOrderStatus.ReadyForPickup,
            DailyWashStatusFilter.InProgress => status != WorkOrderStatus.ReadyForPickup,
            _ => true
        };

    private static string? FormatOperatorNames(string? primary, string? secondary)
    {
        var hasPrimary = !string.IsNullOrWhiteSpace(primary);
        var hasSecondary = !string.IsNullOrWhiteSpace(secondary);

        if (hasPrimary && hasSecondary)
        {
            return $"{primary!.Trim()} / {secondary!.Trim()}";
        }

        if (hasPrimary)
        {
            return primary!.Trim();
        }

        return hasSecondary ? secondary!.Trim() : null;
    }
}

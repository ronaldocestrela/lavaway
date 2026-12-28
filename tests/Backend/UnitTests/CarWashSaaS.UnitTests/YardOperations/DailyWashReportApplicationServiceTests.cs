using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.UnitTests.YardOperations;

public sealed class DailyWashReportApplicationServiceTests
{
    [Fact]
    public async Task GetDailyReportAsync_Should_Group_By_BrazilTime_Fill_Zero_Days_And_Calculate_Active_Average_And_Delta()
    {
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();
        var repo = new InMemoryDailyWashReportRepository();

        // Período atual: 2026-12-10 a 2026-12-12 (3 dias)
        // Período anterior equivalente: 2026-12-07 a 2026-12-09 (3 dias)

        // Dia 10/12 (BRT): 2 lavagens (1 às 22:30 BRT = 01:30 UTC do dia 11!)
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 11, 1, 30, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, pickedUpAtUtc: new DateTimeOffset(2026, 12, 11, 2, 0, 0, TimeSpan.Zero));
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero), WorkOrderStatus.InWashing, pickedUpAtUtc: null);

        // Dia 11/12 (BRT): 0 lavagens (deve aparecer com 0)

        // Dia 12/12 (BRT): 1 lavagem concluída e ainda não retirada
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, pickedUpAtUtc: null);

        // Outro tenant no mesmo período — não pode entrar
        repo.AddProjection(otherTenantId, new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, pickedUpAtUtc: null);

        // Período anterior (07/12 a 09/12): 2 lavagens
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, pickedUpAtUtc: null);
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 9, 14, 0, 0, TimeSpan.Zero), WorkOrderStatus.Waiting, pickedUpAtUtc: null);

        var service = new DailyWashReportApplicationService(repo);
        var query = new DateRangeQuery(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 12), ReportPeriodPreset.Custom);

        var result = await service.GetDailyReportAsync(tenantId, query);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.Equal(new DateOnly(2026, 12, 10), dto.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 12), dto.EndDate);
        Assert.Equal(new DateOnly(2026, 12, 7), dto.PreviousPeriodStartDate);
        Assert.Equal(new DateOnly(2026, 12, 9), dto.PreviousPeriodEndDate);
        Assert.Equal(3, dto.TotalDays);
        Assert.Equal(DailyWashStatusFilter.All, dto.StatusFilter);

        // 3 vs 2 = +50%
        Assert.Equal(3m, dto.TotalWashes.CurrentValue);
        Assert.Equal(2m, dto.TotalWashes.PreviousValue);
        Assert.Equal(50m, dto.TotalWashes.DeltaPercentage);

        // 2 dias com movimento (10/12 e 12/12) -> média 3 / 2 = 1.5
        Assert.Equal(2, dto.ActiveDaysCount);
        Assert.Equal(1.5m, dto.AverageWashesPerActiveDay);
        Assert.Equal(2, dto.CompletedCount);
        Assert.Equal(1, dto.PickedUpCount);
        Assert.Equal(1, dto.InProgressCount);

        Assert.Equal(3, dto.DailySeries.Count);

        Assert.Equal(new DateOnly(2026, 12, 10), dto.DailySeries[0].Date);
        Assert.Equal(2, dto.DailySeries[0].TotalCount);
        Assert.Equal(1, dto.DailySeries[0].CompletedCount);
        Assert.Equal(1, dto.DailySeries[0].PickedUpCount);
        Assert.Equal(1, dto.DailySeries[0].InProgressCount);

        Assert.Equal(new DateOnly(2026, 12, 11), dto.DailySeries[1].Date);
        Assert.Equal(0, dto.DailySeries[1].TotalCount);
        Assert.Equal(0, dto.DailySeries[1].CompletedCount);
        Assert.Equal(0, dto.DailySeries[1].PickedUpCount);
        Assert.Equal(0, dto.DailySeries[1].InProgressCount);

        Assert.Equal(new DateOnly(2026, 12, 12), dto.DailySeries[2].Date);
        Assert.Equal(1, dto.DailySeries[2].TotalCount);
        Assert.Equal(1, dto.DailySeries[2].CompletedCount);
        Assert.Equal(0, dto.DailySeries[2].PickedUpCount);
        Assert.Equal(0, dto.DailySeries[2].InProgressCount);
    }

    [Fact]
    public async Task GetDailyReportAsync_Should_Apply_Status_Filter_Consistently_Across_Current_And_Previous_Period()
    {
        var tenantId = Guid.NewGuid();
        var repo = new InMemoryDailyWashReportRepository();

        // Atual: 10/12 (2 concluídas, 1 em andamento)
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 10, 13, 0, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, null);
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, null);
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 10, 16, 0, 0, TimeSpan.Zero), WorkOrderStatus.Finishing, null);

        // Anterior: 09/12 (1 concluída, 2 em andamento)
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 9, 13, 0, 0, TimeSpan.Zero), WorkOrderStatus.ReadyForPickup, null);
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero), WorkOrderStatus.Waiting, null);
        repo.AddProjection(tenantId, new DateTimeOffset(2026, 12, 9, 16, 0, 0, TimeSpan.Zero), WorkOrderStatus.QualityControl, null);

        var service = new DailyWashReportApplicationService(repo);
        var query = new DateRangeQuery(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10), ReportPeriodPreset.Custom);

        var completedResult = await service.GetDailyReportAsync(tenantId, query, DailyWashStatusFilter.Completed);
        Assert.True(completedResult.IsSuccess);
        Assert.Equal(2m, completedResult.Value!.TotalWashes.CurrentValue);
        Assert.Equal(1m, completedResult.Value!.TotalWashes.PreviousValue);
        Assert.Equal(100m, completedResult.Value!.TotalWashes.DeltaPercentage);
        Assert.Equal(0, completedResult.Value!.InProgressCount);

        var inProgressResult = await service.GetDailyReportAsync(tenantId, query, DailyWashStatusFilter.InProgress);
        Assert.True(inProgressResult.IsSuccess);
        Assert.Equal(1m, inProgressResult.Value!.TotalWashes.CurrentValue);
        Assert.Equal(2m, inProgressResult.Value!.TotalWashes.PreviousValue);
        Assert.Equal(-50m, inProgressResult.Value!.TotalWashes.DeltaPercentage);
        Assert.Equal(0, inProgressResult.Value!.CompletedCount);
    }

    [Fact]
    public async Task GetDailyReportAsync_Should_Reject_Invalid_Status_And_DateRange_Over_365_Days()
    {
        var tenantId = Guid.NewGuid();
        var service = new DailyWashReportApplicationService(new InMemoryDailyWashReportRepository());

        var invalidStatus = await service.GetDailyReportAsync(
            tenantId,
            new DateRangeQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10), ReportPeriodPreset.Custom),
            statusFilter: "canceled");

        Assert.False(invalidStatus.IsSuccess);
        Assert.Equal(DailyWashReportApplicationService.InvalidStatusFilterCode, invalidStatus.Error!.Code);

        var tooLong = await service.GetDailyReportAsync(
            tenantId,
            new DateRangeQuery(new DateOnly(2025, 1, 1), new DateOnly(2026, 12, 31), ReportPeriodPreset.Custom));

        Assert.False(tooLong.IsSuccess);
        Assert.Equal(ReportDateRangeValidator.DateRangeTooLongCode, tooLong.Error!.Code);
    }

    [Fact]
    public async Task GetDayOrdersAsync_Should_Filter_And_Format_Operators_And_Services()
    {
        var tenantId = Guid.NewGuid();
        var repo = new InMemoryDailyWashReportRepository();
        var targetDate = new DateOnly(2026, 12, 10);

        repo.AddDayOrder(tenantId, new DailyWashDayOrderProjection(
            Guid.NewGuid(),
            new DateTimeOffset(2026, 12, 10, 14, 30, 0, TimeSpan.Zero),
            "ABC1D23",
            VehicleSize.HatchSedan,
            "João Silva",
            ["Lavagem Completa", "Cera"],
            "Carlos",
            "Ana",
            WorkOrderStatus.ReadyForPickup,
            null));

        repo.AddDayOrder(tenantId, new DailyWashDayOrderProjection(
            Guid.NewGuid(),
            new DateTimeOffset(2026, 12, 10, 16, 0, 0, TimeSpan.Zero),
            "XYZ9K88",
            VehicleSize.Suv,
            "Maria Souza",
            ["Lavagem Simples"],
            "Pedro",
            null,
            WorkOrderStatus.InWashing,
            null));

        var service = new DailyWashReportApplicationService(repo);

        var result = await service.GetDayOrdersAsync(tenantId, targetDate, DailyWashStatusFilter.Completed);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Value!.TotalCount);
        var item = Assert.Single(result.Value!.Orders);
        Assert.Equal("ABC1D23", item.LicensePlate);
        Assert.Equal("Lavagem Completa, Cera", item.ServicesSummary);
        Assert.Equal("Carlos / Ana", item.OperatorName);
    }

    private sealed class InMemoryDailyWashReportRepository : IDailyWashReportRepository
    {
        private readonly List<(Guid TenantId, DailyWashOrderProjection Projection)> _projections = [];
        private readonly List<(Guid TenantId, DailyWashDayOrderProjection Order)> _dayOrders = [];

        public void AddProjection(Guid tenantId, DateTimeOffset createdAtUtc, WorkOrderStatus status, DateTimeOffset? pickedUpAtUtc) =>
            _projections.Add((tenantId, new DailyWashOrderProjection(createdAtUtc, status, pickedUpAtUtc)));

        public void AddDayOrder(Guid tenantId, DailyWashDayOrderProjection order) =>
            _dayOrders.Add((tenantId, order));

        public Task<IReadOnlyList<DailyWashOrderProjection>> GetOrderProjectionsByPeriodAsync(
            Guid tenantId,
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            CancellationToken ct = default)
        {
            IReadOnlyList<DailyWashOrderProjection> result = _projections
                .Where(item => item.TenantId == tenantId && item.Projection.CreatedAtUtc >= startUtc && item.Projection.CreatedAtUtc <= endUtc)
                .Select(item => item.Projection)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<DailyWashDayOrderProjection>> GetDayOrdersAsync(
            Guid tenantId,
            DateTimeOffset dayStartUtc,
            DateTimeOffset dayEndUtc,
            CancellationToken ct = default)
        {
            IReadOnlyList<DailyWashDayOrderProjection> result = _dayOrders
                .Where(item => item.TenantId == tenantId && item.Order.CreatedAtUtc >= dayStartUtc && item.Order.CreatedAtUtc <= dayEndUtc)
                .Select(item => item.Order)
                .ToList();
            return Task.FromResult(result);
        }
    }
}

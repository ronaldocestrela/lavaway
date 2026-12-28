using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.UnitTests.YardOperations;

public sealed class CommissionSummaryLookupServiceTests
{
    private readonly Guid _tenantA = Guid.NewGuid();
    private readonly Guid _tenantB = Guid.NewGuid();

    private sealed class FakeWorkOrderRepository : IWorkOrderRepository
    {
        public readonly List<WorkOrder> Orders = [];

        public Task<IReadOnlyCollection<WorkOrder>> ListForCommissionReportAsync(
            Guid tenantId,
            DateTimeOffset startUtc,
            DateTimeOffset endUtc,
            Guid? operatorId = null,
            CancellationToken ct = default)
        {
            var query = Orders.Where(o =>
                o.TenantId == tenantId &&
                (o.AssignedOperatorId.HasValue || o.AssignedSecondaryOperatorId.HasValue) &&
                ((o.PaidAtUtc.HasValue && o.PaidAtUtc.Value >= startUtc && o.PaidAtUtc.Value <= endUtc) ||
                 (!o.PaidAtUtc.HasValue && o.CreatedAtUtc >= startUtc && o.CreatedAtUtc <= endUtc)));

            if (operatorId.HasValue)
            {
                query = query.Where(o => o.AssignedOperatorId == operatorId.Value || o.AssignedSecondaryOperatorId == operatorId.Value);
            }

            return Task.FromResult<IReadOnlyCollection<WorkOrder>>(query.ToList());
        }

        public Task<WorkOrder?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default) => Task.FromResult<WorkOrder?>(null);
        public Task<IReadOnlyCollection<WorkOrder>> ListRecentAsync(Guid tenantId, int limit = 20, CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<WorkOrder>>([]);
        public Task<IReadOnlyCollection<WorkOrder>> ListActiveAsync(Guid tenantId, CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<WorkOrder>>([]);
        public Task<IReadOnlyCollection<WorkOrder>> GetWorkOrdersPendingSurveyAsync(Guid tenantId, DateTimeOffset cutoff, CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<WorkOrder>>([]);
        public Task<WorkOrder?> GetLatestCompletedOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) => Task.FromResult<WorkOrder?>(null);
        public Task<WorkOrder?> GetLatestPendingSurveyOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) => Task.FromResult<WorkOrder?>(null);
        public Task<WorkOrder?> GetActiveOrderByPhoneAsync(Guid tenantId, string customerPhone, CancellationToken ct = default) => Task.FromResult<WorkOrder?>(null);
        public Task<IReadOnlyCollection<WorkOrder>> ListSurveysAsync(Guid tenantId, int limit = 50, CancellationToken ct = default) => Task.FromResult<IReadOnlyCollection<WorkOrder>>([]);
        public Task<IReadOnlyList<WorkOrder>> ListForPlatformMetricsAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, Guid? tenantId = null, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<WorkOrder>>([]);
        public Task<IReadOnlyList<WorkOrder>> GetByCustomerIdAsync(Guid tenantId, Guid customerId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<WorkOrder>>([]);
        public Task<WorkOrder?> GetByTrackingTokenAsync(string trackingToken, CancellationToken ct = default) => Task.FromResult<WorkOrder?>(null);
        public Task AddAsync(WorkOrder workOrder, CancellationToken ct = default) { Orders.Add(workOrder); return Task.CompletedTask; }
        public void Update(WorkOrder workOrder) { }
    }

    private sealed class FakeTeamMemberRepository : ITeamMemberRepository
    {
        public readonly List<TeamMember> Members = [];

        public Task<TeamMember?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default) =>
            Task.FromResult(Members.FirstOrDefault(m => m.TenantId == tenantId && m.Id == id));

        public Task<TeamMember?> GetByEmailAsync(Guid tenantId, string? email, CancellationToken ct = default) =>
            Task.FromResult(Members.FirstOrDefault(m => m.TenantId == tenantId && m.Email == email));

        public Task<TeamMember?> GetByUserIdAsync(Guid tenantId, Guid userId, CancellationToken ct = default) =>
            Task.FromResult(Members.FirstOrDefault(m => m.TenantId == tenantId && m.UserId == userId));

        public Task<IReadOnlyCollection<TeamMember>> ListByTenantAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<TeamMember>>(Members.Where(m => m.TenantId == tenantId).ToList());

        public Task AddAsync(TeamMember teamMember, CancellationToken ct = default) { Members.Add(teamMember); return Task.CompletedTask; }
        public Task UpdateAsync(TeamMember teamMember, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeCommissionRuleRepository : ICommissionRuleRepository
    {
        public readonly List<CommissionRule> Rules = [];

        public Task<CommissionRule?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default) => Task.FromResult<CommissionRule?>(null);
        public Task<CommissionRule?> GetByServiceAndRoleAsync(Guid tenantId, string serviceName, string roleName, CancellationToken ct = default) => Task.FromResult<CommissionRule?>(null);
        public Task<IReadOnlyCollection<CommissionRule>> ListByTenantAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<CommissionRule>>(Rules.Where(r => r.TenantId == tenantId).ToList());
        public Task AddAsync(CommissionRule commissionRule, CancellationToken ct = default) { Rules.Add(commissionRule); return Task.CompletedTask; }
        public Task UpdateAsync(CommissionRule commissionRule, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteAsync(CommissionRule commissionRule, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static WorkOrder CreatePaidOrder(
        Guid tenantId,
        Guid primaryOperatorId,
        Guid? secondaryOperatorId,
        DateTimeOffset paidAtUtc,
        params (string ServiceName, decimal Price)[] services)
    {
        var items = services.Select(s =>
            WorkOrderItem.Create(tenantId, Guid.NewGuid(), s.ServiceName, s.Price, 30, 1).Value!).ToList();

        var order = WorkOrder.Create(tenantId, Guid.NewGuid(), Guid.NewGuid(), items).Value!;
        order.ChangeStatus(
            WorkOrderStatus.InWashing,
            operatorId: primaryOperatorId,
            operatorName: "Operador 1",
            notes: null,
            secondaryOperatorId: secondaryOperatorId,
            secondaryOperatorName: secondaryOperatorId.HasValue ? "Operador 2" : null);

        order.MarkPaymentConfirmed(order.TotalAmount, "Pix", paidAtUtc, "PIX-REF");
        return order;
    }

    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldFail_WhenTenantIdIsEmpty()
    {
        var service = new CommissionSummaryLookupService(
            new FakeWorkOrderRepository(),
            new FakeTeamMemberRepository(),
            new FakeCommissionRuleRepository());

        var result = await service.GetPeriodSummaryAsync(Guid.Empty, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldFail_WhenEndDateIsBeforeStartDate()
    {
        var service = new CommissionSummaryLookupService(
            new FakeWorkOrderRepository(),
            new FakeTeamMemberRepository(),
            new FakeCommissionRuleRepository());

        var result = await service.GetPeriodSummaryAsync(_tenantA, new DateOnly(2026, 12, 15), new DateOnly(2026, 12, 10));

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorType.Validation, result.Error!.Type);
    }

    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldFail_WhenRangeExceeds365Days()
    {
        var service = new CommissionSummaryLookupService(
            new FakeWorkOrderRepository(),
            new FakeTeamMemberRepository(),
            new FakeCommissionRuleRepository());

        var result = await service.GetPeriodSummaryAsync(_tenantA, new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1));

        Assert.False(result.IsSuccess);
        Assert.Equal(ReportDateRangeValidator.DateRangeTooLongCode, result.Error!.Code);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
    }

    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldAggregatePrimaryAndSecondaryOperators_WithinBrazilTimeBounds()
    {
        var workOrderRepo = new FakeWorkOrderRepository();
        var teamRepo = new FakeTeamMemberRepository();
        var ruleRepo = new FakeCommissionRuleRepository();

        var lavador = TeamMember.Create(_tenantA, "Carlos Lavador", "Lavador", "carlos@loja.com").Value!;
        var polidor = TeamMember.Create(_tenantA, "Ana Polidora", "Polidor", "ana@loja.com").Value!;
        teamRepo.Members.AddRange([lavador, polidor]);

        ruleRepo.Rules.Add(CommissionRule.Create(_tenantA, "Lavagem Completa", "Lavador", 10m).Value!);
        ruleRepo.Rules.Add(CommissionRule.Create(_tenantA, "Lavagem Completa", "Polidor", 5m).Value!);
        ruleRepo.Rules.Add(CommissionRule.Create(_tenantA, "Polimento", "Polidor", 20m).Value!);

        // 2026-12-01 23:30 BRT == 2026-12-02 02:30 UTC -> MUST belong to 2026-12-01 in BrazilTime!
        var lateNightDec1Utc = new DateTimeOffset(2026, 12, 2, 2, 30, 0, TimeSpan.Zero);
        workOrderRepo.Orders.Add(CreatePaidOrder(
            _tenantA,
            lavador.Id,
            polidor.Id,
            lateNightDec1Utc,
            ("Lavagem Completa", 100m),
            ("Polimento", 200m)));

        // 2026-12-02 00:15 BRT == 2026-12-02 03:15 UTC -> MUST be excluded from 2026-12-01!
        var earlyDec2Utc = new DateTimeOffset(2026, 12, 2, 3, 15, 0, TimeSpan.Zero);
        workOrderRepo.Orders.Add(CreatePaidOrder(
            _tenantA,
            lavador.Id,
            null,
            earlyDec2Utc,
            ("Lavagem Completa", 500m)));

        var service = new CommissionSummaryLookupService(workOrderRepo, teamRepo, ruleRepo);

        var result = await service.GetPeriodSummaryAsync(_tenantA, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1));

        Assert.True(result.IsSuccess);
        var summary = result.Value!;
        Assert.Equal(new DateOnly(2026, 12, 1), summary.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 1), summary.EndDate);
        // Lavador: 10% of 100 = 10; Polidor: 5% of 100 = 5 + 20% of 200 = 40 => Total = 55.00
        // ServicesCount: 2 items * 2 operators = 4 commission entries (matching CommissionApplicationService)
        Assert.Equal(55m, summary.TotalCommission);
        Assert.Equal(4, summary.ServicesCount);
    }

    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldStrictlyIsolateTenantData()
    {
        var workOrderRepo = new FakeWorkOrderRepository();
        var teamRepo = new FakeTeamMemberRepository();
        var ruleRepo = new FakeCommissionRuleRepository();

        var opA = TeamMember.Create(_tenantA, "Op A", "Lavador", "opa@lojaa.com").Value!;
        var opB = TeamMember.Create(_tenantB, "Op B", "Lavador", "opb@lojab.com").Value!;
        teamRepo.Members.AddRange([opA, opB]);

        ruleRepo.Rules.Add(CommissionRule.Create(_tenantA, "Ducha", "Lavador", 15m).Value!);
        ruleRepo.Rules.Add(CommissionRule.Create(_tenantB, "Ducha", "Lavador", 50m).Value!);

        var noonUtc = new DateTimeOffset(2026, 12, 5, 15, 0, 0, TimeSpan.Zero);
        workOrderRepo.Orders.Add(CreatePaidOrder(_tenantA, opA.Id, null, noonUtc, ("Ducha", 100m)));
        workOrderRepo.Orders.Add(CreatePaidOrder(_tenantB, opB.Id, null, noonUtc, ("Ducha", 400m)));

        var service = new CommissionSummaryLookupService(workOrderRepo, teamRepo, ruleRepo);

        var resA = await service.GetPeriodSummaryAsync(_tenantA, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));
        var resB = await service.GetPeriodSummaryAsync(_tenantB, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));

        Assert.True(resA.IsSuccess);
        Assert.Equal(15m, resA.Value!.TotalCommission);
        Assert.Equal(1, resA.Value.ServicesCount);

        Assert.True(resB.IsSuccess);
        Assert.Equal(200m, resB.Value!.TotalCommission);
        Assert.Equal(1, resB.Value.ServicesCount);
    }

    [Fact]
    public async Task GetPeriodSummaryAsync_ShouldReturnZero_WhenNoOrdersOrNoRulesExist()
    {
        var service = new CommissionSummaryLookupService(
            new FakeWorkOrderRepository(),
            new FakeTeamMemberRepository(),
            new FakeCommissionRuleRepository());

        var result = await service.GetPeriodSummaryAsync(_tenantA, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));

        Assert.True(result.IsSuccess);
        Assert.Equal(0m, result.Value!.TotalCommission);
        Assert.Equal(0, result.Value.ServicesCount);
    }
}

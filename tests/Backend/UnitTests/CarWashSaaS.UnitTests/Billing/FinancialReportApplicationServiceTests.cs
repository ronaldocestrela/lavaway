using CarWashSaaS.Billing.Application;
using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.UnitTests.Billing;

public sealed class FinancialReportApplicationServiceTests
{
    [Fact]
    public async Task GetSummaryAsync_ForAdministrator_Should_Calculate_CashFlow_Comparisons_Commissions_NetResult_Series_And_Divergences()
    {
        var tenantId = Guid.NewGuid();
        var otherTenantId = Guid.NewGuid();

        var repo = new InMemoryFinancialReportRepository();
        // Período atual: 2026-12-10 a 2026-12-12 (3 dias)
        // Período anterior equivalente: 2026-12-07 a 2026-12-09 (3 dias)

        // Transações do período atual (incluindo venda às 22:30 BRT do dia 10 = 01:30 UTC do dia 11!)
        repo.AddTransaction(CashTransaction.CreateIncome(
            tenantId, 200m, PaymentMethodConstants.Pix, "Lavagem Completa",
            occurredAtUtc: new DateTimeOffset(2026, 12, 11, 1, 30, 0, TimeSpan.Zero)).Value!); // 2026-12-10 22:30 BRT
        repo.AddTransaction(CashTransaction.CreateIncome(
            tenantId, 100m, PaymentMethodConstants.Cash, "Lavagem Simples",
            occurredAtUtc: new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero)).Value!); // 2026-12-12 12:00 BRT
        repo.AddTransaction(CashTransaction.CreateSupply(
            tenantId, 50m, "Reforço de troco",
            occurredAtUtc: new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)).Value!); // 2026-12-10 09:00 BRT
        repo.AddTransaction(CashTransaction.CreateBleed(
            tenantId, 40m, "Compra de shampoo",
            occurredAtUtc: new DateTimeOffset(2026, 12, 12, 18, 0, 0, TimeSpan.Zero)).Value!); // 2026-12-12 15:00 BRT

        // Transação de outro tenant no mesmo período — nunca pode entrar no cálculo!
        repo.AddTransaction(CashTransaction.CreateIncome(
            otherTenantId, 9999m, PaymentMethodConstants.Pix, "Outro tenant",
            occurredAtUtc: new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero)).Value!);

        // Transações do período anterior (07/12 a 09/12)
        repo.AddTransaction(CashTransaction.CreateIncome(
            tenantId, 200m, PaymentMethodConstants.CreditCard, "Polimento",
            occurredAtUtc: new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero)).Value!);
        repo.AddTransaction(CashTransaction.CreateBleed(
            tenantId, 20m, "Despesa anterior",
            occurredAtUtc: new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero)).Value!);

        // Fechamentos no período atual (1 sem divergência, 1 com divergência de -15)
        repo.AddClosing(DailyCashClosing.Close(
            tenantId, new DateOnly(2026, 12, 10), Guid.NewGuid(), "Gestor",
            200m, 200m, 0m, 0m, 0m, 50m, 0m, actualCashInDrawer: 50m).Value!); // expected 50, diff 0
        repo.AddClosing(DailyCashClosing.Close(
            tenantId, new DateOnly(2026, 12, 12), Guid.NewGuid(), "Gestor",
            100m, 0m, 100m, 0m, 0m, 0m, 40m, actualCashInDrawer: 45m, notes: "Falta R$ 15").Value!); // expected 60, diff -15

        var commissionLookup = new StubCommissionSummaryLookup(new Dictionary<(Guid, DateOnly, DateOnly), decimal>
        {
            [(tenantId, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 12))] = 60m,
            [(tenantId, new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 9))] = 30m
        });

        var service = new FinancialReportApplicationService(repo, commissionLookup);
        var query = new DateRangeQuery(new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 12), ReportPeriodPreset.Custom);

        var result = await service.GetSummaryAsync(tenantId, query, isManagerialView: true);

        Assert.True(result.IsSuccess);
        var dto = result.Value!;
        Assert.True(dto.IsManagerialView);
        Assert.Equal(new DateOnly(2026, 12, 10), dto.StartDate);
        Assert.Equal(new DateOnly(2026, 12, 12), dto.EndDate);
        Assert.Equal(new DateOnly(2026, 12, 7), dto.PreviousPeriodStartDate);
        Assert.Equal(new DateOnly(2026, 12, 9), dto.PreviousPeriodEndDate);

        // Fluxo de caixa: Income 300 vs 200 (+50%), Supplies 50 vs 0, Bleeds 40 vs 20 (+100%), NetCashFlow 310 vs 180
        Assert.Equal(300m, dto.TotalIncome.CurrentValue);
        Assert.Equal(200m, dto.TotalIncome.PreviousValue);
        Assert.Equal(50m, dto.TotalIncome.DeltaPercentage);

        Assert.Equal(150m, dto.AverageTicket.CurrentValue); // 300 / 2
        Assert.Equal(200m, dto.AverageTicket.PreviousValue); // 200 / 1
        Assert.Equal(-25m, dto.AverageTicket.DeltaPercentage);

        Assert.Equal(2m, dto.IncomeTransactionsCount.CurrentValue);
        Assert.Equal(1m, dto.IncomeTransactionsCount.PreviousValue);
        Assert.Equal(100m, dto.IncomeTransactionsCount.DeltaPercentage);

        Assert.Equal(50m, dto.TotalSupplies.CurrentValue);
        Assert.Equal(40m, dto.TotalBleeds.CurrentValue);
        Assert.Equal(310m, dto.NetCashFlow.CurrentValue); // 300 + 50 - 40
        Assert.Equal(180m, dto.NetCashFlow.PreviousValue); // 200 + 0 - 20

        // Bloco gerencial: Comissões 60 vs 30 (+100%), Resultado Líquido: (300 - 40 - 60 = 200) vs (200 - 20 - 30 = 150)
        Assert.NotNull(dto.TotalCommissions);
        Assert.Equal(60m, dto.TotalCommissions!.CurrentValue);
        Assert.Equal(30m, dto.TotalCommissions.PreviousValue);
        Assert.Equal(100m, dto.TotalCommissions.DeltaPercentage);

        Assert.NotNull(dto.NetOperationalResult);
        Assert.Equal(200m, dto.NetOperationalResult!.CurrentValue);
        Assert.Equal(150m, dto.NetOperationalResult.PreviousValue);
        Assert.Equal(33.33m, dto.NetOperationalResult.DeltaPercentage);
        Assert.False(string.IsNullOrWhiteSpace(dto.CommissionRuleNotice));

        // Série diária contínua (10, 11 e 12/12) respeitando BrazilTime
        Assert.Equal(3, dto.DailySeries.Count);
        Assert.Equal(new DateOnly(2026, 12, 10), dto.DailySeries[0].Date);
        Assert.Equal(200m, dto.DailySeries[0].Income); // venda de 22:30 BRT contabilizada em 10/12!
        Assert.Equal(50m, dto.DailySeries[0].Supplies);
        Assert.Equal(250m, dto.DailySeries[0].NetFlow);

        Assert.Equal(new DateOnly(2026, 12, 11), dto.DailySeries[1].Date);
        Assert.Equal(0m, dto.DailySeries[1].Income); // dia sem movimento preenchido com zero

        Assert.Equal(new DateOnly(2026, 12, 12), dto.DailySeries[2].Date);
        Assert.Equal(100m, dto.DailySeries[2].Income);
        Assert.Equal(40m, dto.DailySeries[2].Bleeds);
        Assert.Equal(60m, dto.DailySeries[2].NetFlow);

        // Mix de pagamento
        Assert.Equal(2, dto.PaymentMethodBreakdown.Count);
        Assert.Equal(PaymentMethodConstants.Pix, dto.PaymentMethodBreakdown[0].PaymentMethod);
        Assert.Equal(200m, dto.PaymentMethodBreakdown[0].Amount);
        Assert.Equal(66.67m, dto.PaymentMethodBreakdown[0].SharePercentage);
        Assert.Equal(PaymentMethodConstants.Cash, dto.PaymentMethodBreakdown[1].PaymentMethod);
        Assert.Equal(100m, dto.PaymentMethodBreakdown[1].Amount);
        Assert.Equal(33.33m, dto.PaymentMethodBreakdown[1].SharePercentage);

        // Divergências de fechamento
        Assert.Equal(2, dto.ClosedDaysCount);
        Assert.Equal(1, dto.DaysWithDivergenceCount);
        Assert.Equal(-15m, dto.TotalDivergenceAmount);
    }

    [Fact]
    public async Task GetSummaryAsync_ForReceptionist_Should_Omit_Managerial_Block_And_Comparisons_And_Enforce_Operational_Window()
    {
        var tenantId = Guid.NewGuid();
        var repo = new InMemoryFinancialReportRepository();
        repo.AddTransaction(CashTransaction.CreateIncome(
            tenantId, 120m, PaymentMethodConstants.Pix, "Lavagem",
            occurredAtUtc: new DateTimeOffset(2026, 12, 15, 15, 0, 0, TimeSpan.Zero)).Value!);

        var commissionLookup = new StubCommissionSummaryLookup(new Dictionary<(Guid, DateOnly, DateOnly), decimal>
        {
            [(tenantId, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20))] = 999m
        });

        var service = new FinancialReportApplicationService(repo, commissionLookup);

        // 1. Janela dentro do limite operacional (20 dias): retorna fluxo sem bloco gerencial nem comparativos
        var validResult = await service.GetSummaryAsync(
            tenantId,
            new DateRangeQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20)),
            isManagerialView: false);

        Assert.True(validResult.IsSuccess);
        var dto = validResult.Value!;
        Assert.False(dto.IsManagerialView);
        Assert.Null(dto.PreviousPeriodStartDate);
        Assert.Null(dto.PreviousPeriodEndDate);
        Assert.Null(dto.TotalCommissions);
        Assert.Null(dto.NetOperationalResult);
        Assert.Null(dto.CommissionRuleNotice);
        Assert.Equal(120m, dto.TotalIncome.CurrentValue);
        Assert.Equal(0m, dto.TotalIncome.PreviousValue);
        Assert.Null(dto.TotalIncome.DeltaPercentage);
        Assert.Equal(0, commissionLookup.CallCount); // Não deve consultar comissões para Receptionist

        // 2. Janela acima de 31 dias para Receptionist: rejeitada com erro de validação
        var tooLongResult = await service.GetSummaryAsync(
            tenantId,
            new DateRangeQuery(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 15)),
            isManagerialView: false);

        Assert.False(tooLongResult.IsSuccess);
        Assert.Equal(ErrorType.Validation, tooLongResult.Error!.Type);
        Assert.Equal("Reports.OperationalWindowExceeded", tooLongResult.Error.Code);
    }

    [Fact]
    public async Task GetClosingsAsync_Should_Filter_OnlyDivergent_When_Requested()
    {
        var tenantId = Guid.NewGuid();
        var repo = new InMemoryFinancialReportRepository();

        repo.AddClosing(DailyCashClosing.Close(
            tenantId, new DateOnly(2026, 12, 10), Guid.NewGuid(), "Gestor",
            100m, 0m, 100m, 0m, 0m, 0m, 0m, actualCashInDrawer: 100m).Value!); // diff 0
        repo.AddClosing(DailyCashClosing.Close(
            tenantId, new DateOnly(2026, 12, 11), Guid.NewGuid(), "Gestor",
            100m, 0m, 100m, 0m, 0m, 0m, 0m, actualCashInDrawer: 90m).Value!); // diff -10

        var service = new FinancialReportApplicationService(repo);
        var query = new DateRangeQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20));

        var allResult = await service.GetClosingsAsync(tenantId, query, onlyDivergent: false, isManagerialView: true);
        var divergentResult = await service.GetClosingsAsync(tenantId, query, onlyDivergent: true, isManagerialView: true);

        Assert.True(allResult.IsSuccess);
        Assert.Equal(2, allResult.Value!.Count);

        Assert.True(divergentResult.IsSuccess);
        Assert.Single(divergentResult.Value!);
        Assert.Equal(new DateOnly(2026, 12, 11), divergentResult.Value[0].ClosingDate);
        Assert.Equal(-10m, divergentResult.Value[0].CashDifference);
    }

    [Fact]
    public async Task GetTransactionsAsync_Should_Paginate_Filter_And_Validate_Filters()
    {
        var tenantId = Guid.NewGuid();
        var repo = new InMemoryFinancialReportRepository();

        repo.AddTransaction(CashTransaction.CreateIncome(
            tenantId, 100m, PaymentMethodConstants.Pix, "Lavagem SUV",
            occurredAtUtc: new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero),
            registeredByUserName: "Carlos").Value!);
        repo.AddTransaction(CashTransaction.CreateIncome(
            tenantId, 80m, PaymentMethodConstants.Cash, "Lavagem Hatch",
            occurredAtUtc: new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero),
            registeredByUserName: "Ana").Value!);
        repo.AddTransaction(CashTransaction.CreateBleed(
            tenantId, 30m, "Sangria café",
            occurredAtUtc: new DateTimeOffset(2026, 12, 12, 15, 0, 0, TimeSpan.Zero),
            registeredByUserName: "Carlos").Value!);

        var service = new FinancialReportApplicationService(repo);
        var query = new DateRangeQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 20));

        var filtered = await service.GetTransactionsAsync(
            tenantId, query, isManagerialView: true,
            type: "Income", paymentMethod: "Pix", search: "SUV", page: 1, pageSize: 10);

        Assert.True(filtered.IsSuccess);
        Assert.Equal(1, filtered.Value!.TotalCount);
        Assert.Equal(1, filtered.Value.TotalPages);
        Assert.Single(filtered.Value.Items);
        Assert.Equal(TimeSpan.FromHours(-3), filtered.Value.Items[0].OccurredAtBrazil.Offset);

        var invalidType = await service.GetTransactionsAsync(tenantId, query, isManagerialView: true, type: "InvalidType");
        Assert.False(invalidType.IsSuccess);
        Assert.Equal(ErrorType.Validation, invalidType.Error!.Type);
        Assert.Equal("Reports.InvalidTransactionType", invalidType.Error.Code);

        var invalidMethod = await service.GetTransactionsAsync(tenantId, query, isManagerialView: true, paymentMethod: "Bitcoin");
        Assert.False(invalidMethod.IsSuccess);
        Assert.Equal(ErrorType.Validation, invalidMethod.Error!.Type);
        Assert.Equal("Reports.InvalidPaymentMethod", invalidMethod.Error.Code);
    }

    [Fact]
    public async Task GetSummaryAsync_Should_Reject_EmptyTenant_InvalidRange_And_Propagate_CommissionLookup_Failure()
    {
        var repo = new InMemoryFinancialReportRepository();
        var failingLookup = new FailingCommissionSummaryLookup(new Error("commission.unavailable", "Falha", ErrorType.Unavailable));
        var service = new FinancialReportApplicationService(repo, failingLookup);

        var emptyTenant = await service.GetSummaryAsync(Guid.Empty, null, isManagerialView: true);
        Assert.False(emptyTenant.IsSuccess);
        Assert.Equal("Reports.TenantRequired", emptyTenant.Error!.Code);

        var invalidRange = await service.GetSummaryAsync(
            Guid.NewGuid(),
            new DateRangeQuery(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 10)),
            isManagerialView: true);
        Assert.False(invalidRange.IsSuccess);
        Assert.Equal(ReportDateRangeValidator.InvalidDateRangeCode, invalidRange.Error!.Code);

        var lookupFailure = await service.GetSummaryAsync(
            Guid.NewGuid(),
            new DateRangeQuery(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10)),
            isManagerialView: true);
        Assert.False(lookupFailure.IsSuccess);
        Assert.Equal("commission.unavailable", lookupFailure.Error!.Code);
    }

    private sealed class InMemoryFinancialReportRepository : IFinancialReportRepository
    {
        private readonly List<CashTransaction> _transactions = [];
        private readonly List<DailyCashClosing> _closings = [];

        public void AddTransaction(CashTransaction tx) => _transactions.Add(tx);
        public void AddClosing(DailyCashClosing closing) => _closings.Add(closing);

        public Task<IReadOnlyList<CashTransaction>> ListTransactionsByPeriodAsync(
            Guid tenantId, DateTimeOffset startUtc, DateTimeOffset endUtc, CancellationToken ct = default)
        {
            IReadOnlyList<CashTransaction> result = _transactions
                .Where(t => t.TenantId == tenantId && t.OccurredAtUtc >= startUtc && t.OccurredAtUtc <= endUtc)
                .OrderByDescending(t => t.OccurredAtUtc)
                .ToList();
            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<DailyCashClosing>> ListClosingsByPeriodAsync(
            Guid tenantId, DateOnly startDate, DateOnly endDate, bool onlyDivergent = false, CancellationToken ct = default)
        {
            var query = _closings
                .Where(c => c.TenantId == tenantId && c.ClosingDate >= startDate && c.ClosingDate <= endDate);
            if (onlyDivergent)
            {
                query = query.Where(c => c.CashDifference.HasValue && c.CashDifference.Value != 0m);
            }

            IReadOnlyList<DailyCashClosing> result = query.OrderByDescending(c => c.ClosingDate).ToList();
            return Task.FromResult(result);
        }

        public Task<(IReadOnlyList<CashTransaction> Items, int TotalCount)> ListTransactionsPagedAsync(
            Guid tenantId, DateTimeOffset startUtc, DateTimeOffset endUtc,
            CashTransactionType? type, string? paymentMethod, string? search,
            int page, int pageSize, CancellationToken ct = default)
        {
            var query = _transactions
                .Where(t => t.TenantId == tenantId && t.OccurredAtUtc >= startUtc && t.OccurredAtUtc <= endUtc);

            if (type.HasValue)
            {
                query = query.Where(t => t.Type == type.Value);
            }

            if (!string.IsNullOrWhiteSpace(paymentMethod))
            {
                query = query.Where(t => t.PaymentMethod.Equals(paymentMethod, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(t =>
                    t.Description.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    (t.RegisteredByUserName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    (t.ExternalReference?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));
            }

            var ordered = query.OrderByDescending(t => t.OccurredAtUtc).ToList();
            IReadOnlyList<CashTransaction> pageItems = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();
            return Task.FromResult((pageItems, ordered.Count));
        }
    }

    private sealed class StubCommissionSummaryLookup(
        IReadOnlyDictionary<(Guid TenantId, DateOnly Start, DateOnly End), decimal> values) : ICommissionSummaryLookup
    {
        public int CallCount { get; private set; }

        public Task<Result<CommissionPeriodSummaryDto>> GetPeriodSummaryAsync(
            Guid tenantId, DateOnly startDate, DateOnly endDate, CancellationToken ct = default)
        {
            CallCount++;
            var amount = values.TryGetValue((tenantId, startDate, endDate), out var found) ? found : 0m;
            return Task.FromResult(Result<CommissionPeriodSummaryDto>.Success(
                new CommissionPeriodSummaryDto(startDate, endDate, amount, 1)));
        }
    }

    private sealed class FailingCommissionSummaryLookup(Error error) : ICommissionSummaryLookup
    {
        public Task<Result<CommissionPeriodSummaryDto>> GetPeriodSummaryAsync(
            Guid tenantId, DateOnly startDate, DateOnly endDate, CancellationToken ct = default) =>
            Task.FromResult(Result<CommissionPeriodSummaryDto>.Failure(error));
    }
}

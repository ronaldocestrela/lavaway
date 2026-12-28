using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Billing.Application;

public sealed class FinancialReportApplicationService(
    IFinancialReportRepository repository,
    ICommissionSummaryLookup? commissionSummaryLookup = null)
{
    public const int ReceptionistMaxWindowDays = 31;
    public const string DefaultCommissionRuleNotice =
        "Comissões calculadas conforme a regra vigente no período selecionado.";

    public async Task<Result<FinancialReportSummaryDto>> GetSummaryAsync(
        Guid tenantId,
        DateRangeQuery? query,
        bool isManagerialView,
        DateOnly? referenceToday = null,
        CancellationToken ct = default)
    {
        var rangeResult = ValidateTenantAndRange(tenantId, query, isManagerialView, referenceToday);
        if (!rangeResult.IsSuccess)
        {
            return Result<FinancialReportSummaryDto>.Failure(rangeResult.Error!);
        }

        var currentRange = rangeResult.Value!;
        var currentTransactions = await repository.ListTransactionsByPeriodAsync(
            tenantId,
            currentRange.StartUtc,
            currentRange.EndUtc,
            ct);
        var currentClosings = await repository.ListClosingsByPeriodAsync(
            tenantId,
            currentRange.StartDate,
            currentRange.EndDate,
            onlyDivergent: false,
            ct);

        var currentTotals = ComputeCashFlowTotals(currentTransactions);
        var dailySeries = BuildDailySeries(currentRange.StartDate, currentRange.EndDate, currentTransactions);
        var paymentBreakdown = BuildPaymentMethodBreakdown(currentTransactions, currentTotals.TotalIncome);

        var closedDaysCount = currentClosings.Count(c => c.Status == DailyCashClosingStatus.Closed);
        var daysWithDivergenceCount = currentClosings.Count(c => c.CashDifference.HasValue && c.CashDifference.Value != 0m);
        var totalDivergenceAmount = currentClosings
            .Where(c => c.CashDifference.HasValue)
            .Sum(c => c.CashDifference!.Value);

        if (!isManagerialView)
        {
            return Result<FinancialReportSummaryDto>.Success(new FinancialReportSummaryDto(
                StartDate: currentRange.StartDate,
                EndDate: currentRange.EndDate,
                PreviousPeriodStartDate: null,
                PreviousPeriodEndDate: null,
                IsManagerialView: false,
                TotalIncome: CreateOperationalOnlyMetric(currentTotals.TotalIncome),
                AverageTicket: CreateOperationalOnlyMetric(currentTotals.AverageTicket),
                IncomeTransactionsCount: CreateOperationalOnlyMetric(currentTotals.IncomeTransactionsCount),
                TotalSupplies: CreateOperationalOnlyMetric(currentTotals.TotalSupplies),
                TotalBleeds: CreateOperationalOnlyMetric(currentTotals.TotalBleeds),
                NetCashFlow: CreateOperationalOnlyMetric(currentTotals.NetCashFlow),
                TotalCommissions: null,
                NetOperationalResult: null,
                CommissionRuleNotice: null,
                DailySeries: dailySeries,
                PaymentMethodBreakdown: paymentBreakdown,
                ClosedDaysCount: closedDaysCount,
                DaysWithDivergenceCount: daysWithDivergenceCount,
                TotalDivergenceAmount: totalDivergenceAmount));
        }

        var previousRange = currentRange.GetPreviousPeriod();
        var previousTransactions = await repository.ListTransactionsByPeriodAsync(
            tenantId,
            previousRange.StartUtc,
            previousRange.EndUtc,
            ct);
        var previousTotals = ComputeCashFlowTotals(previousTransactions);

        var currentCommissionAmount = 0m;
        var previousCommissionAmount = 0m;

        if (commissionSummaryLookup is not null)
        {
            var currentCommissionResult = await commissionSummaryLookup.GetPeriodSummaryAsync(
                tenantId,
                currentRange.StartDate,
                currentRange.EndDate,
                ct);
            if (!currentCommissionResult.IsSuccess)
            {
                return Result<FinancialReportSummaryDto>.Failure(currentCommissionResult.Error!);
            }

            var previousCommissionResult = await commissionSummaryLookup.GetPeriodSummaryAsync(
                tenantId,
                previousRange.StartDate,
                previousRange.EndDate,
                ct);
            if (!previousCommissionResult.IsSuccess)
            {
                return Result<FinancialReportSummaryDto>.Failure(previousCommissionResult.Error!);
            }

            currentCommissionAmount = currentCommissionResult.Value?.TotalCommission ?? 0m;
            previousCommissionAmount = previousCommissionResult.Value?.TotalCommission ?? 0m;
        }

        var currentNetOperationalResult = currentTotals.TotalIncome - currentTotals.TotalBleeds - currentCommissionAmount;
        var previousNetOperationalResult = previousTotals.TotalIncome - previousTotals.TotalBleeds - previousCommissionAmount;

        return Result<FinancialReportSummaryDto>.Success(new FinancialReportSummaryDto(
            StartDate: currentRange.StartDate,
            EndDate: currentRange.EndDate,
            PreviousPeriodStartDate: previousRange.StartDate,
            PreviousPeriodEndDate: previousRange.EndDate,
            IsManagerialView: true,
            TotalIncome: MetricComparisonDto.Create(currentTotals.TotalIncome, previousTotals.TotalIncome),
            AverageTicket: MetricComparisonDto.Create(currentTotals.AverageTicket, previousTotals.AverageTicket),
            IncomeTransactionsCount: MetricComparisonDto.Create(currentTotals.IncomeTransactionsCount, previousTotals.IncomeTransactionsCount),
            TotalSupplies: MetricComparisonDto.Create(currentTotals.TotalSupplies, previousTotals.TotalSupplies),
            TotalBleeds: MetricComparisonDto.Create(currentTotals.TotalBleeds, previousTotals.TotalBleeds),
            NetCashFlow: MetricComparisonDto.Create(currentTotals.NetCashFlow, previousTotals.NetCashFlow),
            TotalCommissions: MetricComparisonDto.Create(currentCommissionAmount, previousCommissionAmount),
            NetOperationalResult: MetricComparisonDto.Create(currentNetOperationalResult, previousNetOperationalResult),
            CommissionRuleNotice: DefaultCommissionRuleNotice,
            DailySeries: dailySeries,
            PaymentMethodBreakdown: paymentBreakdown,
            ClosedDaysCount: closedDaysCount,
            DaysWithDivergenceCount: daysWithDivergenceCount,
            TotalDivergenceAmount: totalDivergenceAmount));
    }

    public async Task<Result<IReadOnlyList<FinancialClosingRowDto>>> GetClosingsAsync(
        Guid tenantId,
        DateRangeQuery? query,
        bool onlyDivergent,
        bool isManagerialView,
        DateOnly? referenceToday = null,
        CancellationToken ct = default)
    {
        var rangeResult = ValidateTenantAndRange(tenantId, query, isManagerialView, referenceToday);
        if (!rangeResult.IsSuccess)
        {
            return Result<IReadOnlyList<FinancialClosingRowDto>>.Failure(rangeResult.Error!);
        }

        var range = rangeResult.Value!;
        var closings = await repository.ListClosingsByPeriodAsync(
            tenantId,
            range.StartDate,
            range.EndDate,
            onlyDivergent,
            ct);

        IReadOnlyList<FinancialClosingRowDto> rows = closings
            .Select(c => new FinancialClosingRowDto(
                Id: c.Id,
                ClosingDate: c.ClosingDate,
                Status: c.Status.ToString(),
                ClosedAtUtc: c.ClosedAtUtc,
                ClosedByUserName: c.ClosedByUserName,
                TotalIncome: c.TotalIncome,
                ExpectedCashInDrawer: c.ExpectedCashInDrawer,
                ActualCashInDrawer: c.ActualCashInDrawer,
                CashDifference: c.CashDifference,
                Notes: c.Notes))
            .ToList();

        return Result<IReadOnlyList<FinancialClosingRowDto>>.Success(rows);
    }

    public async Task<Result<PagedFinancialTransactionsDto>> GetTransactionsAsync(
        Guid tenantId,
        DateRangeQuery? query,
        bool isManagerialView,
        string? type = null,
        string? paymentMethod = null,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        DateOnly? referenceToday = null,
        CancellationToken ct = default)
    {
        var rangeResult = ValidateTenantAndRange(tenantId, query, isManagerialView, referenceToday);
        if (!rangeResult.IsSuccess)
        {
            return Result<PagedFinancialTransactionsDto>.Failure(rangeResult.Error!);
        }

        CashTransactionType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!Enum.TryParse<CashTransactionType>(type.Trim(), ignoreCase: true, out var validType) ||
                !Enum.IsDefined(validType))
            {
                return Result<PagedFinancialTransactionsDto>.Failure(new Error(
                    "Reports.InvalidTransactionType",
                    $"Tipo de movimentação '{type}' inválido. Valores aceitos: Income, Supply, Bleed.",
                    ErrorType.Validation));
            }

            parsedType = validType;
        }

        string? normalizedPaymentMethod = null;
        if (!string.IsNullOrWhiteSpace(paymentMethod))
        {
            var trimmed = paymentMethod.Trim();
            if (!PaymentMethodConstants.IsValid(trimmed))
            {
                return Result<PagedFinancialTransactionsDto>.Failure(new Error(
                    "Reports.InvalidPaymentMethod",
                    $"Forma de pagamento '{paymentMethod}' inválida.",
                    ErrorType.Validation));
            }

            normalizedPaymentMethod = PaymentMethodConstants.All
                .First(m => m.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        }

        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, 100);
        var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();

        var range = rangeResult.Value!;
        var (items, totalCount) = await repository.ListTransactionsPagedAsync(
            tenantId,
            range.StartUtc,
            range.EndUtc,
            parsedType,
            normalizedPaymentMethod,
            normalizedSearch,
            normalizedPage,
            normalizedPageSize,
            ct);

        var rows = items
            .Select(t => new FinancialTransactionRowDto(
                Id: t.Id,
                OccurredAtUtc: t.OccurredAtUtc,
                OccurredAtBrazil: t.OccurredAtUtc.ToBrazilTime(),
                Type: t.Type.ToString(),
                PaymentMethod: t.PaymentMethod,
                Amount: t.Amount,
                Description: t.Description,
                WorkOrderId: t.WorkOrderId,
                RegisteredByUserName: t.RegisteredByUserName,
                ExternalReference: t.ExternalReference))
            .ToList();

        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)normalizedPageSize);

        return Result<PagedFinancialTransactionsDto>.Success(new PagedFinancialTransactionsDto(
            Items: rows,
            Page: normalizedPage,
            PageSize: normalizedPageSize,
            TotalCount: totalCount,
            TotalPages: totalPages));
    }

    public async Task<Result<IReadOnlyList<FinancialTransactionRowDto>>> GetTransactionsForExportAsync(
        Guid tenantId,
        DateRangeQuery? query,
        string? type = null,
        string? paymentMethod = null,
        string? search = null,
        int maxRows = 5000,
        DateOnly? referenceToday = null,
        CancellationToken ct = default)
    {
        var rangeResult = ValidateTenantAndRange(tenantId, query, isManagerialView: true, referenceToday);
        if (!rangeResult.IsSuccess)
        {
            return Result<IReadOnlyList<FinancialTransactionRowDto>>.Failure(rangeResult.Error!);
        }

        CashTransactionType? parsedType = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!Enum.TryParse<CashTransactionType>(type.Trim(), ignoreCase: true, out var validType) ||
                !Enum.IsDefined(validType))
            {
                return Result<IReadOnlyList<FinancialTransactionRowDto>>.Failure(new Error(
                    "Reports.InvalidTransactionType",
                    $"Tipo de movimentação '{type}' inválido. Valores aceitos: Income, Supply, Bleed.",
                    ErrorType.Validation));
            }

            parsedType = validType;
        }

        string? normalizedPaymentMethod = null;
        if (!string.IsNullOrWhiteSpace(paymentMethod))
        {
            var trimmed = paymentMethod.Trim();
            if (!PaymentMethodConstants.IsValid(trimmed))
            {
                return Result<IReadOnlyList<FinancialTransactionRowDto>>.Failure(new Error(
                    "Reports.InvalidPaymentMethod",
                    $"Forma de pagamento '{paymentMethod}' inválida.",
                    ErrorType.Validation));
            }

            normalizedPaymentMethod = PaymentMethodConstants.All
                .First(m => m.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        }

        var normalizedSearch = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var clampedLimit = Math.Clamp(maxRows, 1, 10000);
        var range = rangeResult.Value!;

        var (items, _) = await repository.ListTransactionsPagedAsync(
            tenantId,
            range.StartUtc,
            range.EndUtc,
            parsedType,
            normalizedPaymentMethod,
            normalizedSearch,
            page: 1,
            pageSize: clampedLimit,
            ct);

        IReadOnlyList<FinancialTransactionRowDto> rows = items
            .Select(t => new FinancialTransactionRowDto(
                Id: t.Id,
                OccurredAtUtc: t.OccurredAtUtc,
                OccurredAtBrazil: t.OccurredAtUtc.ToBrazilTime(),
                Type: t.Type.ToString(),
                PaymentMethod: t.PaymentMethod,
                Amount: t.Amount,
                Description: t.Description,
                WorkOrderId: t.WorkOrderId,
                RegisteredByUserName: t.RegisteredByUserName,
                ExternalReference: t.ExternalReference))
            .ToList();

        return Result<IReadOnlyList<FinancialTransactionRowDto>>.Success(rows);
    }

    private static Result<ResolvedDateRange> ValidateTenantAndRange(
        Guid tenantId,
        DateRangeQuery? query,
        bool isManagerialView,
        DateOnly? referenceToday)
    {
        if (tenantId == Guid.Empty)
        {
            return Result<ResolvedDateRange>.Failure(new Error(
                "Reports.TenantRequired",
                "Tenant é obrigatório para consulta de relatórios.",
                ErrorType.Validation));
        }

        var rangeResult = ReportDateRangeValidator.ValidateAndResolve(query, referenceToday);
        if (!rangeResult.IsSuccess)
        {
            return rangeResult;
        }

        var range = rangeResult.Value!;
        if (!isManagerialView && range.TotalDays > ReceptionistMaxWindowDays)
        {
            return Result<ResolvedDateRange>.Failure(new Error(
                "Reports.OperationalWindowExceeded",
                $"O perfil operacional permite consultas de até {ReceptionistMaxWindowDays} dias (solicitado: {range.TotalDays} dias).",
                ErrorType.Validation));
        }

        return rangeResult;
    }

    private static MetricComparisonDto CreateOperationalOnlyMetric(decimal currentValue) =>
        new(currentValue, 0m, null);

    private static CashFlowTotals ComputeCashFlowTotals(IReadOnlyList<CashTransaction> transactions)
    {
        var totalIncome = 0m;
        var incomeCount = 0;
        var totalSupplies = 0m;
        var totalBleeds = 0m;

        foreach (var tx in transactions)
        {
            switch (tx.Type)
            {
                case CashTransactionType.Income:
                    totalIncome += tx.Amount;
                    incomeCount++;
                    break;
                case CashTransactionType.Supply:
                    totalSupplies += tx.Amount;
                    break;
                case CashTransactionType.Bleed:
                    totalBleeds += tx.Amount;
                    break;
            }
        }

        var averageTicket = incomeCount > 0
            ? Math.Round(totalIncome / incomeCount, 2, MidpointRounding.AwayFromZero)
            : 0m;

        var netCashFlow = totalIncome + totalSupplies - totalBleeds;

        return new CashFlowTotals(totalIncome, averageTicket, incomeCount, totalSupplies, totalBleeds, netCashFlow);
    }

    private static IReadOnlyList<FinancialDailySeriesPointDto> BuildDailySeries(
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<CashTransaction> transactions)
    {
        var groupedByDay = transactions
            .GroupBy(t => t.OccurredAtUtc.ToBrazilDateOnly())
            .ToDictionary(
                g => g.Key,
                g => (
                    Income: g.Where(x => x.Type == CashTransactionType.Income).Sum(x => x.Amount),
                    Bleeds: g.Where(x => x.Type == CashTransactionType.Bleed).Sum(x => x.Amount),
                    Supplies: g.Where(x => x.Type == CashTransactionType.Supply).Sum(x => x.Amount)
                ));

        var totalDays = endDate.DayNumber - startDate.DayNumber + 1;
        var points = new List<FinancialDailySeriesPointDto>(totalDays);

        for (var i = 0; i < totalDays; i++)
        {
            var date = startDate.AddDays(i);
            if (groupedByDay.TryGetValue(date, out var dayTotals))
            {
                points.Add(new FinancialDailySeriesPointDto(
                    Date: date,
                    Income: dayTotals.Income,
                    Bleeds: dayTotals.Bleeds,
                    Supplies: dayTotals.Supplies,
                    NetFlow: dayTotals.Income + dayTotals.Supplies - dayTotals.Bleeds));
            }
            else
            {
                points.Add(new FinancialDailySeriesPointDto(date, 0m, 0m, 0m, 0m));
            }
        }

        return points;
    }

    private static IReadOnlyList<PaymentMethodBreakdownDto> BuildPaymentMethodBreakdown(
        IReadOnlyList<CashTransaction> transactions,
        decimal totalIncome)
    {
        return transactions
            .Where(t => t.Type == CashTransactionType.Income)
            .GroupBy(t => t.PaymentMethod, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var method = g.First().PaymentMethod;
                var amount = g.Sum(x => x.Amount);
                var share = totalIncome > 0m
                    ? Math.Round((amount / totalIncome) * 100m, 2, MidpointRounding.AwayFromZero)
                    : 0m;

                return new PaymentMethodBreakdownDto(
                    PaymentMethod: method,
                    DisplayName: PaymentMethodConstants.ToDisplayName(method),
                    Amount: amount,
                    Count: g.Count(),
                    SharePercentage: share);
            })
            .OrderByDescending(x => x.Amount)
            .ThenBy(x => x.PaymentMethod, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private sealed record CashFlowTotals(
        decimal TotalIncome,
        decimal AverageTicket,
        int IncomeTransactionsCount,
        decimal TotalSupplies,
        decimal TotalBleeds,
        decimal NetCashFlow);
}

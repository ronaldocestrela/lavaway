using CarWashSaaS.Billing.Domain;

namespace CarWashSaaS.Billing.Application;

public interface IFinancialReportRepository
{
    Task<IReadOnlyList<CashTransaction>> ListTransactionsByPeriodAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default);

    Task<IReadOnlyList<DailyCashClosing>> ListClosingsByPeriodAsync(
        Guid tenantId,
        DateOnly startDate,
        DateOnly endDate,
        bool onlyDivergent = false,
        CancellationToken ct = default);

    Task<(IReadOnlyList<CashTransaction> Items, int TotalCount)> ListTransactionsPagedAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CashTransactionType? type,
        string? paymentMethod,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default);
}

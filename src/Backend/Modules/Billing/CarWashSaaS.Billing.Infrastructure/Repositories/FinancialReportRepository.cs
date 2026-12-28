using CarWashSaaS.Billing.Application;
using CarWashSaaS.Billing.Domain;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.Billing.Infrastructure.Repositories;

public sealed class FinancialReportRepository(BillingDbContext dbContext) : IFinancialReportRepository
{
    public async Task<IReadOnlyList<CashTransaction>> ListTransactionsByPeriodAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CancellationToken ct = default)
    {
        return await dbContext.CashTransactions
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.OccurredAtUtc >= startUtc && t.OccurredAtUtc <= endUtc)
            .OrderByDescending(t => t.OccurredAtUtc)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DailyCashClosing>> ListClosingsByPeriodAsync(
        Guid tenantId,
        DateOnly startDate,
        DateOnly endDate,
        bool onlyDivergent = false,
        CancellationToken ct = default)
    {
        var query = dbContext.DailyCashClosings
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId && c.ClosingDate >= startDate && c.ClosingDate <= endDate);

        if (onlyDivergent)
        {
            query = query.Where(c => c.CashDifference.HasValue && c.CashDifference.Value != 0m);
        }

        return await query
            .OrderByDescending(c => c.ClosingDate)
            .ToListAsync(ct);
    }

    public async Task<(IReadOnlyList<CashTransaction> Items, int TotalCount)> ListTransactionsPagedAsync(
        Guid tenantId,
        DateTimeOffset startUtc,
        DateTimeOffset endUtc,
        CashTransactionType? type,
        string? paymentMethod,
        string? search,
        int page,
        int pageSize,
        CancellationToken ct = default)
    {
        var query = dbContext.CashTransactions
            .AsNoTracking()
            .Where(t => t.TenantId == tenantId && t.OccurredAtUtc >= startUtc && t.OccurredAtUtc <= endUtc);

        if (type.HasValue)
        {
            query = query.Where(t => t.Type == type.Value);
        }

        if (!string.IsNullOrWhiteSpace(paymentMethod))
        {
            query = query.Where(t => t.PaymentMethod == paymentMethod);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(t =>
                t.Description.Contains(term) ||
                (t.RegisteredByUserName != null && t.RegisteredByUserName.Contains(term)) ||
                (t.ExternalReference != null && t.ExternalReference.Contains(term)));
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(t => t.OccurredAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, totalCount);
    }
}

namespace CarWashSaaS.Shared.Contracts;

/// <summary>
/// Resumo financeiro e de fluxo de caixa consolidado para o período selecionado.
/// </summary>
public sealed record FinancialReportSummaryDto(
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? PreviousPeriodStartDate,
    DateOnly? PreviousPeriodEndDate,
    bool IsManagerialView,
    MetricComparisonDto TotalIncome,
    MetricComparisonDto AverageTicket,
    MetricComparisonDto IncomeTransactionsCount,
    MetricComparisonDto TotalSupplies,
    MetricComparisonDto TotalBleeds,
    MetricComparisonDto NetCashFlow,
    MetricComparisonDto? TotalCommissions,
    MetricComparisonDto? NetOperationalResult,
    string? CommissionRuleNotice,
    IReadOnlyList<FinancialDailySeriesPointDto> DailySeries,
    IReadOnlyList<PaymentMethodBreakdownDto> PaymentMethodBreakdown,
    int ClosedDaysCount,
    int DaysWithDivergenceCount,
    decimal TotalDivergenceAmount);

/// <summary>
/// Ponto diário da série temporal do fluxo de caixa (data comercial em <see cref="BrazilTime"/>).
/// </summary>
public sealed record FinancialDailySeriesPointDto(
    DateOnly Date,
    decimal Income,
    decimal Bleeds,
    decimal Supplies,
    decimal NetFlow);

/// <summary>
/// Distribuição de entradas por forma de pagamento no período.
/// </summary>
public sealed record PaymentMethodBreakdownDto(
    string PaymentMethod,
    string DisplayName,
    decimal Amount,
    int Count,
    decimal SharePercentage);

/// <summary>
/// Linha da tabela de fechamentos diários de caixa.
/// </summary>
public sealed record FinancialClosingRowDto(
    Guid Id,
    DateOnly ClosingDate,
    string Status,
    DateTimeOffset ClosedAtUtc,
    string ClosedByUserName,
    decimal TotalIncome,
    decimal ExpectedCashInDrawer,
    decimal? ActualCashInDrawer,
    decimal? CashDifference,
    string? Notes);

/// <summary>
/// Linha do extrato detalhado de movimentações financeiras.
/// </summary>
public sealed record FinancialTransactionRowDto(
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset OccurredAtBrazil,
    string Type,
    string PaymentMethod,
    decimal Amount,
    string Description,
    Guid? WorkOrderId,
    string? RegisteredByUserName,
    string? ExternalReference);

/// <summary>
/// Resultado paginado do extrato de movimentações financeiras.
/// </summary>
public sealed record PagedFinancialTransactionsDto(
    IReadOnlyList<FinancialTransactionRowDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

/// <summary>
/// Agregado enxuto de comissões do período fornecido pelo módulo YardOperations ao módulo Billing.
/// </summary>
public sealed record CommissionPeriodSummaryDto(
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalCommission,
    int ServicesCount);

/// <summary>
/// Contrato de leitura cross-module para obtenção do total de comissões de um tenant em um período comercial (<see cref="BrazilTime"/>).
/// </summary>
public interface ICommissionSummaryLookup
{
    Task<Result<CommissionPeriodSummaryDto>> GetPeriodSummaryAsync(
        Guid tenantId,
        DateOnly startDate,
        DateOnly endDate,
        CancellationToken ct = default);
}

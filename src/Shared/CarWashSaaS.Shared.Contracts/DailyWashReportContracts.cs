namespace CarWashSaaS.Shared.Contracts;

/// <summary>
/// Valores suportados para o filtro de status no relatório quantitativo de lavagens por dia.
/// </summary>
public static class DailyWashStatusFilter
{
    public const string All = "all";
    public const string Completed = "completed";
    public const string InProgress = "in_progress";

    public static string ToDisplayName(string? statusFilter) => Normalize(statusFilter) switch
    {
        Completed => "Concluídas",
        InProgress => "Em Andamento",
        _ => "Todas"
    };

    public static string? Normalize(string? statusFilter)
    {
        if (string.IsNullOrWhiteSpace(statusFilter))
        {
            return All;
        }

        return statusFilter.Trim().ToLowerInvariant() switch
        {
            All => All,
            Completed => Completed,
            InProgress => InProgress,
            _ => null
        };
    }
}

/// <summary>
/// Relatório quantitativo consolidado de lavagens por dia no período selecionado (fuso comercial <see cref="BrazilTime"/>).
/// </summary>
public sealed record DailyWashReportDto(
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly PreviousPeriodStartDate,
    DateOnly PreviousPeriodEndDate,
    int TotalDays,
    ReportPeriodPreset Preset,
    string StatusFilter,
    MetricComparisonDto TotalWashes,
    int ActiveDaysCount,
    decimal AverageWashesPerActiveDay,
    int CompletedCount,
    int PickedUpCount,
    int InProgressCount,
    IReadOnlyList<DailyWashRowDto> DailySeries);

/// <summary>
/// Quantitativo consolidado de lavagens para uma data comercial específica (<see cref="BrazilTime"/>).
/// </summary>
public sealed record DailyWashRowDto(
    DateOnly Date,
    int TotalCount,
    int CompletedCount,
    int PickedUpCount,
    int InProgressCount);

/// <summary>
/// Detalhamento enxuto de uma Ordem de Serviço retornada no drill-down de um dia específico.
/// </summary>
public sealed record DailyWashOrderItemDto(
    Guid WorkOrderId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset CreatedAtBrazil,
    string LicensePlate,
    string VehicleSize,
    string CustomerName,
    string ServicesSummary,
    string? OperatorName,
    string Status,
    DateTimeOffset? PickedUpAtUtc);

/// <summary>
/// Lista de Ordens de Serviço contabilizadas em uma data específica do relatório de lavagens.
/// </summary>
public sealed record DailyWashDayOrdersDto(
    DateOnly Date,
    string StatusFilter,
    int TotalCount,
    IReadOnlyList<DailyWashOrderItemDto> Orders);

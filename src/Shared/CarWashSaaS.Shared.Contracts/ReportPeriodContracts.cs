namespace CarWashSaaS.Shared.Contracts;

/// <summary>
/// Atalhos rápidos de período comercial para a suíte de relatórios (baseados em <see cref="BrazilTime"/>).
/// </summary>
public enum ReportPeriodPreset
{
    Today,
    Last7Days,
    Last30Days,
    CurrentMonth,
    PreviousMonth,
    Custom
}

/// <summary>
/// Parâmetros de filtro de período recebidos nos endpoints e componentes de relatórios.
/// </summary>
public sealed record DateRangeQuery(
    DateOnly? StartDate = null,
    DateOnly? EndDate = null,
    ReportPeriodPreset? Preset = null);

/// <summary>
/// Intervalo de datas validado e resolvido no fuso comercial do Brasil (<see cref="BrazilTime"/>),
/// com limites equivalentes em UTC para consultas no banco de dados.
/// </summary>
public sealed record ResolvedDateRange(
    DateOnly StartDate,
    DateOnly EndDate,
    DateTimeOffset StartUtc,
    DateTimeOffset EndUtc,
    int TotalDays,
    ReportPeriodPreset Preset)
{
    /// <summary>
    /// Retorna o período anterior equivalente com a mesma quantidade de dias imediatamente anterior a <see cref="StartDate"/>.
    /// </summary>
    public ResolvedDateRange GetPreviousPeriod()
    {
        var previousEndDate = StartDate.AddDays(-1);
        var previousStartDate = previousEndDate.AddDays(-(TotalDays - 1));

        return new ResolvedDateRange(
            StartDate: previousStartDate,
            EndDate: previousEndDate,
            StartUtc: previousStartDate.StartOfDayUtc(),
            EndUtc: previousEndDate.EndOfDayUtc(),
            TotalDays: TotalDays,
            Preset: ReportPeriodPreset.Custom);
    }
}

/// <summary>
/// Representa um indicador gerencial comparando o valor do período atual com o período anterior equivalente.
/// </summary>
public sealed record MetricComparisonDto(
    decimal CurrentValue,
    decimal PreviousValue,
    decimal? DeltaPercentage)
{
    /// <summary>
    /// Cria o comparativo calculando a variação percentual arredondada para 2 casas decimais.
    /// Retorna <c>null</c> em <see cref="DeltaPercentage"/> quando <paramref name="previousValue"/> é zero e <paramref name="currentValue"/> é diferente de zero.
    /// </summary>
    public static MetricComparisonDto Create(decimal currentValue, decimal previousValue)
    {
        decimal? deltaPercentage;
        if (previousValue == 0m)
        {
            deltaPercentage = currentValue == 0m ? 0m : null;
        }
        else
        {
            var rawDelta = ((currentValue - previousValue) / Math.Abs(previousValue)) * 100m;
            deltaPercentage = Math.Round(rawDelta, 2, MidpointRounding.AwayFromZero);
        }

        return new MetricComparisonDto(currentValue, previousValue, deltaPercentage);
    }
}

/// <summary>
/// Validador central de intervalos de datas para relatórios (padrão mês atual em <see cref="BrazilTime"/> e limite máximo de 365 dias).
/// </summary>
public static class ReportDateRangeValidator
{
    public const int MaxRangeDays = 365;

    public const string InvalidDateRangeCode = "Reports.InvalidDateRange";
    public const string DateRangeTooLongCode = "Reports.DateRangeTooLong";
    public const string InvalidPresetCode = "Reports.InvalidPreset";

    public static Result<ResolvedDateRange> ValidateAndResolve(
        DateOnly? startDate,
        DateOnly? endDate,
        ReportPeriodPreset? preset = null,
        DateOnly? referenceToday = null) =>
        ValidateAndResolve(new DateRangeQuery(startDate, endDate, preset), referenceToday);

    public static Result<ResolvedDateRange> ValidateAndResolve(
        DateRangeQuery? query,
        DateOnly? referenceToday = null)
    {
        var today = referenceToday ?? BrazilTime.Today;
        var firstDayOfCurrentMonth = new DateOnly(today.Year, today.Month, 1);

        DateOnly resolvedStart;
        DateOnly resolvedEnd;
        ReportPeriodPreset resolvedPreset;

        if (query is null || (query.StartDate is null && query.EndDate is null && query.Preset is null))
        {
            resolvedStart = firstDayOfCurrentMonth;
            resolvedEnd = today;
            resolvedPreset = ReportPeriodPreset.CurrentMonth;
        }
        else if (query.Preset is not null && query.Preset.Value != ReportPeriodPreset.Custom)
        {
            if (!Enum.IsDefined(query.Preset.Value))
            {
                return Result<ResolvedDateRange>.Failure(new Error(
                    InvalidPresetCode,
                    "O preset de período informado é inválido.",
                    ErrorType.Validation));
            }

            (resolvedStart, resolvedEnd) = ReportPeriodHelper.ResolvePreset(query.Preset.Value, today);
            resolvedPreset = query.Preset.Value;
        }
        else
        {
            resolvedStart = query.StartDate ?? firstDayOfCurrentMonth;
            resolvedEnd = query.EndDate ?? today;
            resolvedPreset = ReportPeriodPreset.Custom;
        }

        if (resolvedStart > resolvedEnd)
        {
            return Result<ResolvedDateRange>.Failure(new Error(
                InvalidDateRangeCode,
                "A data inicial não pode ser maior que a data final.",
                ErrorType.Validation));
        }

        var totalDays = resolvedEnd.DayNumber - resolvedStart.DayNumber + 1;
        if (totalDays > MaxRangeDays)
        {
            return Result<ResolvedDateRange>.Failure(new Error(
                DateRangeTooLongCode,
                $"O intervalo máximo permitido para consulta é de {MaxRangeDays} dias (solicitado: {totalDays} dias).",
                ErrorType.Validation));
        }

        return Result<ResolvedDateRange>.Success(new ResolvedDateRange(
            StartDate: resolvedStart,
            EndDate: resolvedEnd,
            StartUtc: resolvedStart.StartOfDayUtc(),
            EndUtc: resolvedEnd.EndOfDayUtc(),
            TotalDays: totalDays,
            Preset: resolvedPreset));
    }
}

/// <summary>
/// Helpers de cálculo de presets e período anterior equivalente baseados em <see cref="BrazilTime"/>.
/// </summary>
public static class ReportPeriodHelper
{
    public static (DateOnly StartDate, DateOnly EndDate) ResolvePreset(
        ReportPeriodPreset preset,
        DateOnly? referenceToday = null)
    {
        var today = referenceToday ?? BrazilTime.Today;
        var firstDayOfCurrentMonth = new DateOnly(today.Year, today.Month, 1);

        return preset switch
        {
            ReportPeriodPreset.Today => (today, today),
            ReportPeriodPreset.Last7Days => (today.AddDays(-6), today),
            ReportPeriodPreset.Last30Days => (today.AddDays(-29), today),
            ReportPeriodPreset.CurrentMonth => (firstDayOfCurrentMonth, today),
            ReportPeriodPreset.PreviousMonth => ResolvePreviousMonth(firstDayOfCurrentMonth),
            _ => (firstDayOfCurrentMonth, today)
        };
    }

    public static ResolvedDateRange CalculatePreviousPeriod(ResolvedDateRange currentRange) =>
        currentRange.GetPreviousPeriod();

    public static Result<ResolvedDateRange> CalculatePreviousPeriod(DateOnly startDate, DateOnly endDate)
    {
        if (startDate > endDate)
        {
            return Result<ResolvedDateRange>.Failure(new Error(
                ReportDateRangeValidator.InvalidDateRangeCode,
                "A data inicial não pode ser maior que a data final.",
                ErrorType.Validation));
        }

        var totalDays = endDate.DayNumber - startDate.DayNumber + 1;
        var previousEndDate = startDate.AddDays(-1);
        var previousStartDate = previousEndDate.AddDays(-(totalDays - 1));

        return Result<ResolvedDateRange>.Success(new ResolvedDateRange(
            StartDate: previousStartDate,
            EndDate: previousEndDate,
            StartUtc: previousStartDate.StartOfDayUtc(),
            EndUtc: previousEndDate.EndOfDayUtc(),
            TotalDays: totalDays,
            Preset: ReportPeriodPreset.Custom));
    }

    private static (DateOnly StartDate, DateOnly EndDate) ResolvePreviousMonth(DateOnly firstDayOfCurrentMonth)
    {
        var lastDayOfPreviousMonth = firstDayOfCurrentMonth.AddDays(-1);
        var firstDayOfPreviousMonth = new DateOnly(lastDayOfPreviousMonth.Year, lastDayOfPreviousMonth.Month, 1);
        return (firstDayOfPreviousMonth, lastDayOfPreviousMonth);
    }
}

using System.Globalization;
using Microsoft.JSInterop;

namespace CarWashSaaS.Client.Components.Reports;

/// <summary>
/// Atalhos rápidos de período suportados pelos filtros de relatório.
/// Alinhado semanticamente ao contrato compartilhado <c>ReportPeriodPreset</c>.
/// </summary>
public enum ReportFilterPreset
{
    Today,
    Last7Days,
    Last30Days,
    CurrentMonth,
    PreviousMonth,
    Custom
}

/// <summary>
/// Seleção validada emitida por <see cref="ReportPeriodFilter"/>.
/// </summary>
public sealed record ReportPeriodSelection(
    DateOnly StartDate,
    DateOnly EndDate,
    ReportFilterPreset Preset)
{
    public int TotalDays => EndDate.DayNumber - StartDate.DayNumber + 1;
}

/// <summary>
/// Formatos suportados para exibição de valores numéricos em pt-BR.
/// </summary>
public enum ReportKpiFormat
{
    Text,
    Currency,
    Number,
    Integer,
    Percentage
}

/// <summary>
/// Ponto de dados para séries temporais diárias em <see cref="ReportTimeSeriesChart"/>.
/// </summary>
public sealed record ReportTimeSeriesPoint(
    string Label,
    decimal PrimaryValue,
    decimal? SecondaryValue = null,
    string? Tooltip = null);

/// <summary>
/// Modo visual do gráfico de evolução temporal.
/// </summary>
public enum ReportTimeSeriesMode
{
    Bar,
    Line
}

/// <summary>
/// Item de distribuição proporcional (ex.: formas de pagamento) para <see cref="ReportDistributionChart"/>.
/// </summary>
public sealed record ReportDistributionItem(
    string Label,
    decimal Value,
    decimal? Percentage = null,
    int? Count = null,
    string? Color = null);

/// <summary>
/// Modo visual do gráfico de distribuição.
/// </summary>
public enum ReportDistributionMode
{
    HorizontalBars,
    Donut
}

/// <summary>
/// Utilitários centralizados de formatação em pt-BR e download de arquivos para relatórios.
/// </summary>
public static class ReportFormatting
{
    public static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static string FormatValue(decimal value, ReportKpiFormat format) => format switch
    {
        ReportKpiFormat.Currency => value.ToString("C2", PtBr),
        ReportKpiFormat.Integer => Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString("N0", PtBr),
        ReportKpiFormat.Percentage => $"{value.ToString("N1", PtBr)}%",
        ReportKpiFormat.Number => value.ToString("N2", PtBr),
        _ => value.ToString("N2", PtBr)
    };

    public static string FormatCompactAxis(decimal value, ReportKpiFormat format)
    {
        var abs = Math.Abs(value);
        var sign = value < 0 ? "-" : string.Empty;
        var prefix = format == ReportKpiFormat.Currency ? "R$ " : string.Empty;
        var suffix = format == ReportKpiFormat.Percentage ? "%" : string.Empty;

        if (abs >= 1_000_000m)
        {
            return $"{sign}{prefix}{(abs / 1_000_000m).ToString("0.#", PtBr)}M{suffix}";
        }

        if (abs >= 1_000m)
        {
            return $"{sign}{prefix}{(abs / 1_000m).ToString("0.#", PtBr)}k{suffix}";
        }

        return format switch
        {
            ReportKpiFormat.Currency => $"{sign}R$ {abs.ToString("0", PtBr)}",
            ReportKpiFormat.Integer => $"{sign}{abs.ToString("0", PtBr)}",
            ReportKpiFormat.Percentage => $"{sign}{abs.ToString("0.#", PtBr)}%",
            _ => $"{sign}{abs.ToString("0.#", PtBr)}"
        };
    }

    public static string FormatDelta(decimal deltaPercentage)
    {
        var rounded = Math.Round(deltaPercentage, 1, MidpointRounding.AwayFromZero);
        if (rounded > 0m)
        {
            return $"+{rounded.ToString("N1", PtBr)}%";
        }

        if (rounded < 0m)
        {
            return $"{rounded.ToString("N1", PtBr)}%";
        }

        return $"0,0%";
    }

    public static string FormatDate(DateOnly date) => date.ToString("dd/MM/yyyy", PtBr);

    public static (DateOnly StartDate, DateOnly EndDate) ResolvePresetRange(
        ReportFilterPreset preset,
        DateOnly referenceToday)
    {
        return preset switch
        {
            ReportFilterPreset.Today => (referenceToday, referenceToday),
            ReportFilterPreset.Last7Days => (referenceToday.AddDays(-6), referenceToday),
            ReportFilterPreset.Last30Days => (referenceToday.AddDays(-29), referenceToday),
            ReportFilterPreset.CurrentMonth => (new DateOnly(referenceToday.Year, referenceToday.Month, 1), referenceToday),
            ReportFilterPreset.PreviousMonth => ResolvePreviousMonth(referenceToday),
            _ => (new DateOnly(referenceToday.Year, referenceToday.Month, 1), referenceToday)
        };
    }

    private static (DateOnly StartDate, DateOnly EndDate) ResolvePreviousMonth(DateOnly referenceToday)
    {
        var firstOfCurrentMonth = new DateOnly(referenceToday.Year, referenceToday.Month, 1);
        var firstOfPreviousMonth = firstOfCurrentMonth.AddMonths(-1);
        var lastOfPreviousMonth = firstOfCurrentMonth.AddDays(-1);
        return (firstOfPreviousMonth, lastOfPreviousMonth);
    }

    public static async ValueTask TriggerBase64DownloadAsync(
        IJSRuntime jsRuntime,
        string filename,
        string contentType,
        byte[] content,
        CancellationToken cancellationToken = default)
    {
        var base64 = Convert.ToBase64String(content);
        await jsRuntime.InvokeVoidAsync("downloadFileFromBase64", cancellationToken, filename, contentType, base64);
    }
}

using System.Globalization;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

public static class DailyWashReportCsvGenerator
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static byte[] Generate(
        DailyWashReportDto report,
        StoreProfileDto? storeProfile = null,
        DateTimeOffset? generatedAtUtc = null)
    {
        var csv = new ReportCsvBuilder();
        var emittedAt = generatedAtUtc ?? DateTimeOffset.UtcNow;
        var storeName = storeProfile?.TradeName ?? "Lava Aê - Estabelecimento";

        csv.AddSectionTitle($"Relatório Quantitativo de Lavagens por Dia - {storeName}");
        csv.AddRow("Período", $"{ReportCsvBuilder.FormatDate(report.StartDate)} a {ReportCsvBuilder.FormatDate(report.EndDate)}");
        csv.AddRow("Filtro de Status", DailyWashStatusFilter.ToDisplayName(report.StatusFilter));
        csv.AddRow("Emitido em (BRT)", ReportCsvBuilder.FormatDateTimeBrazil(emittedAt));
        csv.AddBlankLine();

        // 1. Resumo quantitativo
        csv.AddSectionTitle("RESUMO QUANTITATIVO DO PERÍODO");
        csv.AddHeader("Indicador", "Período Atual", "Período Anterior", "Variação (%)");
        csv.AddRow(
            "Total de Lavagens",
            ReportCsvBuilder.FormatDecimal(report.TotalWashes.CurrentValue, decimals: 0),
            ReportCsvBuilder.FormatDecimal(report.TotalWashes.PreviousValue, decimals: 0),
            ReportCsvBuilder.FormatPercentage(report.TotalWashes.DeltaPercentage));
        csv.AddRow(
            "Média por Dia Ativo",
            ReportCsvBuilder.FormatDecimal(report.AverageWashesPerActiveDay, decimals: 1),
            "-",
            "-");
        csv.AddRow(
            "Dias com Movimento",
            $"{report.ActiveDaysCount} de {report.TotalDays}",
            "-",
            "-");
        csv.AddRow("Concluídas (Pronto para Retirada)", report.CompletedCount.ToString(PtBr), "-", "-");
        csv.AddRow("Retiradas", report.PickedUpCount.ToString(PtBr), "-", "-");
        csv.AddRow("Em Andamento", report.InProgressCount.ToString(PtBr), "-", "-");
        csv.AddBlankLine();

        // 2. Consolidado dia a dia (mais recente primeiro)
        csv.AddSectionTitle("CONSOLIDADO DIA A DIA");
        csv.AddHeader("Data", "Dia da Semana", "Total", "Concluídas", "Retiradas", "Em Andamento");

        foreach (var row in report.DailySeries.OrderByDescending(item => item.Date))
        {
            var dayOfWeek = FormatDayOfWeek(row.Date);
            csv.AddRow(
                ReportCsvBuilder.FormatDate(row.Date),
                dayOfWeek,
                row.TotalCount.ToString(PtBr),
                row.CompletedCount.ToString(PtBr),
                row.PickedUpCount.ToString(PtBr),
                row.InProgressCount.ToString(PtBr));
        }

        return csv.ToUtf8BytesWithBom();
    }

    private static string FormatDayOfWeek(DateOnly date)
    {
        var name = PtBr.DateTimeFormat.GetDayName(date.DayOfWeek);
        return string.IsNullOrEmpty(name) ? "-" : char.ToUpper(name[0], PtBr) + name[1..];
    }
}

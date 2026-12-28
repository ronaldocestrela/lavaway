using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

public static class FinancialReportCsvGenerator
{
    public static byte[] Generate(
        FinancialReportSummaryDto summary,
        IReadOnlyList<FinancialClosingRowDto> closings,
        IReadOnlyList<FinancialTransactionRowDto> transactions,
        StoreProfileDto? storeProfile = null,
        DateTimeOffset? generatedAtUtc = null)
    {
        var csv = new ReportCsvBuilder();
        var emittedAt = generatedAtUtc ?? DateTimeOffset.UtcNow;
        var storeName = storeProfile?.TradeName ?? "Lava Aê - Estabelecimento";

        csv.AddSectionTitle($"Relatório Financeiro e Fluxo de Caixa - {storeName}");
        csv.AddRow("Período", $"{ReportCsvBuilder.FormatDate(summary.StartDate)} a {ReportCsvBuilder.FormatDate(summary.EndDate)}");
        csv.AddRow("Emitido em (BRT)", ReportCsvBuilder.FormatDateTimeBrazil(emittedAt));
        csv.AddBlankLine();

        // 1. KPIs
        csv.AddSectionTitle("RESUMO DE FLUXO DE CAIXA E RESULTADO GERENCIAL");
        csv.AddHeader("Indicador", "Período Atual", "Período Anterior", "Variação (%)");
        AddMetricRow(csv, "Receita Bruta (R$)", summary.TotalIncome);
        AddMetricRow(csv, "Ticket Médio (R$)", summary.AverageTicket);
        AddMetricRow(csv, "Quantidade de Entradas", summary.IncomeTransactionsCount, decimals: 0);
        AddMetricRow(csv, "Suprimentos (R$)", summary.TotalSupplies);
        AddMetricRow(csv, "Sangrias (R$)", summary.TotalBleeds);
        AddMetricRow(csv, "Saldo de Caixa (R$)", summary.NetCashFlow);

        if (summary.IsManagerialView && summary.TotalCommissions is not null && summary.NetOperationalResult is not null)
        {
            AddMetricRow(csv, "Comissões do Período (R$)", summary.TotalCommissions);
            AddMetricRow(csv, "Resultado Operacional Líquido (R$)", summary.NetOperationalResult);
        }

        csv.AddRow("Dias Fechados", summary.ClosedDaysCount.ToString(), "-", "-");
        csv.AddRow("Dias com Divergência", summary.DaysWithDivergenceCount.ToString(), "-", "-");
        csv.AddRow("Divergência Total (R$)", ReportCsvBuilder.FormatDecimal(summary.TotalDivergenceAmount), "-", "-");
        csv.AddBlankLine();

        // 2. Formas de pagamento
        csv.AddSectionTitle("DISTRIBUIÇÃO POR FORMA DE PAGAMENTO");
        csv.AddHeader("Forma de Pagamento", "Valor (R$)", "Quantidade", "Participação (%)");
        foreach (var item in summary.PaymentMethodBreakdown)
        {
            csv.AddRow(
                item.DisplayName,
                ReportCsvBuilder.FormatDecimal(item.Amount),
                item.Count.ToString(),
                ReportCsvBuilder.FormatPercentage(item.SharePercentage));
        }
        csv.AddBlankLine();

        // 3. Fechamentos diários
        csv.AddSectionTitle("FECHAMENTOS DIÁRIOS");
        csv.AddHeader("Data", "Status", "Responsável", "Entradas (R$)", "Esperado Gaveta (R$)", "Contado Gaveta (R$)", "Diferença (R$)", "Observações");
        foreach (var closing in closings)
        {
            csv.AddRow(
                ReportCsvBuilder.FormatDate(closing.ClosingDate),
                closing.Status,
                closing.ClosedByUserName,
                ReportCsvBuilder.FormatDecimal(closing.TotalIncome),
                ReportCsvBuilder.FormatDecimal(closing.ExpectedCashInDrawer),
                ReportCsvBuilder.FormatDecimal(closing.ActualCashInDrawer),
                ReportCsvBuilder.FormatDecimal(closing.CashDifference),
                closing.Notes ?? string.Empty);
        }
        csv.AddBlankLine();

        // 4. Extrato detalhado
        csv.AddSectionTitle("EXTRATO DETALHADO DE MOVIMENTAÇÕES");
        csv.AddHeader("Data/Hora (BRT)", "Tipo", "Forma de Pagamento", "Valor (R$)", "Descrição", "Responsável", "Referência");
        foreach (var tx in transactions)
        {
            csv.AddRow(
                ReportCsvBuilder.FormatDateTimeBrazil(tx.OccurredAtUtc),
                CashTransactionTypeConstants.ToDisplayName(tx.Type),
                PaymentMethodConstants.ToDisplayName(tx.PaymentMethod),
                ReportCsvBuilder.FormatDecimal(tx.Amount),
                tx.Description,
                tx.RegisteredByUserName ?? "-",
                tx.ExternalReference ?? (tx.WorkOrderId.HasValue ? tx.WorkOrderId.Value.ToString("D")[..8] : "-"));
        }

        return csv.ToUtf8BytesWithBom();
    }

    private static void AddMetricRow(ReportCsvBuilder csv, string label, MetricComparisonDto metric, int decimals = 2)
    {
        csv.AddRow(
            label,
            ReportCsvBuilder.FormatDecimal(metric.CurrentValue, decimals),
            ReportCsvBuilder.FormatDecimal(metric.PreviousValue, decimals),
            ReportCsvBuilder.FormatPercentage(metric.DeltaPercentage));
    }
}

using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

/// <summary>
/// Gerador de CSV (padrão Excel PT-BR com UTF-8 BOM e proteção contra CSV Injection) para o Relatório de Saúde &amp; Risco de Churn da Plataforma (Fase R4.1c).
/// </summary>
public sealed class PlatformTenantHealthCsvGenerator
{
    public Result<byte[]> GenerateCsv(PlatformTenantHealthReportDto report)
    {
        if (report is null)
        {
            return Result<byte[]>.Failure(new Error(
                "platform_health_csv.invalid_report",
                "Dados do relatório são obrigatórios para geração de CSV.",
                ErrorType.Validation));
        }

        var csv = new ReportCsvBuilder();

        csv.AddSectionTitle("Lava Aê Plataforma - Relatório de Saúde, Engajamento & Risco de Churn");
        csv.AddRow("Período", $"{ReportCsvBuilder.FormatDate(report.StartDate)} a {ReportCsvBuilder.FormatDate(report.EndDate)}");
        csv.AddRow("Período Anterior Equivalente", $"{ReportCsvBuilder.FormatDate(report.PreviousPeriodStartDate)} a {ReportCsvBuilder.FormatDate(report.PreviousPeriodEndDate)}");
        csv.AddBlankLine();

        csv.AddSectionTitle("Resumo Executivo");
        csv.AddHeader("Indicador", "Valor");
        csv.AddRow("Total de Tenants", report.TotalTenants.ToString());
        csv.AddRow("Alto Risco", report.HighRiskCount.ToString());
        csv.AddRow("Atenção", report.WarningCount.ToString());
        csv.AddRow("Saudáveis", report.HealthyCount.ToString());
        csv.AddRow("MRR em Risco (R$)", ReportCsvBuilder.FormatDecimal(report.MrrAtRisk));
        csv.AddRow("Taxa de Tenants Ativos (%)", ReportCsvBuilder.FormatPercentage(report.ActiveTenantsRatePercentage));
        csv.AddBlankLine();

        csv.AddSectionTitle("Detalhamento por Tenant");
        csv.AddHeader(
            "Tenant",
            "Plano",
            "Status Assinatura",
            "MRR (R$)",
            "OS no Período",
            "OS Período Anterior",
            "Variação OS (%)",
            "Última OS (BRT)",
            "Dias Sem Atividade",
            "WhatsApp Status",
            "WhatsApp Cota Usada",
            "WhatsApp Cota Limite",
            "Faixa de Risco",
            "Motivos de Risco");

        foreach (var row in report.Tenants)
        {
            var riskLabel = row.RiskLevel switch
            {
                TenantHealthRiskLevel.HighRisk => "Alto Risco",
                TenantHealthRiskLevel.Warning => "Atenção",
                _ => "Saudável"
            };

            var lastOrderText = row.LastWorkOrderAtUtc.HasValue
                ? ReportCsvBuilder.FormatDateTimeBrazil(row.LastWorkOrderAtUtc.Value)
                : "-";

            var reasonsText = row.RiskReasons.Count > 0
                ? string.Join(" | ", row.RiskReasons)
                : "Sem alertas";

            csv.AddRow(
                row.TenantName,
                row.PlanTier,
                row.SubscriptionStatus,
                ReportCsvBuilder.FormatDecimal(row.MonthlyPrice),
                row.WorkOrdersInPeriod.ToString(),
                row.PreviousPeriodWorkOrders.ToString(),
                ReportCsvBuilder.FormatPercentage(row.WorkOrdersDeltaPercentage),
                lastOrderText,
                row.DaysSinceLastActivity?.ToString() ?? "-",
                row.WhatsAppStatus,
                row.WhatsAppQuotaUsed.ToString(),
                row.WhatsAppQuotaLimit.ToString(),
                riskLabel,
                reasonsText);
        }

        return Result<byte[]>.Success(csv.ToUtf8BytesWithBom());
    }
}

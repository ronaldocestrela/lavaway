using System.Globalization;
using System.Text;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

/// <summary>
/// Gerador nativo de PDF gerencial multipágina para o Relatório de Saúde, Engajamento &amp; Risco de Churn da Plataforma (Fase R4.2b).
/// </summary>
public sealed class PlatformTenantHealthPdfGenerator
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private const int PageBottomMarginY = 58;
    private const int RowHeight = 15;

    public Result<byte[]> GeneratePdf(PlatformTenantHealthReportDto report, DateTimeOffset? generatedAtUtc = null)
    {
        if (report is null)
        {
            return Result<byte[]>.Failure(new Error(
                "platform_health_pdf.invalid_report",
                "Dados do relatório são obrigatórios para geração de PDF.",
                ErrorType.Validation));
        }

        var timestampBrazil = BrazilTime.ToBrazilTime(generatedAtUtc ?? DateTimeOffset.UtcNow);
        var pageContents = BuildPages(report, timestampBrazil);
        var pdfBytes = AssembleMultiPagePdf(pageContents);
        return Result<byte[]>.Success(pdfBytes);
    }

    private static List<byte[]> BuildPages(PlatformTenantHealthReportDto report, DateTimeOffset generatedAtBrazil)
    {
        var rawPages = new List<StringBuilder>();
        var currentPage = new StringBuilder();
        rawPages.Add(currentPage);

        var periodText = $"{report.StartDate.ToString("dd/MM/yyyy", PtBr)} a {report.EndDate.ToString("dd/MM/yyyy", PtBr)}";
        var generatedStr = generatedAtBrazil.ToString("dd/MM/yyyy HH:mm:ss", PtBr);

        // Page 1 header + KPI summary
        DrawHeaderBanner(currentPage, periodText);
        var currentY = DrawKpiSummaryBlock(currentPage, report, 748);
        currentY = DrawTableHeader(currentPage, currentY);

        if (report.Tenants.Count == 0)
        {
            currentPage.AppendLine("0.4 0.4 0.4 rg");
            currentPage.AppendLine($"BT /F1 9 Tf 36 {currentY} Td (Nenhum tenant encontrado para os filtros selecionados.) Tj ET");
        }
        else
        {
            var rowIndex = 0;
            foreach (var tenant in report.Tenants)
            {
                if (currentY < PageBottomMarginY)
                {
                    currentPage = new StringBuilder();
                    rawPages.Add(currentPage);
                    DrawHeaderBanner(currentPage, periodText);
                    currentY = DrawTableHeader(currentPage, 748);
                    rowIndex = 0;
                }

                DrawTenantRow(currentPage, tenant, currentY, rowIndex % 2 == 1);
                currentY -= RowHeight;
                rowIndex++;
            }
        }

        // Draw repeated footer with "Pagina X de Y" on every page
        var totalPages = rawPages.Count;
        var encodedPages = new List<byte[]>(totalPages);
        for (var i = 0; i < totalPages; i++)
        {
            DrawFooter(rawPages[i], generatedStr, i + 1, totalPages);
            encodedPages.Add(Encoding.Latin1.GetBytes(rawPages[i].ToString()));
        }

        return encodedPages;
    }

    private static void DrawHeaderBanner(StringBuilder sb, string periodText)
    {
        sb.AppendLine("0.10 0.25 0.62 rg");
        sb.AppendLine("0 772 595 70 re f");

        sb.AppendLine("1 1 1 rg");
        sb.AppendLine("BT /F2 15 Tf 36 816 Td (LAVA AE PLATAFORMA - SAUDE & RISCO DE CHURN) Tj ET");
        sb.AppendLine("BT /F1 9 Tf 36 798 Td (Relatorio Executivo de Retencao e Engajamento por Tenant) Tj ET");
        sb.AppendLine($"BT /F2 9 Tf 385 816 Td (Periodo: {EscapePdfText(periodText)}) Tj ET");
        sb.AppendLine("BT /F1 8 Tf 385 798 Td (Fuso oficial: America/Sao_Paulo -03:00) Tj ET");
    }

    private static int DrawKpiSummaryBlock(StringBuilder sb, PlatformTenantHealthReportDto report, int startY)
    {
        sb.AppendLine("0.95 0.96 0.99 rg");
        sb.AppendLine($"36 {startY - 46} 523 50 re f");
        sb.AppendLine("0.82 0.85 0.92 RG 0.8 w");
        sb.AppendLine($"36 {startY - 46} 523 50 re S");

        var mrrAtRiskStr = report.MrrAtRisk.ToString("C2", PtBr);
        var activeRateStr = $"{report.ActiveTenantsRatePercentage.ToString("N1", PtBr)}%";

        sb.AppendLine("0.12 0.14 0.20 rg");
        sb.AppendLine($"BT /F2 9 Tf 46 {startY - 14} Td (RESUMO EXECUTIVO) Tj ET");
        sb.AppendLine($"BT /F1 8.5 Tf 46 {startY - 28} Td (Total Tenants: {report.TotalTenants}   |   Alto Risco: {report.HighRiskCount}   |   Atencao: {report.WarningCount}   |   Saudaveis: {report.HealthyCount}) Tj ET");
        sb.AppendLine($"BT /F2 8.5 Tf 46 {startY - 41} Td (MRR em Risco: {EscapePdfText(mrrAtRiskStr)}   |   Taxa de Tenants Ativos no Periodo: {EscapePdfText(activeRateStr)}) Tj ET");

        return startY - 66;
    }

    private static int DrawTableHeader(StringBuilder sb, int y)
    {
        sb.AppendLine($"0.88 0.91 0.96 rg 36 {y - 4} 523 16 re f");
        sb.AppendLine("0.15 0.18 0.24 rg");
        sb.AppendLine($"BT /F2 7.5 Tf 40 {y} Td (Tenant) Tj ET");
        sb.AppendLine($"BT /F2 7.5 Tf 155 {y} Td (Plano/Status) Tj ET");
        sb.AppendLine($"BT /F2 7.5 Tf 225 {y} Td (MRR) Tj ET");
        sb.AppendLine($"BT /F2 7.5 Tf 272 {y} Td (OS / Var.) Tj ET");
        sb.AppendLine($"BT /F2 7.5 Tf 325 {y} Td (Risco) Tj ET");
        sb.AppendLine($"BT /F2 7.5 Tf 378 {y} Td (Motivos Principais) Tj ET");
        return y - 16;
    }

    private static void DrawTenantRow(StringBuilder sb, TenantHealthRowDto row, int y, bool shaded)
    {
        if (shaded)
        {
            sb.AppendLine($"0.97 0.98 0.99 rg 36 {y - 4} 523 {RowHeight} re f");
        }

        var name = Truncate(row.TenantName, 24);
        var planStatus = Truncate($"{row.PlanTier}/{row.SubscriptionStatus}", 15);
        var mrr = row.MonthlyPrice.ToString("N2", PtBr);
        var deltaText = row.WorkOrdersDeltaPercentage.HasValue
            ? $"{(row.WorkOrdersDeltaPercentage.Value >= 0 ? "+" : string.Empty)}{row.WorkOrdersDeltaPercentage.Value:N0}%"
            : "-";
        var osSummary = $"{row.WorkOrdersInPeriod} ({deltaText})";
        var riskLabel = row.RiskLevel switch
        {
            TenantHealthRiskLevel.HighRisk => "ALTO RISCO",
            TenantHealthRiskLevel.Warning => "ATENCAO",
            _ => "SAUDAVEL"
        };
        var reasons = row.RiskReasons.Count > 0
            ? Truncate(string.Join("; ", row.RiskReasons), 40)
            : "Sem alertas";

        sb.AppendLine("0.12 0.12 0.14 rg");
        sb.AppendLine($"BT /F1 7.5 Tf 40 {y} Td ({EscapePdfText(name)}) Tj ET");
        sb.AppendLine($"BT /F1 7 Tf 155 {y} Td ({EscapePdfText(planStatus)}) Tj ET");
        sb.AppendLine($"BT /F1 7.5 Tf 225 {y} Td (R$ {EscapePdfText(mrr)}) Tj ET");
        sb.AppendLine($"BT /F1 7.5 Tf 272 {y} Td ({EscapePdfText(osSummary)}) Tj ET");

        sb.AppendLine(row.RiskLevel switch
        {
            TenantHealthRiskLevel.HighRisk => "0.78 0.12 0.12 rg",
            TenantHealthRiskLevel.Warning => "0.75 0.45 0.05 rg",
            _ => "0.08 0.50 0.24 rg"
        });
        sb.AppendLine($"BT /F2 7 Tf 325 {y} Td ({riskLabel}) Tj ET");

        sb.AppendLine("0.22 0.24 0.28 rg");
        sb.AppendLine($"BT /F1 7 Tf 378 {y} Td ({EscapePdfText(reasons)}) Tj ET");
    }

    private static void DrawFooter(StringBuilder sb, string generatedStr, int pageNumber, int totalPages)
    {
        sb.AppendLine("0.82 0.85 0.90 RG 0.5 w 36 34 m 559 34 l S");
        sb.AppendLine("0.45 0.48 0.54 rg");
        sb.AppendLine($"BT /F1 7 Tf 36 22 Td (Lava Ae SaaS - Plataforma | Gerado em {EscapePdfText(generatedStr)} (BRT)) Tj ET");
        sb.AppendLine($"BT /F2 7 Tf 495 22 Td (Pagina {pageNumber} de {totalPages}) Tj ET");
    }

    private static byte[] AssembleMultiPagePdf(IReadOnlyList<byte[]> pageStreams)
    {
        // Object layout:
        // 1: Catalog
        // 2: Pages
        // 3: Font F1 (Helvetica)
        // 4: Font F2 (Helvetica-Bold)
        // For each page i (0..N-1):
        //   pageObjId    = 5 + (i * 2)
        //   contentObjId = 6 + (i * 2)
        var pageCount = pageStreams.Count;
        var kidsRefs = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{5 + (i * 2)} 0 R"));

        using var ms = new MemoryStream();
        var header = Encoding.ASCII.GetBytes("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");
        ms.Write(header, 0, header.Length);

        var offsets = new List<long>();

        // 1 0 obj: Catalog
        offsets.Add(ms.Position);
        WriteAscii(ms, "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // 2 0 obj: Pages
        offsets.Add(ms.Position);
        WriteAscii(ms, $"2 0 obj\n<< /Type /Pages /Kids [{kidsRefs}] /Count {pageCount} >>\nendobj\n");

        // 3 0 obj: Font F1
        offsets.Add(ms.Position);
        WriteAscii(ms, "3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        // 4 0 obj: Font F2
        offsets.Add(ms.Position);
        WriteAscii(ms, "4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        for (var i = 0; i < pageCount; i++)
        {
            var pageObjId = 5 + (i * 2);
            var contentObjId = 6 + (i * 2);
            var streamBytes = pageStreams[i];

            offsets.Add(ms.Position);
            WriteAscii(
                ms,
                $"{pageObjId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595.28 841.89] /Contents {contentObjId} 0 R /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> >>\nendobj\n");

            offsets.Add(ms.Position);
            WriteAscii(ms, $"{contentObjId} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n");
            ms.Write(streamBytes, 0, streamBytes.Length);
            WriteAscii(ms, "\nendstream\nendobj\n");
        }

        var startXref = ms.Position;
        WriteAscii(ms, "xref\n");
        WriteAscii(ms, $"0 {offsets.Count + 1}\n");
        WriteAscii(ms, "0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            WriteAscii(ms, $"{offset:D10} 00000 n \n");
        }

        WriteAscii(ms, "trailer\n");
        WriteAscii(ms, $"<< /Size {offsets.Count + 1} /Root 1 0 R >>\n");
        WriteAscii(ms, "startxref\n");
        WriteAscii(ms, $"{startXref}\n");
        WriteAscii(ms, "%%EOF\n");

        return ms.ToArray();
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return value[..(maxLength - 1)] + ".";
    }

    private static string EscapePdfText(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var normalized = RemoveDiacritics(text);
        return normalized
            .Replace("\\", "\\\\")
            .Replace("(", "\\(")
            .Replace(")", "\\)");
    }

    private static string RemoveDiacritics(string text)
    {
        var normalizedString = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalizedString.Length);

        foreach (var c in normalizedString)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static void WriteAscii(Stream stream, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}

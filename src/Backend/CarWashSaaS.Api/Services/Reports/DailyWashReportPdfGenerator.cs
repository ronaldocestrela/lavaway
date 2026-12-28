using System.Globalization;
using System.Text;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

/// <summary>
/// Gerador nativo de PDF 1.4 multipágina para o relatório quantitativo de Lavagens por Dia do Lojista,
/// com cabeçalho da loja e rodapé com numeração repetidos em todas as páginas.
/// </summary>
public static class DailyWashReportPdfGenerator
{
    public const string ContentType = "application/pdf";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private const int PageTopContentY = 746;
    private const int PageBottomMarginY = 66;

    public static byte[] Generate(
        DailyWashReportDto report,
        StoreProfileDto? storeProfile = null,
        DateTimeOffset? generatedAtUtc = null)
    {
        var emittedAtBrazil = (generatedAtUtc ?? DateTimeOffset.UtcNow).ToBrazilTime();
        var storeName = storeProfile?.TradeName ?? "LAVA AE - ESTETICA AUTOMOTIVA";
        var storeSubtitle = storeProfile is not null
            ? $"{storeProfile.Street}, {storeProfile.City}-{storeProfile.State} | Tel: {storeProfile.Phone} | CNPJ: {storeProfile.Cnpj}"
            : "Relatorio Quantitativo de Lavagens - Lavaway SaaS";
        var statusLabel = DailyWashStatusFilter.ToDisplayName(report.StatusFilter);
        var periodLabel = $"Periodo: {report.StartDate.ToString("dd/MM/yyyy", PtBr)} a {report.EndDate.ToString("dd/MM/yyyy", PtBr)} | Status: {statusLabel} (Horario de Brasilia)";

        var pages = new List<StringBuilder>();
        var currentPage = StartNewPage(pages, storeName, storeSubtitle, periodLabel);
        var currentY = PageTopContentY;

        // 1. Bloco de Resumo Quantitativo
        DrawSectionHeader(currentPage, "1. RESUMO QUANTITATIVO DO PERIODO", ref currentY);
        DrawTableHeader(currentPage, ref currentY,
            (40, "Indicador"),
            (270, "Periodo Atual"),
            (385, "Periodo Anterior"),
            (490, "Variacao"));

        DrawKpiRow(
            currentPage,
            "Total de Lavagens",
            report.TotalWashes.CurrentValue.ToString("N0", PtBr),
            report.TotalWashes.PreviousValue.ToString("N0", PtBr),
            FormatDelta(report.TotalWashes.DeltaPercentage),
            ref currentY,
            isBold: true);

        DrawKpiRow(
            currentPage,
            "Media por Dia Ativo",
            report.AverageWashesPerActiveDay.ToString("N1", PtBr),
            "-",
            "-",
            ref currentY);

        DrawKpiRow(
            currentPage,
            "Dias com Movimento",
            $"{report.ActiveDaysCount} de {report.TotalDays}",
            "-",
            "-",
            ref currentY);

        DrawKpiRow(
            currentPage,
            "Concluidas (Pronto para Retirada)",
            report.CompletedCount.ToString("N0", PtBr),
            "-",
            "-",
            ref currentY);

        DrawKpiRow(
            currentPage,
            "Retiradas",
            report.PickedUpCount.ToString("N0", PtBr),
            "-",
            "-",
            ref currentY);

        DrawKpiRow(
            currentPage,
            "Em Andamento",
            report.InProgressCount.ToString("N0", PtBr),
            "-",
            "-",
            ref currentY);

        currentY -= 12;

        // 2. Consolidado Dia a Dia (mais recente primeiro)
        DrawSectionHeader(currentPage, "2. CONSOLIDADO DIA A DIA (MAIS RECENTE PRIMEIRO)", ref currentY);
        DrawTableHeader(currentPage, ref currentY,
            (40, "Data"),
            (130, "Dia da Semana"),
            (270, "Total"),
            (340, "Concluidas"),
            (420, "Retiradas"),
            (495, "Andamento"));

        var orderedRows = report.DailySeries.OrderByDescending(row => row.Date).ToList();
        foreach (var row in orderedRows)
        {
            if (currentY - 16 < PageBottomMarginY)
            {
                currentPage = StartNewPage(pages, storeName, storeSubtitle, periodLabel);
                currentY = PageTopContentY;
                DrawSectionHeader(currentPage, "2. CONSOLIDADO DIA A DIA (CONTINUACAO)", ref currentY);
                DrawTableHeader(currentPage, ref currentY,
                    (40, "Data"),
                    (130, "Dia da Semana"),
                    (270, "Total"),
                    (340, "Concluidas"),
                    (420, "Retiradas"),
                    (495, "Andamento"));
            }

            if (row.TotalCount == 0)
            {
                currentPage.AppendLine("0.55 0.58 0.63 rg");
            }
            else
            {
                currentPage.AppendLine("0.12 0.14 0.18 rg");
            }

            currentPage.AppendLine($"BT /F1 8.5 Tf 40 {currentY} Td (" + EscapePdfText(row.Date.ToString("dd/MM/yyyy", PtBr)) + ") Tj ET");
            currentPage.AppendLine($"BT /F1 8.5 Tf 130 {currentY} Td (" + EscapePdfText(FormatDayOfWeek(row.Date)) + ") Tj ET");
            currentPage.AppendLine($"BT /F2 8.5 Tf 270 {currentY} Td (" + row.TotalCount.ToString("N0", PtBr) + ") Tj ET");
            currentPage.AppendLine($"BT /F1 8.5 Tf 340 {currentY} Td (" + row.CompletedCount.ToString("N0", PtBr) + ") Tj ET");
            currentPage.AppendLine($"BT /F1 8.5 Tf 420 {currentY} Td (" + row.PickedUpCount.ToString("N0", PtBr) + ") Tj ET");
            currentPage.AppendLine($"BT /F1 8.5 Tf 495 {currentY} Td (" + row.InProgressCount.ToString("N0", PtBr) + ") Tj ET");
            currentY -= 13;
        }

        // Rodapé em todas as páginas
        var totalPages = pages.Count;
        var emittedText = $"Emitido em {emittedAtBrazil.ToString("dd/MM/yyyy HH:mm", PtBr)} (BRT) - Lava Ae Plataforma";
        for (var i = 0; i < totalPages; i++)
        {
            var sb = pages[i];
            sb.AppendLine("0.82 0.84 0.88 RG 0.6 w 36 48 m 559 48 l S");
            sb.AppendLine("0.45 0.48 0.53 rg");
            sb.AppendLine($"BT /F1 7.5 Tf 40 34 Td (" + EscapePdfText(emittedText) + ") Tj ET");
            sb.AppendLine($"BT /F1 7.5 Tf 495 34 Td (Pagina {i + 1} de {totalPages}) Tj ET");
        }

        return AssembleMultiPagePdf(pages);
    }

    private static StringBuilder StartNewPage(
        List<StringBuilder> pages,
        string storeName,
        string storeSubtitle,
        string periodLabel)
    {
        var sb = new StringBuilder();
        // Cabeçalho visual
        sb.AppendLine("0.07 0.14 0.25 rg 0 782 595 60 re f");
        sb.AppendLine("1 1 1 rg");
        sb.AppendLine($"BT /F2 13 Tf 40 816 Td (" + EscapePdfText(storeName.ToUpperInvariant()) + ") Tj ET");
        sb.AppendLine($"BT /F1 8 Tf 40 801 Td (" + EscapePdfText(Truncate(storeSubtitle, 95)) + ") Tj ET");
        sb.AppendLine($"BT /F1 8 Tf 40 789 Td (" + EscapePdfText(Truncate(periodLabel, 95)) + ") Tj ET");
        sb.AppendLine("0.12 0.14 0.18 rg");
        sb.AppendLine("BT /F2 11 Tf 40 764 Td (RELATORIO QUANTITATIVO DE LAVAGENS POR DIA) Tj ET");
        sb.AppendLine("0.82 0.84 0.88 RG 0.8 w 36 756 m 559 756 l S");

        pages.Add(sb);
        return sb;
    }

    private static void DrawSectionHeader(StringBuilder sb, string title, ref int currentY)
    {
        sb.AppendLine("0.07 0.14 0.25 rg");
        sb.AppendLine($"BT /F2 9.5 Tf 40 {currentY} Td (" + EscapePdfText(title) + ") Tj ET");
        currentY -= 14;
    }

    private static void DrawTableHeader(StringBuilder sb, ref int currentY, params (int X, string Label)[] columns)
    {
        sb.AppendLine($"0.92 0.94 0.98 rg 36 {currentY - 3} 523 15 re f");
        sb.AppendLine("0.18 0.22 0.28 rg");
        foreach (var (x, label) in columns)
        {
            sb.AppendLine($"BT /F2 8 Tf {x} {currentY} Td (" + EscapePdfText(label) + ") Tj ET");
        }
        currentY -= 14;
    }

    private static void DrawKpiRow(
        StringBuilder sb,
        string label,
        string current,
        string previous,
        string delta,
        ref int currentY,
        bool isBold = false)
    {
        var font = isBold ? "/F2" : "/F1";
        sb.AppendLine("0.12 0.14 0.18 rg");
        sb.AppendLine($"BT {font} 8.5 Tf 40 {currentY} Td (" + EscapePdfText(label) + ") Tj ET");
        sb.AppendLine($"BT {font} 8.5 Tf 270 {currentY} Td (" + EscapePdfText(current) + ") Tj ET");
        sb.AppendLine($"BT /F1 8.5 Tf 385 {currentY} Td (" + EscapePdfText(previous) + ") Tj ET");
        sb.AppendLine($"BT {font} 8.5 Tf 490 {currentY} Td (" + EscapePdfText(delta) + ") Tj ET");
        currentY -= 13;
    }

    private static byte[] AssembleMultiPagePdf(IReadOnlyList<StringBuilder> pageStreams)
    {
        var encoding = Encoding.Latin1;
        using var ms = new MemoryStream();
        var offsets = new List<long> { 0 };

        void WriteAscii(string text)
        {
            var bytes = encoding.GetBytes(text);
            ms.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n");

        var pageCount = pageStreams.Count;
        var totalObjects = 4 + (pageCount * 2);

        offsets.Add(ms.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        var kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{5 + (i * 2)} 0 R"));
        offsets.Add(ms.Position);
        WriteAscii($"2 0 obj\n<< /Type /Pages /Kids [ {kids} ] /Count {pageCount} >>\nendobj\n");

        offsets.Add(ms.Position);
        WriteAscii("3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        offsets.Add(ms.Position);
        WriteAscii("4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        for (var i = 0; i < pageCount; i++)
        {
            var pageObjId = 5 + (i * 2);
            var contentObjId = pageObjId + 1;
            var streamBytes = encoding.GetBytes(pageStreams[i].ToString());

            offsets.Add(ms.Position);
            WriteAscii($"{pageObjId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentObjId} 0 R >>\nendobj\n");

            offsets.Add(ms.Position);
            WriteAscii($"{contentObjId} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n");
            ms.Write(streamBytes, 0, streamBytes.Length);
            WriteAscii("\nendstream\nendobj\n");
        }

        var xrefPosition = ms.Position;
        WriteAscii($"xref\n0 {totalObjects + 1}\n");
        WriteAscii("0000000000 65535 f \n");
        for (var objId = 1; objId <= totalObjects; objId++)
        {
            WriteAscii($"{offsets[objId]:D10} 00000 n \n");
        }

        WriteAscii($"trailer\n<< /Size {totalObjects + 1} /Root 1 0 R >>\nstartxref\n{xrefPosition}\n%%EOF\n");
        return ms.ToArray();
    }

    private static string FormatDayOfWeek(DateOnly date)
    {
        var name = PtBr.DateTimeFormat.GetDayName(date.DayOfWeek);
        return string.IsNullOrEmpty(name) ? "-" : char.ToUpper(name[0], PtBr) + name[1..];
    }

    private static string FormatDelta(decimal? delta)
    {
        if (!delta.HasValue)
        {
            return "-";
        }

        var sign = delta.Value > 0 ? "+" : string.Empty;
        return $"{sign}{delta.Value.ToString("F2", PtBr)}%";
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "-";
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..(maxLen - 3)] + "...";
    }

    private static string EscapePdfText(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            var safeChar = ch <= 0xFF ? ch : '?';
            switch (safeChar)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '(':
                    sb.Append("\\(");
                    break;
                case ')':
                    sb.Append("\\)");
                    break;
                case '\r':
                case '\n':
                    sb.Append(' ');
                    break;
                default:
                    sb.Append(safeChar);
                    break;
            }
        }

        return sb.ToString();
    }
}

using System.Globalization;
using System.Text;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

/// <summary>
/// Gerador nativo de PDF 1.4 multipágina para o relatório Financeiro &amp; Fluxo de Caixa do Lojista,
/// com cabeçalho da loja e rodapé com numeração repetidos em todas as páginas.
/// </summary>
public static class FinancialReportPdfGenerator
{
    public const string ContentType = "application/pdf";

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");
    private const int PageTopContentY = 746;
    private const int PageBottomMarginY = 66;

    public static byte[] Generate(
        FinancialReportSummaryDto summary,
        IReadOnlyList<FinancialClosingRowDto> closings,
        IReadOnlyList<FinancialTransactionRowDto> transactions,
        StoreProfileDto? storeProfile = null,
        DateTimeOffset? generatedAtUtc = null)
    {
        var emittedAtBrazil = (generatedAtUtc ?? DateTimeOffset.UtcNow).ToBrazilTime();
        var storeName = storeProfile?.TradeName ?? "LAVA AE - ESTETICA AUTOMOTIVA";
        var storeSubtitle = storeProfile is not null
            ? $"{storeProfile.Street}, {storeProfile.City}-{storeProfile.State} | Tel: {storeProfile.Phone} | CNPJ: {storeProfile.Cnpj}"
            : "Relatorio Gerencial Lavaway SaaS";
        var periodLabel = $"Periodo: {summary.StartDate.ToString("dd/MM/yyyy", PtBr)} a {summary.EndDate.ToString("dd/MM/yyyy", PtBr)} (Horario de Brasilia)";

        var pages = new List<StringBuilder>();
        var currentPage = StartNewPage(pages, storeName, storeSubtitle, periodLabel);
        var currentY = PageTopContentY;

        void EnsureSpace(int requiredHeight)
        {
            if (currentY - requiredHeight < PageBottomMarginY)
            {
                currentPage = StartNewPage(pages, storeName, storeSubtitle, periodLabel);
                currentY = PageTopContentY;
            }
        }

        // 1. Bloco de KPIs & Comparativo
        DrawSectionHeader(currentPage, "1. RESUMO DE FLUXO DE CAIXA E RESULTADO GERENCIAL", ref currentY);
        DrawTableHeader(currentPage, ref currentY,
            (40, "Indicador"),
            (270, "Periodo Atual"),
            (385, "Periodo Anterior"),
            (490, "Variacao"));

        DrawKpiRow(currentPage, "Receita Bruta", FormatCurrency(summary.TotalIncome.CurrentValue), FormatCurrency(summary.TotalIncome.PreviousValue), FormatDelta(summary.TotalIncome.DeltaPercentage), ref currentY);
        DrawKpiRow(currentPage, "Ticket Medio", FormatCurrency(summary.AverageTicket.CurrentValue), FormatCurrency(summary.AverageTicket.PreviousValue), FormatDelta(summary.AverageTicket.DeltaPercentage), ref currentY);
        DrawKpiRow(currentPage, "Qtd. Entradas", summary.IncomeTransactionsCount.CurrentValue.ToString("N0", PtBr), summary.IncomeTransactionsCount.PreviousValue.ToString("N0", PtBr), FormatDelta(summary.IncomeTransactionsCount.DeltaPercentage), ref currentY);
        DrawKpiRow(currentPage, "Suprimentos", FormatCurrency(summary.TotalSupplies.CurrentValue), FormatCurrency(summary.TotalSupplies.PreviousValue), FormatDelta(summary.TotalSupplies.DeltaPercentage), ref currentY);
        DrawKpiRow(currentPage, "Sangrias", FormatCurrency(summary.TotalBleeds.CurrentValue), FormatCurrency(summary.TotalBleeds.PreviousValue), FormatDelta(summary.TotalBleeds.DeltaPercentage), ref currentY);
        DrawKpiRow(currentPage, "Saldo de Caixa", FormatCurrency(summary.NetCashFlow.CurrentValue), FormatCurrency(summary.NetCashFlow.PreviousValue), FormatDelta(summary.NetCashFlow.DeltaPercentage), ref currentY, isBold: true);

        if (summary.IsManagerialView && summary.TotalCommissions is not null && summary.NetOperationalResult is not null)
        {
            DrawKpiRow(currentPage, "Comissoes do Periodo", FormatCurrency(summary.TotalCommissions.CurrentValue), FormatCurrency(summary.TotalCommissions.PreviousValue), FormatDelta(summary.TotalCommissions.DeltaPercentage), ref currentY);
            DrawKpiRow(currentPage, "Resultado Operacional Liquido", FormatCurrency(summary.NetOperationalResult.CurrentValue), FormatCurrency(summary.NetOperationalResult.PreviousValue), FormatDelta(summary.NetOperationalResult.DeltaPercentage), ref currentY, isBold: true);

            if (!string.IsNullOrWhiteSpace(summary.CommissionRuleNotice))
            {
                currentPage.AppendLine("0.42 0.45 0.50 rg");
                currentPage.AppendLine($"BT /F1 7.5 Tf 40 {currentY} Td (" + EscapePdfText(summary.CommissionRuleNotice) + ") Tj ET");
                currentY -= 12;
            }
        }

        currentY -= 8;

        // 2. Distribuição por Forma de Pagamento
        EnsureSpace(50);
        DrawSectionHeader(currentPage, "2. DISTRIBUICAO POR FORMA DE PAGAMENTO", ref currentY);
        if (summary.PaymentMethodBreakdown.Count == 0)
        {
            currentPage.AppendLine("0.42 0.45 0.50 rg");
            currentPage.AppendLine($"BT /F1 8.5 Tf 40 {currentY} Td (Nenhuma receita registrada no periodo.) Tj ET");
            currentY -= 16;
        }
        else
        {
            DrawTableHeader(currentPage, ref currentY,
                (40, "Forma de Pagamento"),
                (270, "Valor Total"),
                (385, "Transacoes"),
                (490, "Participacao"));

            foreach (var item in summary.PaymentMethodBreakdown)
            {
                EnsureSpace(16);
                currentPage.AppendLine("0.12 0.14 0.18 rg");
                currentPage.AppendLine($"BT /F1 8.5 Tf 40 {currentY} Td (" + EscapePdfText(item.DisplayName) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8.5 Tf 270 {currentY} Td (" + EscapePdfText(FormatCurrency(item.Amount)) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8.5 Tf 385 {currentY} Td (" + item.Count + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8.5 Tf 490 {currentY} Td (" + EscapePdfText($"{item.SharePercentage.ToString("F2", PtBr)}%") + ") Tj ET");
                currentY -= 13;
            }
        }

        currentY -= 10;

        // 3. Fechamentos Diários
        EnsureSpace(54);
        DrawSectionHeader(currentPage, $"3. FECHAMENTOS DIARIOS (Fechados: {summary.ClosedDaysCount} | Com divergencia: {summary.DaysWithDivergenceCount})", ref currentY);
        if (closings.Count == 0)
        {
            currentPage.AppendLine("0.42 0.45 0.50 rg");
            currentPage.AppendLine($"BT /F1 8.5 Tf 40 {currentY} Td (Nenhum fechamento diario encontrado no periodo.) Tj ET");
            currentY -= 16;
        }
        else
        {
            DrawTableHeader(currentPage, ref currentY,
                (40, "Data"),
                (105, "Status"),
                (170, "Responsavel"),
                (295, "Entradas"),
                (380, "Esperado"),
                (460, "Diferenca"));

            foreach (var closing in closings)
            {
                if (currentY - 16 < PageBottomMarginY)
                {
                    currentPage = StartNewPage(pages, storeName, storeSubtitle, periodLabel);
                    currentY = PageTopContentY;
                    DrawSectionHeader(currentPage, "3. FECHAMENTOS DIARIOS (CONTINUACAO)", ref currentY);
                    DrawTableHeader(currentPage, ref currentY,
                        (40, "Data"),
                        (105, "Status"),
                        (170, "Responsavel"),
                        (295, "Entradas"),
                        (380, "Esperado"),
                        (460, "Diferenca"));
                }

                var hasDivergence = closing.CashDifference.HasValue && closing.CashDifference.Value != 0m;
                if (hasDivergence)
                {
                    currentPage.AppendLine($"0.99 0.93 0.93 rg 36 {currentY - 3} 523 13 re f");
                }

                currentPage.AppendLine("0.12 0.14 0.18 rg");
                currentPage.AppendLine($"BT /F1 8 Tf 40 {currentY} Td (" + EscapePdfText(closing.ClosingDate.ToString("dd/MM/yyyy", PtBr)) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8 Tf 105 {currentY} Td (" + EscapePdfText(closing.Status) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8 Tf 170 {currentY} Td (" + EscapePdfText(Truncate(closing.ClosedByUserName, 22)) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8 Tf 295 {currentY} Td (" + EscapePdfText(FormatCurrency(closing.TotalIncome)) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 8 Tf 380 {currentY} Td (" + EscapePdfText(FormatCurrency(closing.ExpectedCashInDrawer)) + ") Tj ET");

                currentPage.AppendLine(hasDivergence ? "0.75 0.12 0.12 rg" : "0.12 0.14 0.18 rg");
                var diffText = closing.CashDifference.HasValue ? FormatCurrency(closing.CashDifference.Value) : "-";
                currentPage.AppendLine($"BT /F2 8 Tf 460 {currentY} Td (" + EscapePdfText(diffText) + ") Tj ET");
                currentY -= 13;
            }
        }

        currentY -= 10;

        // 4. Extrato Resumido
        EnsureSpace(54);
        DrawSectionHeader(currentPage, $"4. EXTRATO DE MOVIMENTACOES ({transactions.Count} registros)", ref currentY);
        if (transactions.Count == 0)
        {
            currentPage.AppendLine("0.42 0.45 0.50 rg");
            currentPage.AppendLine($"BT /F1 8.5 Tf 40 {currentY} Td (Nenhuma movimentacao encontrada para os filtros informados.) Tj ET");
        }
        else
        {
            DrawTableHeader(currentPage, ref currentY,
                (40, "Data/Hora (BRT)"),
                (125, "Tipo"),
                (205, "Pagamento"),
                (290, "Valor"),
                (365, "Descricao"));

            foreach (var tx in transactions)
            {
                if (currentY - 15 < PageBottomMarginY)
                {
                    currentPage = StartNewPage(pages, storeName, storeSubtitle, periodLabel);
                    currentY = PageTopContentY;
                    DrawSectionHeader(currentPage, "4. EXTRATO DE MOVIMENTACOES (CONTINUACAO)", ref currentY);
                    DrawTableHeader(currentPage, ref currentY,
                        (40, "Data/Hora (BRT)"),
                        (125, "Tipo"),
                        (205, "Pagamento"),
                        (290, "Valor"),
                        (365, "Descricao"));
                }

                currentPage.AppendLine("0.12 0.14 0.18 rg");
                var dtStr = tx.OccurredAtUtc.ToBrazilTime().ToString("dd/MM/yy HH:mm", PtBr);
                currentPage.AppendLine($"BT /F1 7.8 Tf 40 {currentY} Td (" + EscapePdfText(dtStr) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 7.8 Tf 125 {currentY} Td (" + EscapePdfText(Truncate(CashTransactionTypeConstants.ToDisplayName(tx.Type), 16)) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 7.8 Tf 205 {currentY} Td (" + EscapePdfText(Truncate(PaymentMethodConstants.ToDisplayName(tx.PaymentMethod), 16)) + ") Tj ET");
                currentPage.AppendLine($"BT /F2 7.8 Tf 290 {currentY} Td (" + EscapePdfText(FormatCurrency(tx.Amount)) + ") Tj ET");
                currentPage.AppendLine($"BT /F1 7.8 Tf 365 {currentY} Td (" + EscapePdfText(Truncate(tx.Description, 38)) + ") Tj ET");
                currentY -= 12;
            }
        }

        // Adiciona rodapé com numeração em todas as páginas
        var totalPages = pages.Count;
        var emittedText = $"Emitido em {emittedAtBrazil.ToString("dd/MM/yyyy HH:mm", PtBr)} (BRT) - Lava Ae";
        for (var i = 0; i < totalPages; i++)
        {
            var page = pages[i];
            page.AppendLine("0.82 0.85 0.90 RG 0.8 w 36 44 m 559 44 l S");
            page.AppendLine("0.42 0.45 0.50 rg");
            page.AppendLine($"BT /F1 7.5 Tf 36 30 Td (" + EscapePdfText(emittedText) + ") Tj ET");
            page.AppendLine($"BT /F2 7.5 Tf 495 30 Td (Pagina {i + 1} de {totalPages}) Tj ET");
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
        // Top header banner
        sb.AppendLine("0.15 0.39 0.92 rg");
        sb.AppendLine("0 770 595 72 re f");
        sb.AppendLine("1 1 1 rg");
        sb.AppendLine("BT /F2 13 Tf 36 818 Td (" + EscapePdfText(Truncate(storeName.ToUpperInvariant(), 48)) + ") Tj ET");
        sb.AppendLine("BT /F1 8 Tf 36 802 Td (" + EscapePdfText(Truncate(storeSubtitle, 86)) + ") Tj ET");
        sb.AppendLine("BT /F2 9 Tf 36 784 Td (" + EscapePdfText(periodLabel) + ") Tj ET");
        sb.AppendLine("BT /F2 9.5 Tf 390 818 Td (FINANCEIRO & CAIXA) Tj ET");
        pages.Add(sb);
        return sb;
    }

    private static void DrawSectionHeader(StringBuilder sb, string title, ref int currentY)
    {
        sb.AppendLine("0.15 0.39 0.92 rg");
        sb.AppendLine($"BT /F2 9.5 Tf 36 {currentY} Td (" + EscapePdfText(title) + ") Tj ET");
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
        var offsets = new List<long> { 0 }; // object 0 free entry

        void WriteAscii(string text)
        {
            var bytes = encoding.GetBytes(text);
            ms.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n");

        var pageCount = pageStreams.Count;
        var totalObjects = 4 + (pageCount * 2);

        // 1: Catalog
        offsets.Add(ms.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // 2: Pages
        var kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{5 + (i * 2)} 0 R"));
        offsets.Add(ms.Position);
        WriteAscii($"2 0 obj\n<< /Type /Pages /Kids [ {kids} ] /Count {pageCount} >>\nendobj\n");

        // 3: Helvetica Regular
        offsets.Add(ms.Position);
        WriteAscii("3 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>\nendobj\n");

        // 4: Helvetica Bold
        offsets.Add(ms.Position);
        WriteAscii("4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>\nendobj\n");

        // Pages & Content Streams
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

    private static string FormatCurrency(decimal value) => value.ToString("C2", PtBr);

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

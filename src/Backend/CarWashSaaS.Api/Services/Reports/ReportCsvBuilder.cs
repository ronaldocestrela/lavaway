using System.Globalization;
using System.Text;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

/// <summary>
/// Utilitário compartilhado de geração de CSV no padrão Excel PT-BR:
/// UTF-8 com BOM (\uFEFF), separador ';', formatação pt-BR e proteção contra CSV Injection.
/// </summary>
public sealed class ReportCsvBuilder
{
    public const char Separator = ';';
    public const string ContentType = "text/csv; charset=utf-8";

    private static readonly CultureInfo PtBrCulture = CultureInfo.GetCultureInfo("pt-BR");
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);
    private static readonly char[] FormulaTriggerChars = ['=', '+', '-', '@', '\t', '\r'];

    private readonly StringBuilder _sb = new();

    public ReportCsvBuilder AddSectionTitle(string title)
    {
        AddRow(title);
        return this;
    }

    public ReportCsvBuilder AddHeader(params string[] columns)
    {
        AddRow(columns);
        return this;
    }

    public ReportCsvBuilder AddRow(params string?[] values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            if (i > 0)
            {
                _sb.Append(Separator);
            }

            _sb.Append(EscapeCell(values[i]));
        }

        _sb.Append("\r\n");
        return this;
    }

    public ReportCsvBuilder AddBlankLine()
    {
        _sb.Append("\r\n");
        return this;
    }

    public string ToCsvString() => _sb.ToString();

    public byte[] ToUtf8BytesWithBom()
    {
        var preamble = Utf8WithBom.GetPreamble();
        var body = Utf8WithBom.GetBytes(_sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    /// <summary>
    /// Sanitiza o valor contra CSV Injection (prefixando apóstrofo em valores iniciados com '=', '+', '-', '@', '\t', '\r')
    /// e aplica aspas duplas quando há separador, aspas ou quebra de linha.
    /// </summary>
    public static string EscapeCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sanitized = value;
        if (IsFormulaInjectionRisk(sanitized))
        {
            sanitized = "'" + sanitized;
        }

        var needsQuotes =
            sanitized.IndexOf(Separator) >= 0 ||
            sanitized.IndexOf('"') >= 0 ||
            sanitized.IndexOf('\n') >= 0 ||
            sanitized.IndexOf('\r') >= 0;

        if (!needsQuotes)
        {
            return sanitized;
        }

        return "\"" + sanitized.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    public static bool IsFormulaInjectionRisk(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var firstChar = value[0];
        if (Array.IndexOf(FormulaTriggerChars, firstChar) >= 0)
        {
            // Permite números negativos puros no formato pt-BR (ex.: "-15,00" ou "-10")
            if (firstChar == '-' && decimal.TryParse(value, NumberStyles.Number, PtBrCulture, out _))
            {
                return false;
            }

            return true;
        }

        return false;
    }

    public static string FormatDecimal(decimal value, int decimals = 2) =>
        value.ToString($"F{decimals}", PtBrCulture);

    public static string FormatDecimal(decimal? value, int decimals = 2) =>
        value.HasValue ? FormatDecimal(value.Value, decimals) : "-";

    public static string FormatPercentage(decimal? value) =>
        value.HasValue ? $"{value.Value.ToString("F2", PtBrCulture)}%" : "-";

    public static string FormatDate(DateOnly date) =>
        date.ToString("dd/MM/yyyy", PtBrCulture);

    public static string FormatDateTimeBrazil(DateTimeOffset value) =>
        value.ToBrazilTime().ToString("dd/MM/yyyy HH:mm", PtBrCulture);
}

using System.Net.Http.Json;
using System.Text.Json;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Client.Core;

public sealed record ExportedReportFile(
    byte[] Content,
    string ContentType,
    string FileName);

public sealed class ReportsApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<FinancialReportSummaryDto> GetFinancialSummaryAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        CancellationToken ct = default)
    {
        var query = BuildPeriodQuery(startDate, endDate, preset);
        var url = string.IsNullOrEmpty(query)
            ? "reports/financial/summary"
            : $"reports/financial/summary?{query}";

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<FinancialReportSummaryDto>(response, ct);
    }

    public async Task<IReadOnlyList<FinancialClosingRowDto>> GetFinancialClosingsAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        bool onlyDivergent = false,
        CancellationToken ct = default)
    {
        var queryParams = BuildPeriodQueryParams(startDate, endDate, preset);
        if (onlyDivergent)
        {
            queryParams.Add("onlyDivergent=true");
        }

        var url = queryParams.Count == 0
            ? "reports/financial/closings"
            : $"reports/financial/closings?{string.Join("&", queryParams)}";

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<IReadOnlyList<FinancialClosingRowDto>>(response, ct);
    }

    public async Task<PagedFinancialTransactionsDto> GetFinancialTransactionsAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        string? type = null,
        string? paymentMethod = null,
        string? search = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var queryParams = BuildPeriodQueryParams(startDate, endDate, preset);

        if (!string.IsNullOrWhiteSpace(type))
        {
            queryParams.Add($"type={Uri.EscapeDataString(type.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(paymentMethod))
        {
            queryParams.Add($"paymentMethod={Uri.EscapeDataString(paymentMethod.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            queryParams.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        queryParams.Add($"page={Math.Max(1, page)}");
        queryParams.Add($"pageSize={Math.Clamp(pageSize, 1, 100)}");

        var url = $"reports/financial/transactions?{string.Join("&", queryParams)}";

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<PagedFinancialTransactionsDto>(response, ct);
    }

    public async Task<ExportedReportFile> ExportFinancialReportAsync(
        string format,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        bool onlyDivergent = false,
        string? type = null,
        string? paymentMethod = null,
        string? search = null,
        CancellationToken ct = default)
    {
        var normalizedFormat = string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "csv";
        var queryParams = new List<string> { $"format={normalizedFormat}" };
        queryParams.AddRange(BuildPeriodQueryParams(startDate, endDate, preset));

        if (onlyDivergent)
        {
            queryParams.Add("onlyDivergent=true");
        }

        if (!string.IsNullOrWhiteSpace(type))
        {
            queryParams.Add($"type={Uri.EscapeDataString(type.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(paymentMethod))
        {
            queryParams.Add($"paymentMethod={Uri.EscapeDataString(paymentMethod.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            queryParams.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        var url = $"reports/financial/export?{string.Join("&", queryParams)}";
        using var response = await httpClient.GetAsync(url, ct);

        var fallbackStart = (startDate ?? BrazilTime.Today).ToString("yyyy-MM-dd");
        var fallbackEnd = (endDate ?? BrazilTime.Today).ToString("yyyy-MM-dd");
        var fallbackFileName = $"lavaway-financeiro-{fallbackStart}-a-{fallbackEnd}.{normalizedFormat}";
        var fallbackContentType = normalizedFormat == "pdf" ? "application/pdf" : "text/csv;charset=utf-8";

        return await ReadExportedFileAsync(response, fallbackFileName, fallbackContentType, ct);
    }

    public async Task<DailyWashReportDto> GetDailyWashReportAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        string? status = null,
        CancellationToken ct = default)
    {
        var queryParams = BuildPeriodQueryParams(startDate, endDate, preset);
        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParams.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParams.Count == 0
            ? "reports/washes/daily"
            : $"reports/washes/daily?{string.Join("&", queryParams)}";

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<DailyWashReportDto>(response, ct);
    }

    public async Task<DailyWashDayOrdersDto> GetDailyWashDayOrdersAsync(
        DateOnly date,
        string? status = null,
        CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(status)
            ? $"reports/washes/daily/{date:yyyy-MM-dd}/orders"
            : $"reports/washes/daily/{date:yyyy-MM-dd}/orders?status={Uri.EscapeDataString(status.Trim())}";

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<DailyWashDayOrdersDto>(response, ct);
    }

    public async Task<ExportedReportFile> ExportDailyWashReportAsync(
        string format,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        string? status = null,
        CancellationToken ct = default)
    {
        var normalizedFormat = string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "csv";
        var queryParams = new List<string> { $"format={normalizedFormat}" };
        queryParams.AddRange(BuildPeriodQueryParams(startDate, endDate, preset));

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParams.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = $"reports/washes/export?{string.Join("&", queryParams)}";
        using var response = await httpClient.GetAsync(url, ct);

        var fallbackStart = (startDate ?? BrazilTime.Today).ToString("yyyy-MM-dd");
        var fallbackEnd = (endDate ?? BrazilTime.Today).ToString("yyyy-MM-dd");
        var fallbackFileName = $"lavaway-lavagens-{fallbackStart}-a-{fallbackEnd}.{normalizedFormat}";
        var fallbackContentType = normalizedFormat == "pdf" ? "application/pdf" : "text/csv;charset=utf-8";

        return await ReadExportedFileAsync(response, fallbackFileName, fallbackContentType, ct);
    }

    internal static async Task<ExportedReportFile> ReadExportedFileAsync(
        HttpResponseMessage response,
        string fallbackFileName,
        string fallbackContentType,
        CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(errorBody)
                    ? $"Falha na exportação com código {response.StatusCode}."
                    : errorBody,
                null,
                response.StatusCode);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var disposition = response.Content.Headers.ContentDisposition;
        var headerFileName = disposition?.FileNameStar ?? disposition?.FileName;
        var fileName = string.IsNullOrWhiteSpace(headerFileName)
            ? fallbackFileName
            : headerFileName.Trim().Trim('"');

        var contentType = response.Content.Headers.ContentType?.ToString();
        if (string.IsNullOrWhiteSpace(contentType))
        {
            contentType = fallbackContentType;
        }

        return new ExportedReportFile(bytes, contentType, fileName);
    }

    private static string BuildPeriodQuery(DateOnly? startDate, DateOnly? endDate, ReportPeriodPreset? preset) =>
        string.Join("&", BuildPeriodQueryParams(startDate, endDate, preset));

    private static List<string> BuildPeriodQueryParams(DateOnly? startDate, DateOnly? endDate, ReportPeriodPreset? preset)
    {
        var queryParams = new List<string>();
        if (startDate.HasValue)
        {
            queryParams.Add($"startDate={startDate.Value:yyyy-MM-dd}");
        }

        if (endDate.HasValue)
        {
            queryParams.Add($"endDate={endDate.Value:yyyy-MM-dd}");
        }

        if (preset.HasValue)
        {
            queryParams.Add($"preset={preset.Value}");
        }

        return queryParams;
    }

    private static async Task<T> ReadResponseAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            var content = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
            if (content is not null)
            {
                return content;
            }

            throw new InvalidOperationException("Conteúdo da resposta da API está vazio.");
        }

        var errorBody = await response.Content.ReadAsStringAsync(ct);
        throw new HttpRequestException(
            string.IsNullOrWhiteSpace(errorBody)
                ? $"Falha na requisição com código {response.StatusCode}."
                : errorBody,
            null,
            response.StatusCode);
    }
}

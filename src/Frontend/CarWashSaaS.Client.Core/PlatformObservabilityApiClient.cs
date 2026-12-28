using System.Net.Http.Json;
using System.Text.Json;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Client.Core;

public sealed class PlatformObservabilityApiClient(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<PlatformMetricsOverviewDto> GetOverviewAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        Guid? tenantId = null,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>();

        if (from.HasValue)
        {
            queryParams.Add($"from={Uri.EscapeDataString(from.Value.ToString("O"))}");
        }

        if (to.HasValue)
        {
            queryParams.Add($"to={Uri.EscapeDataString(to.Value.ToString("O"))}");
        }

        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            queryParams.Add($"tenantId={tenantId.Value}");
        }

        var url = "platform/metrics/overview";
        if (queryParams.Count > 0)
        {
            url += $"?{string.Join("&", queryParams)}";
        }

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<PlatformMetricsOverviewDto>(response, ct);
    }

    public async Task<IReadOnlyList<PlatformWebhookLogDto>> GetWebhookLogsAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        string? provider = null,
        string? status = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };

        if (from.HasValue)
        {
            queryParams.Add($"from={Uri.EscapeDataString(from.Value.ToString("O"))}");
        }

        if (to.HasValue)
        {
            queryParams.Add($"to={Uri.EscapeDataString(to.Value.ToString("O"))}");
        }

        if (!string.IsNullOrWhiteSpace(provider))
        {
            queryParams.Add($"provider={Uri.EscapeDataString(provider.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParams.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = $"platform/observability/webhooks?{string.Join("&", queryParams)}";
        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<List<PlatformWebhookLogDto>>(response, ct);
    }

    public async Task<IReadOnlyList<PlatformWhatsAppFailureDto>> GetWhatsAppFailuresAsync(
        DateTimeOffset? from = null,
        DateTimeOffset? to = null,
        Guid? tenantId = null,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var queryParams = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };

        if (from.HasValue)
        {
            queryParams.Add($"from={Uri.EscapeDataString(from.Value.ToString("O"))}");
        }

        if (to.HasValue)
        {
            queryParams.Add($"to={Uri.EscapeDataString(to.Value.ToString("O"))}");
        }

        if (tenantId.HasValue && tenantId.Value != Guid.Empty)
        {
            queryParams.Add($"tenantId={tenantId.Value}");
        }

        var url = $"platform/observability/whatsapp-failures?{string.Join("&", queryParams)}";
        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<List<PlatformWhatsAppFailureDto>>(response, ct);
    }

    public async Task<PlatformTenantHealthReportDto> GetTenantHealthReportAsync(
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        TenantHealthRiskLevel? riskLevel = null,
        string? planTier = null,
        string? status = null,
        string? search = null,
        string? sortBy = null,
        string? sortDir = null,
        bool includeCanceled = false,
        CancellationToken ct = default)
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

        if (riskLevel.HasValue)
        {
            queryParams.Add($"riskLevel={riskLevel.Value}");
        }

        if (!string.IsNullOrWhiteSpace(planTier))
        {
            queryParams.Add($"planTier={Uri.EscapeDataString(planTier.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParams.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            queryParams.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(sortBy))
        {
            queryParams.Add($"sortBy={Uri.EscapeDataString(sortBy.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(sortDir))
        {
            queryParams.Add($"sortDir={Uri.EscapeDataString(sortDir.Trim())}");
        }

        if (includeCanceled)
        {
            queryParams.Add("includeCanceled=true");
        }

        var url = queryParams.Count == 0
            ? "platform/reports/tenant-health"
            : $"platform/reports/tenant-health?{string.Join("&", queryParams)}";

        using var response = await httpClient.GetAsync(url, ct);
        return await ReadResponseAsync<PlatformTenantHealthReportDto>(response, ct);
    }

    public async Task<ExportedReportFile> ExportTenantHealthReportAsync(
        string format,
        DateOnly? startDate = null,
        DateOnly? endDate = null,
        ReportPeriodPreset? preset = null,
        TenantHealthRiskLevel? riskLevel = null,
        string? planTier = null,
        string? status = null,
        string? search = null,
        string? sortBy = null,
        string? sortDir = null,
        bool includeCanceled = false,
        CancellationToken ct = default)
    {
        var normalizedFormat = string.Equals(format, "pdf", StringComparison.OrdinalIgnoreCase) ? "pdf" : "csv";
        var queryParams = new List<string> { $"format={normalizedFormat}" };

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

        if (riskLevel.HasValue)
        {
            queryParams.Add($"riskLevel={riskLevel.Value}");
        }

        if (!string.IsNullOrWhiteSpace(planTier))
        {
            queryParams.Add($"planTier={Uri.EscapeDataString(planTier.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParams.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            queryParams.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(sortBy))
        {
            queryParams.Add($"sortBy={Uri.EscapeDataString(sortBy.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(sortDir))
        {
            queryParams.Add($"sortDir={Uri.EscapeDataString(sortDir.Trim())}");
        }

        if (includeCanceled)
        {
            queryParams.Add("includeCanceled=true");
        }

        var url = $"platform/reports/tenant-health/export?{string.Join("&", queryParams)}";
        using var response = await httpClient.GetAsync(url, ct);

        var fallbackStart = (startDate ?? BrazilTime.Today).ToString("yyyy-MM-dd");
        var fallbackEnd = (endDate ?? BrazilTime.Today).ToString("yyyy-MM-dd");
        var fallbackFileName = $"lavaway-saude-tenants-{fallbackStart}-a-{fallbackEnd}.{normalizedFormat}";
        var fallbackContentType = normalizedFormat == "pdf" ? "application/pdf" : "text/csv;charset=utf-8";

        return await ReportsApiClient.ReadExportedFileAsync(response, fallbackFileName, fallbackContentType, ct);
    }

    private static async Task<T> ReadResponseAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        await EnsureSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return result ?? throw new InvalidOperationException("Falha ao desserializar resposta da plataforma.");
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var content = await response.Content.ReadAsStringAsync(ct);
        string? errorMessage = null;

        try
        {
            using var doc = JsonDocument.Parse(content);
            if (doc.RootElement.TryGetProperty("description", out var desc))
            {
                errorMessage = desc.GetString();
            }
            else if (doc.RootElement.TryGetProperty("error", out var err))
            {
                errorMessage = err.GetString();
            }
            else if (doc.RootElement.TryGetProperty("message", out var msg))
            {
                errorMessage = msg.GetString();
            }
        }
        catch
        {
            // fallback
        }

        throw new HttpRequestException(
            errorMessage ?? $"Erro na chamada de observabilidade ({response.StatusCode}): {content}",
            null,
            response.StatusCode);
    }
}

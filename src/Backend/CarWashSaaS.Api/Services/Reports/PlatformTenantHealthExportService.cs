using System.Text.Json;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Services.Reports;

public sealed record PlatformReportExportFile(
    byte[] Bytes,
    string ContentType,
    string FileName);

public sealed record PlatformExportActorContext(
    Guid ActorId,
    string ActorEmail,
    string ActorRole,
    string? IpAddress,
    string? UserAgent);

/// <summary>
/// Orquestra a exportação CSV/PDF do Relatório de Saúde de Tenants da Plataforma com trilha obrigatória em AdministrativeAuditEvent (Fase R4.3b).
/// </summary>
public sealed class PlatformTenantHealthExportService(
    PlatformTenantHealthReportService reportService,
    PlatformTenantHealthCsvGenerator csvGenerator,
    PlatformTenantHealthPdfGenerator pdfGenerator,
    IAuditTrailService auditTrailService)
{
    public const string AuditActionName = "PlatformReports.TenantHealthExported";

    public async Task<Result<PlatformReportExportFile>> ExportAsync(
        string? format,
        PlatformTenantHealthQuery query,
        PlatformExportActorContext actor,
        CancellationToken ct = default)
    {
        var normalizedFormat = format?.Trim().ToLowerInvariant();
        if (normalizedFormat is not ("csv" or "pdf"))
        {
            return Result<PlatformReportExportFile>.Failure(new Error(
                "platform_reports.export.invalid_format",
                "Formato de exportação inválido. Utilize 'csv' ou 'pdf'.",
                ErrorType.Validation));
        }

        var reportResult = await reportService.GetTenantHealthReportAsync(query, ct);
        if (!reportResult.IsSuccess)
        {
            return Result<PlatformReportExportFile>.Failure(reportResult.Error!);
        }

        var report = reportResult.Value!;

        Result<byte[]> fileResult;
        string contentType;
        string extension;

        if (normalizedFormat == "csv")
        {
            fileResult = csvGenerator.GenerateCsv(report);
            contentType = ReportCsvBuilder.ContentType;
            extension = "csv";
        }
        else
        {
            fileResult = pdfGenerator.GeneratePdf(report);
            contentType = "application/pdf";
            extension = "pdf";
        }

        if (!fileResult.IsSuccess)
        {
            return Result<PlatformReportExportFile>.Failure(fileResult.Error!);
        }

        var fileName = $"lavaway-saude-tenants-{report.StartDate:yyyy-MM-dd}-a-{report.EndDate:yyyy-MM-dd}.{extension}";

        await auditTrailService.RecordEventAsync(new RecordAuditEventRequest(
            ActorId: actor.ActorId,
            ActorEmail: actor.ActorEmail,
            ActorRole: actor.ActorRole,
            ActorRealm: "Platform",
            Action: AuditActionName,
            TargetType: "PlatformReport",
            TargetId: fileName,
            TenantId: null,
            IpAddress: actor.IpAddress,
            UserAgent: actor.UserAgent,
            DetailsJson: JsonSerializer.Serialize(new
            {
                Format = normalizedFormat,
                report.StartDate,
                report.EndDate,
                query.RiskLevel,
                query.PlanTier,
                query.Status,
                query.Search,
                query.IncludeCanceled,
                report.TotalTenants,
                report.HighRiskCount,
                report.WarningCount,
                report.MrrAtRisk
            })), ct);

        return Result<PlatformReportExportFile>.Success(new PlatformReportExportFile(
            fileResult.Value!,
            contentType,
            fileName));
    }
}

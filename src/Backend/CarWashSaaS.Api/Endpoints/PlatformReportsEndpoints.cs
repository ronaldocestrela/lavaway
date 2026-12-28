using System.Security.Claims;
using CarWashSaaS.Api.Services;
using CarWashSaaS.Api.Services.Reports;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Shared.Contracts;

namespace CarWashSaaS.Api.Endpoints;

public static class PlatformReportsEndpoints
{
    public static IEndpointRouteBuilder MapPlatformReportsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/platform/reports")
            .RequireAuthorization(PlatformAuthorizationPolicyNames.PlatformReports);

        group.MapGet("/tenant-health", async (
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            TenantHealthRiskLevel? riskLevel,
            string? planTier,
            string? status,
            string? search,
            string? sortBy,
            string? sortDir,
            bool? includeCanceled,
            PlatformTenantHealthReportService service,
            CancellationToken ct) =>
        {
            var query = new PlatformTenantHealthQuery(
                StartDate: startDate,
                EndDate: endDate,
                Preset: preset,
                RiskLevel: riskLevel,
                PlanTier: planTier,
                Status: status,
                Search: search,
                SortBy: sortBy,
                SortDir: sortDir,
                IncludeCanceled: includeCanceled ?? false);

            var result = await service.GetTenantHealthReportAsync(query, ct);

            return result.IsSuccess
                ? Results.Ok(result.Value)
                : MapErrorToResult(result.Error!);
        });

        group.MapGet("/tenant-health/export", async (
            string? format,
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            TenantHealthRiskLevel? riskLevel,
            string? planTier,
            string? status,
            string? search,
            string? sortBy,
            string? sortDir,
            bool? includeCanceled,
            HttpContext httpContext,
            PlatformTenantHealthExportService exportService,
            CancellationToken ct) =>
        {
            var query = new PlatformTenantHealthQuery(
                StartDate: startDate,
                EndDate: endDate,
                Preset: preset,
                RiskLevel: riskLevel,
                PlanTier: planTier,
                Status: status,
                Search: search,
                SortBy: sortBy,
                SortDir: sortDir,
                IncludeCanceled: includeCanceled ?? false);

            var actorIdRaw = httpContext.User.FindFirst("sub")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            Guid.TryParse(actorIdRaw, out var actorId);

            var actorEmail = httpContext.User.FindFirst("email")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.Email)?.Value
                ?? "admin@platform.lavaway";

            var actorRole = httpContext.User.FindFirst("role")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.Role)?.Value
                ?? "PlatformUser";

            var actor = new PlatformExportActorContext(
                ActorId: actorId,
                ActorEmail: actorEmail,
                ActorRole: actorRole,
                IpAddress: httpContext.Connection.RemoteIpAddress?.ToString(),
                UserAgent: httpContext.Request.Headers.UserAgent.ToString());

            var result = await exportService.ExportAsync(format, query, actor, ct);
            if (!result.IsSuccess)
            {
                return MapErrorToResult(result.Error!);
            }

            var file = result.Value!;
            return Results.File(file.Bytes, file.ContentType, file.FileName);
        });

        return app;
    }

    private static IResult MapErrorToResult(Error error) => error.Type switch
    {
        ErrorType.NotFound => Results.NotFound(new { error.Code, error.Description }),
        ErrorType.Validation => Results.BadRequest(new { error.Code, error.Description }),
        ErrorType.Conflict => Results.Conflict(new { error.Code, error.Description }),
        ErrorType.Unauthorized => Results.Problem(error.Description, statusCode: StatusCodes.Status403Forbidden),
        _ => Results.Problem(error.Description, statusCode: StatusCodes.Status500InternalServerError)
    };
}

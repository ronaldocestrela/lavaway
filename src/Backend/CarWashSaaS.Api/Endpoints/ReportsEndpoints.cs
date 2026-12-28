using System.Security.Claims;
using CarWashSaaS.Api.Services.Reports;
using CarWashSaaS.Billing.Application;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using Microsoft.AspNetCore.Authorization;

namespace CarWashSaaS.Api.Endpoints;

public static class ReportsEndpoints
{
    public static IEndpointRouteBuilder MapReportsEndpoints(this IEndpointRouteBuilder app)
    {
        var financialGroup = app.MapGroup("/reports/financial")
            .RequireAuthorization(AuthorizationPolicyNames.ViewOperationalReports);

        financialGroup.MapGet("/summary", async (
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            ClaimsPrincipal user,
            IAuthorizationService authorizationService,
            ICurrentTenantAccessor currentTenantAccessor,
            FinancialReportApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var isManagerialView = await HasManagerialAccessAsync(user, authorizationService);
            var query = new DateRangeQuery(startDate, endDate, preset);
            var result = await service.GetSummaryAsync(tenantId, query, isManagerialView, ct: ct);

            return result.IsSuccess
                ? Results.Ok(result.Value)
                : MapErrorToResult(result.Error!);
        });

        financialGroup.MapGet("/closings", async (
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            bool? onlyDivergent,
            ClaimsPrincipal user,
            IAuthorizationService authorizationService,
            ICurrentTenantAccessor currentTenantAccessor,
            FinancialReportApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var isManagerialView = await HasManagerialAccessAsync(user, authorizationService);
            var query = new DateRangeQuery(startDate, endDate, preset);
            var result = await service.GetClosingsAsync(
                tenantId,
                query,
                onlyDivergent ?? false,
                isManagerialView,
                ct: ct);

            return result.IsSuccess
                ? Results.Ok(result.Value)
                : MapErrorToResult(result.Error!);
        });

        financialGroup.MapGet("/transactions", async (
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            string? type,
            string? paymentMethod,
            string? search,
            int? page,
            int? pageSize,
            ClaimsPrincipal user,
            IAuthorizationService authorizationService,
            ICurrentTenantAccessor currentTenantAccessor,
            FinancialReportApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var isManagerialView = await HasManagerialAccessAsync(user, authorizationService);
            var query = new DateRangeQuery(startDate, endDate, preset);
            var result = await service.GetTransactionsAsync(
                tenantId,
                query,
                isManagerialView,
                type,
                paymentMethod,
                search,
                page ?? 1,
                pageSize ?? 20,
                ct: ct);

            return result.IsSuccess
                ? Results.Ok(result.Value)
                : MapErrorToResult(result.Error!);
        });

        financialGroup.MapGet("/export", async (
            string? format,
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            bool? onlyDivergent,
            string? type,
            string? paymentMethod,
            string? search,
            ICurrentTenantAccessor currentTenantAccessor,
            FinancialReportApplicationService service,
            ITenantStoreProfileLookup storeProfileLookup,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var normalizedFormat = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
            if (normalizedFormat is not ("csv" or "pdf"))
            {
                return Results.BadRequest(new
                {
                    Code = "Reports.InvalidExportFormat",
                    Description = "Formato de exportação inválido. Utilize 'csv' ou 'pdf'."
                });
            }

            var query = new DateRangeQuery(startDate, endDate, preset);

            var summaryResult = await service.GetSummaryAsync(tenantId, query, isManagerialView: true, ct: ct);
            if (!summaryResult.IsSuccess)
            {
                return MapErrorToResult(summaryResult.Error!);
            }

            var closingsResult = await service.GetClosingsAsync(
                tenantId,
                query,
                onlyDivergent ?? false,
                isManagerialView: true,
                ct: ct);
            if (!closingsResult.IsSuccess)
            {
                return MapErrorToResult(closingsResult.Error!);
            }

            var transactionsResult = await service.GetTransactionsForExportAsync(
                tenantId,
                query,
                type,
                paymentMethod,
                search,
                ct: ct);
            if (!transactionsResult.IsSuccess)
            {
                return MapErrorToResult(transactionsResult.Error!);
            }

            var storeProfileResult = await storeProfileLookup.GetProfileAsync(tenantId, ct);
            var storeProfile = storeProfileResult.IsSuccess ? storeProfileResult.Value : null;

            var summary = summaryResult.Value!;
            var fileName = $"lavaway-financeiro-{summary.StartDate:yyyy-MM-dd}-a-{summary.EndDate:yyyy-MM-dd}.{normalizedFormat}";

            if (normalizedFormat == "pdf")
            {
                var pdfBytes = FinancialReportPdfGenerator.Generate(
                    summary,
                    closingsResult.Value!,
                    transactionsResult.Value!,
                    storeProfile);
                return Results.File(pdfBytes, FinancialReportPdfGenerator.ContentType, fileName);
            }

            var csvBytes = FinancialReportCsvGenerator.Generate(
                summary,
                closingsResult.Value!,
                transactionsResult.Value!,
                storeProfile);
            return Results.File(csvBytes, ReportCsvBuilder.ContentType, fileName);
        }).RequireAuthorization(AuthorizationPolicyNames.ExportReports);

        var washesGroup = app.MapGroup("/reports/washes")
            .RequireAuthorization(AuthorizationPolicyNames.ViewOperationalReports);

        washesGroup.MapGet("/daily", async (
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            string? status,
            ICurrentTenantAccessor currentTenantAccessor,
            DailyWashReportApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var query = new DateRangeQuery(startDate, endDate, preset);
            var result = await service.GetDailyReportAsync(tenantId, query, status, ct: ct);

            return result.IsSuccess
                ? Results.Ok(result.Value)
                : MapErrorToResult(result.Error!);
        });

        washesGroup.MapGet("/daily/{date}/orders", async (
            DateOnly date,
            string? status,
            ICurrentTenantAccessor currentTenantAccessor,
            DailyWashReportApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var result = await service.GetDayOrdersAsync(tenantId, date, status, ct);

            return result.IsSuccess
                ? Results.Ok(result.Value)
                : MapErrorToResult(result.Error!);
        });

        washesGroup.MapGet("/export", async (
            string? format,
            DateOnly? startDate,
            DateOnly? endDate,
            ReportPeriodPreset? preset,
            string? status,
            ICurrentTenantAccessor currentTenantAccessor,
            DailyWashReportApplicationService service,
            ITenantStoreProfileLookup storeProfileLookup,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var normalizedFormat = string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant();
            if (normalizedFormat is not ("csv" or "pdf"))
            {
                return Results.BadRequest(new
                {
                    Code = "Reports.InvalidExportFormat",
                    Description = "Formato de exportação inválido. Utilize 'csv' ou 'pdf'."
                });
            }

            var query = new DateRangeQuery(startDate, endDate, preset);
            var reportResult = await service.GetDailyReportAsync(tenantId, query, status, ct: ct);
            if (!reportResult.IsSuccess)
            {
                return MapErrorToResult(reportResult.Error!);
            }

            var storeProfileResult = await storeProfileLookup.GetProfileAsync(tenantId, ct);
            var storeProfile = storeProfileResult.IsSuccess ? storeProfileResult.Value : null;

            var report = reportResult.Value!;
            var fileName = $"lavaway-lavagens-{report.StartDate:yyyy-MM-dd}-a-{report.EndDate:yyyy-MM-dd}.{normalizedFormat}";

            if (normalizedFormat == "pdf")
            {
                var pdfBytes = DailyWashReportPdfGenerator.Generate(report, storeProfile);
                return Results.File(pdfBytes, DailyWashReportPdfGenerator.ContentType, fileName);
            }

            var csvBytes = DailyWashReportCsvGenerator.Generate(report, storeProfile);
            return Results.File(csvBytes, ReportCsvBuilder.ContentType, fileName);
        }).RequireAuthorization(AuthorizationPolicyNames.ExportReports);

        return app;
    }

    private static async Task<bool> HasManagerialAccessAsync(
        ClaimsPrincipal user,
        IAuthorizationService authorizationService)
    {
        var authResult = await authorizationService.AuthorizeAsync(
            user,
            resource: null,
            AuthorizationPolicyNames.ViewFinancialReports);
        return authResult.Succeeded;
    }

    private static IResult MapErrorToResult(Error error) => error.Type switch
    {
        ErrorType.NotFound => Results.NotFound(new { error.Code, error.Description }),
        ErrorType.Validation => Results.BadRequest(new { error.Code, error.Description }),
        ErrorType.Conflict => Results.Conflict(new { error.Code, error.Description }),
        ErrorType.Unauthorized => Results.Problem(error.Description, statusCode: StatusCodes.Status403Forbidden),
        _ => Results.Problem(error.Description, statusCode: StatusCodes.Status400BadRequest)
    };
}

using System.Security.Claims;
using CarWashSaaS.Billing.Application;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Shared.Contracts;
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

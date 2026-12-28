using CarWashSaaS.Api.Services;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Application;
using CarWashSaaS.Tenants.Domain;
using CarWashSaaS.Tenants.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace CarWashSaaS.Api.Endpoints;

public static class TenantEndpoints
{
    public static IEndpointRouteBuilder MapTenantEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/tenants");

        group.MapGet("/profile", async (ICurrentTenantAccessor currentTenantAccessor, StoreProfileApplicationService service) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var result = await service.GetAsync(tenantId);
            return result.IsSuccess ? Results.Ok(ToDto(result.Value!)) : result.Error!.Type switch
            {
                ErrorType.NotFound => Results.NotFound(new { result.Error.Code, result.Error.Description }),
                ErrorType.Validation => Results.BadRequest(new { result.Error.Code, result.Error.Description }),
                _ => Results.Problem(result.Error.Description, statusCode: StatusCodes.Status400BadRequest)
            };
        }).RequireAuthorization();

        group.MapPost("/profile", async (CreateStoreProfileRequest request, ICurrentTenantAccessor currentTenantAccessor, StoreProfileApplicationService service) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var command = new CreateStoreProfileCommand(
                request.LegalName,
                request.TradeName,
                request.Cnpj,
                request.Phone,
                request.Street,
                request.City,
                request.State,
                request.PostalCode,
                request.LogoUrl,
                request.BrandPrimaryColor,
                request.BrandSecondaryColor,
                request.InspectionPhotoRetentionDays);

            var result = await service.CreateAsync(tenantId, command);
            return result.IsSuccess ? Results.Created("/tenants/profile", ToDto(result.Value!)) : result.Error!.Type switch
            {
                ErrorType.Validation => Results.BadRequest(new { result.Error.Code, result.Error.Description }),
                ErrorType.Conflict => Results.Conflict(new { result.Error.Code, result.Error.Description }),
                _ => Results.Problem(result.Error.Description, statusCode: StatusCodes.Status400BadRequest)
            };
        }).RequireAuthorization(AuthorizationPolicyNames.Administrator);

        group.MapPut("/profile", async (UpdateStoreProfileRequest request, ICurrentTenantAccessor currentTenantAccessor, StoreProfileApplicationService service) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var command = new UpdateStoreProfileCommand(
                request.LegalName,
                request.TradeName,
                request.Cnpj,
                request.Phone,
                request.Street,
                request.City,
                request.State,
                request.PostalCode,
                request.LogoUrl,
                request.BrandPrimaryColor,
                request.BrandSecondaryColor,
                request.InspectionPhotoRetentionDays);

            var result = await service.UpdateAsync(tenantId, command);
            return result.IsSuccess ? Results.Ok(ToDto(result.Value!)) : result.Error!.Type switch
            {
                ErrorType.NotFound => Results.NotFound(new { result.Error.Code, result.Error.Description }),
                ErrorType.Validation => Results.BadRequest(new { result.Error.Code, result.Error.Description }),
                _ => Results.Problem(result.Error.Description, statusCode: StatusCodes.Status400BadRequest)
            };
        }).RequireAuthorization(AuthorizationPolicyNames.Administrator);

        group.MapPost("/profile/logo", async (
            HttpRequest request,
            ICurrentTenantAccessor currentTenantAccessor,
            StoreProfileApplicationService service,
            TenantBrandingStorageService storageService,
            IBackgroundQueue backgroundQueue,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { code = "store_profile.form.invalid", description = "Multipart form data is required." });
            }

            var form = await request.ReadFormAsync(ct);
            var logoFile = form.Files.GetFile("logoFile") ?? form.Files.FirstOrDefault();

            if (logoFile is null || logoFile.Length == 0)
            {
                return Results.BadRequest(new { code = "store_profile.logo.required", description = "A logo file is required." });
            }

            var brandPrimaryColor = form["brandPrimaryColor"].ToString();
            var brandSecondaryColor = form["brandSecondaryColor"].ToString();

            var profileResult = await service.GetAsync(tenantId, ct);
            if (!profileResult.IsSuccess)
            {
                return profileResult.Error!.Type switch
                {
                    ErrorType.NotFound => Results.NotFound(new { profileResult.Error.Code, profileResult.Error.Description }),
                    ErrorType.Validation => Results.BadRequest(new { profileResult.Error.Code, profileResult.Error.Description }),
                    _ => Results.Problem(profileResult.Error.Description, statusCode: StatusCodes.Status400BadRequest)
                };
            }

            var existingProfile = profileResult.Value!;
            await using var logoStream = logoFile.OpenReadStream();
            var savedLogoResult = await storageService.SaveLogoAsync(tenantId, logoFile.FileName, logoFile.Length, logoStream, ct);
            if (!savedLogoResult.IsSuccess)
            {
                return Results.BadRequest(new { savedLogoResult.Error!.Code, savedLogoResult.Error.Description });
            }

            var updatedCommand = new UpdateStoreProfileCommand(
                existingProfile.LegalName,
                existingProfile.TradeName,
                existingProfile.Cnpj,
                existingProfile.Phone,
                existingProfile.Street,
                existingProfile.City,
                existingProfile.State,
                existingProfile.PostalCode,
                savedLogoResult.Value,
                string.IsNullOrWhiteSpace(brandPrimaryColor) ? existingProfile.BrandPrimaryColor : brandPrimaryColor,
                string.IsNullOrWhiteSpace(brandSecondaryColor) ? existingProfile.BrandSecondaryColor : brandSecondaryColor,
                existingProfile.InspectionPhotoRetentionDays);

            var updateResult = await service.UpdateAsync(tenantId, updatedCommand, ct);
            if (!updateResult.IsSuccess)
            {
                return updateResult.Error!.Type switch
                {
                    ErrorType.NotFound => Results.NotFound(new { updateResult.Error.Code, updateResult.Error.Description }),
                    ErrorType.Validation => Results.BadRequest(new { updateResult.Error.Code, updateResult.Error.Description }),
                    _ => Results.Problem(updateResult.Error.Description, statusCode: StatusCodes.Status400BadRequest)
                };
            }

            await backgroundQueue.EnqueueAsync(
                new TenantQueueMessage(tenantId, TenantBrandingAuditQueueHandler.EventName, savedLogoResult.Value!), ct);

            return Results.Ok(ToDto(updateResult.Value!));
        }).RequireAuthorization(AuthorizationPolicyNames.Administrator);

        group.MapGet("/profile/logo/{fileName}", async (
            string fileName,
            TenantsDbContext dbContext,
            TenantBrandingStorageService storageService,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(fileName))
            {
                return Results.NotFound();
            }

            var safeFileName = Path.GetFileName(fileName);
            var expectedPath = $"/tenants/profile/logo/{safeFileName}";
            var profile = await dbContext.StoreProfiles
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.LogoUrl == expectedPath, ct);

            if (profile is null)
            {
                return Results.NotFound();
            }

            var logo = await storageService.GetLogoAsync(profile.TenantId, safeFileName, ct);
            return logo is null
                ? Results.NotFound()
                : Results.File(logo.Content, logo.ContentType);
        }).AllowAnonymous();

        group.MapGet("/{tenantId:guid}/public/logo", async (
            Guid tenantId,
            CarWashSaaS.Shared.Configuration.CurrentTenantAccessor currentTenantAccessor,
            StoreProfileApplicationService service,
            TenantBrandingStorageService storageService,
            CancellationToken ct) =>
        {
            if (tenantId == Guid.Empty)
            {
                return Results.NotFound();
            }

            currentTenantAccessor.SetTenant(tenantId);
            var profileResult = await service.GetAsync(tenantId, ct);
            if (!profileResult.IsSuccess || string.IsNullOrWhiteSpace(profileResult.Value!.LogoUrl))
            {
                return Results.NotFound();
            }

            var logoUrl = profileResult.Value.LogoUrl;
            if (!logoUrl.StartsWith("/tenants/profile/logo/", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Redirect(logoUrl);
            }

            var fileName = Path.GetFileName(logoUrl);
            var logo = await storageService.GetLogoAsync(tenantId, fileName, ct);
            return logo is null
                ? Results.NotFound()
                : Results.File(logo.Content, logo.ContentType);
        }).AllowAnonymous();

        group.MapGet("/operating-hours", async (
            ICurrentTenantAccessor currentTenantAccessor,
            StoreOperatingHoursApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var result = await service.GetOperatingHoursAsync(tenantId, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Results.BadRequest(new { result.Error!.Code, result.Error.Description });
        }).RequireAuthorization();

        group.MapPut("/operating-hours", async (
            UpdateOperatingHoursRequest request,
            ICurrentTenantAccessor currentTenantAccessor,
            StoreOperatingHoursApplicationService service,
            CancellationToken ct) =>
        {
            if (currentTenantAccessor.TenantId is not Guid tenantId)
            {
                return Results.Problem("A valid tenant is required.", statusCode: StatusCodes.Status403Forbidden);
            }

            var result = await service.UpdateOperatingHoursAsync(tenantId, request, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Results.BadRequest(new { result.Error!.Code, result.Error.Description });
        }).RequireAuthorization(AuthorizationPolicyNames.Administrator);

        return app;
    }

    private static StoreProfileDto ToDto(StoreProfile profile) => new(
        profile.Id,
        profile.TenantId,
        profile.LegalName,
        profile.TradeName,
        profile.Cnpj,
        profile.Phone,
        profile.Street,
        profile.City,
        profile.State,
        profile.PostalCode,
        profile.LogoUrl,
        profile.BrandPrimaryColor,
        profile.BrandSecondaryColor,
        profile.InspectionPhotoRetentionDays);
}


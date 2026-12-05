using CarWashSaaS.Billing.Application;
using CarWashSaaS.Billing.Domain;
using CarWashSaaS.Identity.Application;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Shared.Configuration;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.Tenants.Application;
using CarWashSaaS.Tenants.Domain;

namespace CarWashSaaS.Api.Services;

public sealed class TenantOnboardingService(
    ITenantRepository tenantRepository,
    IIdentityUserRepository userRepository,
    ITenantSaasSubscriptionRepository subscriptionRepository,
    ITokenService tokenService,
    IRefreshTokenRepository refreshTokenRepository,
    ICurrentTenantAccessor? currentTenantAccessor = null,
    IAuditTrailService? auditTrailService = null,
    ITenantQuotaUsageRepository? quotaUsageRepository = null)
{
    public async Task<Result<AuthTokenResponse>> RegisterAsync(
        RegisterTenantRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.StoreName))
        {
            return Result<AuthTokenResponse>.Failure(new Error("onboarding.store_name.required", "O nome do lava-jato ou estética é obrigatório.", ErrorType.Validation));
        }

        if (string.IsNullOrWhiteSpace(request.Email))
        {
            return Result<AuthTokenResponse>.Failure(new Error("onboarding.email.required", "O e-mail de acesso é obrigatório.", ErrorType.Validation));
        }

        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 6)
        {
            return Result<AuthTokenResponse>.Failure(new Error("onboarding.password.invalid", "A senha deve conter pelo menos 6 caracteres.", ErrorType.Validation));
        }

        if (string.IsNullOrWhiteSpace(request.Phone))
        {
            return Result<AuthTokenResponse>.Failure(new Error("onboarding.phone.required", "O número de WhatsApp com DDD é obrigatório.", ErrorType.Validation));
        }

        if (!request.AcceptedTermsAndDpa)
        {
            return Result<AuthTokenResponse>.Failure(new Error("onboarding.terms_and_dpa.required", "É obrigatório aceitar os Termos de Uso e o Acordo de Processamento de Dados (DPA) para criar sua conta.", ErrorType.Validation));
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        var existingUser = await userRepository.FindByEmailAsync(normalizedEmail, ct);
        if (existingUser is not null)
        {
            return Result<AuthTokenResponse>.Failure(new Error("onboarding.email.duplicate", "Já existe uma conta cadastrada com este e-mail.", ErrorType.Conflict));
        }

        var tenantResult = Tenant.Create(request.StoreName.Trim(), TenantStatus.Trial);
        if (!tenantResult.IsSuccess)
        {
            return Result<AuthTokenResponse>.Failure(tenantResult.Error!);
        }

        var tenant = tenantResult.Value!;
        if (currentTenantAccessor is CurrentTenantAccessor mutableAccessor)
        {
            mutableAccessor.SetTenant(tenant.Id);
        }

        // Create the admin user first so that any validation error or concurrent duplicate-email conflict
        // aborts before any Tenant, Subscription, or QuotaUsage rows are written.
        var createUserResult = await userRepository.CreateUserAsync(
            tenant.Id,
            normalizedEmail,
            request.Password,
            ShopRole.Administrator,
            ct);

        if (!createUserResult.IsSuccess)
        {
            return Result<AuthTokenResponse>.Failure(createUserResult.Error!);
        }

        var adminUser = createUserResult.Value!;

        try
        {
            await tenantRepository.AddAsync(tenant, ct);

            var subscriptionResult = TenantSaasSubscription.CreateTrial(
                tenant.Id,
                endsAt: tenant.TrialEndsAtUtc,
                defaultTier: request.PlanTier);

            if (subscriptionResult.IsSuccess && subscriptionResult.Value is not null)
            {
                await subscriptionRepository.AddAsync(subscriptionResult.Value, ct);

                if (quotaUsageRepository is not null)
                {
                    var quotaUsageResult = TenantQuotaUsage.CreateForCycle(
                        tenant.Id,
                        subscriptionResult.Value.CurrentPeriodStartUtc,
                        subscriptionResult.Value.CurrentPeriodEndUtc);

                    if (quotaUsageResult.IsSuccess && quotaUsageResult.Value is not null)
                    {
                        await quotaUsageRepository.AddAsync(quotaUsageResult.Value, ct);
                    }
                }

                await subscriptionRepository.SaveChangesAsync(ct);
            }
        }
        catch
        {
            // Compensating rollback: remove the newly created admin user so the lead can retry cleanly
            // without hitting a duplicate-email conflict.
            try
            {
                await userRepository.DeleteUserAsync(adminUser.Id, CancellationToken.None);
            }
            catch
            {
                // Best-effort compensation; preserve the original exception.
            }

            throw;
        }

        var permissions = ShopRolePermissions.GetPermissions(ShopRole.Administrator);
        var accessToken = tokenService.GenerateAccessToken(
            adminUser.Id,
            adminUser.Email,
            tenant.Id,
            ShopRole.Administrator,
            permissions);

        var refreshTokenString = tokenService.GenerateRefreshToken();
        var refreshTokenHash = tokenService.HashToken(refreshTokenString);
        var refreshTokenResult = RefreshToken.Create(
            tenant.Id,
            adminUser.Id,
            refreshTokenHash,
            DateTimeOffset.UtcNow.AddDays(7));

        if (refreshTokenResult.IsSuccess && refreshTokenResult.Value is not null)
        {
            await refreshTokenRepository.AddAsync(refreshTokenResult.Value, ct);
        }

        if (auditTrailService is not null)
        {
            await auditTrailService.RecordEventAsync(new RecordAuditEventRequest(
                ActorId: adminUser.Id,
                ActorEmail: adminUser.Email,
                ActorRole: ShopRole.Administrator.ToString(),
                ActorRealm: "Tenant",
                Action: "Tenant.TermsAndDpaAccepted",
                TargetType: "Tenant",
                TargetId: tenant.Id.ToString(),
                TenantId: tenant.Id,
                DetailsJson: "{\"termsVersion\":\"v1.0-2026\",\"dpaVersion\":\"v1.0-2026\",\"basis\":\"LGPD_Art39\"}"), ct);
        }

        return Result<AuthTokenResponse>.Success(new AuthTokenResponse(
            accessToken.Token,
            refreshTokenString,
            accessToken.ExpiresInSeconds,
            "Bearer",
            adminUser.Id,
            adminUser.Email,
            tenant.Id,
            ShopRole.Administrator.ToString(),
            permissions.Select(p => p.ToString()).ToArray()));
    }
}

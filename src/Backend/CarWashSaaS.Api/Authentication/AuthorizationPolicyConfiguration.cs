using System.Security.Claims;
using CarWashSaaS.Identity.Domain;
using Microsoft.AspNetCore.Authorization;

namespace CarWashSaaS.Api.Authentication;

public static class AuthorizationPolicyConfiguration
{
    public static void ConfigurePolicies(AuthorizationOptions options)
    {
        options.AddPolicy(AuthorizationPolicyNames.Administrator,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.ConfigureStore)));

        options.AddPolicy(AuthorizationPolicyNames.Receptionist,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.CreateWorkOrders) ||
                HasShopPermission(ctx.User, ShopPermission.ManageCashier) ||
                HasShopPermission(ctx.User, ShopPermission.ManageWorkOrders)));

        options.AddPolicy(AuthorizationPolicyNames.Operator,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.UpdateWorkOrderStatus)));

        options.AddPolicy(AuthorizationPolicyNames.CreateWorkOrders,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.CreateWorkOrders) ||
                HasShopPermission(ctx.User, ShopPermission.ManageWorkOrders)));

        options.AddPolicy(AuthorizationPolicyNames.ViewCustomers,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.ViewCustomers) ||
                HasShopPermission(ctx.User, ShopPermission.ManageCustomers)));

        options.AddPolicy(AuthorizationPolicyNames.UpdateWorkOrderStatus,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.UpdateWorkOrderStatus) ||
                HasShopPermission(ctx.User, ShopPermission.ManageWorkOrders)));

        options.AddPolicy(AuthorizationPolicyNames.ManageRoles,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.ManageRoles) ||
                HasShopPermission(ctx.User, ShopPermission.ManageUsers)));

        options.AddPolicy(AuthorizationPolicyNames.ManageCashier,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.ManageCashier)));

        options.AddPolicy(AuthorizationPolicyNames.ManageServices,
            policy => policy.RequireAssertion(ctx =>
                ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                HasShopPermission(ctx.User, ShopPermission.ManageServices)));

        // Segmented Shop Report Policies (Fase R1.2):
        // - ViewReports: base access to /reports hub & own production/commissions (Admin, Receptionist, Operator, or ViewReports claim).
        // - ViewOperationalReports: operational movements & recent closings (Admin, Receptionist, ConfigureStore, or ViewReports + ManageCashier).
        // - ViewFinancialReports: full managerial financial report, comparisons, commissions & net result (Admin or ConfigureStore).
        // - ExportReports: CSV/PDF report exports (Admin or ConfigureStore).
        options.AddPolicy(AuthorizationPolicyNames.ViewReports,
            policy => policy.RequireAuthenticatedUser().RequireAssertion(ctx =>
                !IsPlatformRealm(ctx.User) && (
                    ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                    ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                    ctx.User.IsInRole(ShopRole.Operator.ToString()) ||
                    HasShopPermission(ctx.User, ShopPermission.ViewReports) ||
                    HasShopPermission(ctx.User, ShopPermission.ConfigureStore))));

        options.AddPolicy(AuthorizationPolicyNames.ViewOperationalReports,
            policy => policy.RequireAuthenticatedUser().RequireAssertion(ctx =>
                !IsPlatformRealm(ctx.User) && (
                    ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                    ctx.User.IsInRole(ShopRole.Receptionist.ToString()) ||
                    HasShopPermission(ctx.User, ShopPermission.ConfigureStore) ||
                    (HasShopPermission(ctx.User, ShopPermission.ViewReports) &&
                     HasShopPermission(ctx.User, ShopPermission.ManageCashier)))));

        options.AddPolicy(AuthorizationPolicyNames.ViewFinancialReports,
            policy => policy.RequireAuthenticatedUser().RequireAssertion(ctx =>
                !IsPlatformRealm(ctx.User) && (
                    ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                    HasShopPermission(ctx.User, ShopPermission.ConfigureStore))));

        options.AddPolicy(AuthorizationPolicyNames.ExportReports,
            policy => policy.RequireAuthenticatedUser().RequireAssertion(ctx =>
                !IsPlatformRealm(ctx.User) && (
                    ctx.User.IsInRole(ShopRole.Administrator.ToString()) ||
                    HasShopPermission(ctx.User, ShopPermission.ConfigureStore))));

        options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformSuperAdmin,
            policy => policy.RequireRole(PlatformRole.SuperAdmin.ToString()));
        options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformSupport,
            policy => policy.RequireRole(PlatformRole.PlatformSupport.ToString(), PlatformRole.SuperAdmin.ToString()));
        options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformBillingAdmin,
            policy => policy.RequireRole(PlatformRole.PlatformBillingAdmin.ToString(), PlatformRole.SuperAdmin.ToString()));
        options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformAuditor,
            policy => policy.RequireRole(PlatformRole.PlatformAuditor.ToString(), PlatformRole.SuperAdmin.ToString()));
        options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformUser,
            policy => policy.RequireRole(
                PlatformRole.SuperAdmin.ToString(),
                PlatformRole.PlatformSupport.ToString(),
                PlatformRole.PlatformBillingAdmin.ToString(),
                PlatformRole.PlatformAuditor.ToString()));

        // Platform Reports Policy (Fase R1.2):
        // Grants access to platform roles carrying PlatformPermission.ViewSystemMetrics
        // (SuperAdmin, PlatformSupport, PlatformBillingAdmin, PlatformAuditor) or explicit platform_permission claim.
        options.AddPolicy(PlatformAuthorizationPolicyNames.PlatformReports,
            policy => policy.RequireAuthenticatedUser().RequireAssertion(ctx =>
                (ctx.User.IsInRole(PlatformRole.SuperAdmin.ToString()) && PlatformRolePermissions.CanViewPlatformReports(PlatformRole.SuperAdmin)) ||
                (ctx.User.IsInRole(PlatformRole.PlatformSupport.ToString()) && PlatformRolePermissions.CanViewPlatformReports(PlatformRole.PlatformSupport)) ||
                (ctx.User.IsInRole(PlatformRole.PlatformBillingAdmin.ToString()) && PlatformRolePermissions.CanViewPlatformReports(PlatformRole.PlatformBillingAdmin)) ||
                (ctx.User.IsInRole(PlatformRole.PlatformAuditor.ToString()) && PlatformRolePermissions.CanViewPlatformReports(PlatformRole.PlatformAuditor)) ||
                ctx.User.HasClaim("platform_permission", nameof(PlatformPermission.ViewSystemMetrics))));

        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
    }

    private static bool HasShopPermission(ClaimsPrincipal user, ShopPermission permission) =>
        user.HasClaim("permission", permission.ToString());

    private static bool IsPlatformRealm(ClaimsPrincipal user) =>
        user.HasClaim("user_realm", "Platform");
}

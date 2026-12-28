using System.Security.Claims;
using CarWashSaaS.Api.Authentication;
using CarWashSaaS.Identity.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace CarWashSaaS.IntegrationTests;

public sealed class ReportsAuthorizationPolicyTests
{
    private static IAuthorizationService BuildAuthorizationService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthorizationPolicyConfiguration.ConfigurePolicies);
        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    private static ClaimsPrincipal CreateShopUser(string roleName, params ShopPermission[] permissions)
    {
        var claims = new List<Claim>
        {
            new("sub", Guid.NewGuid().ToString()),
            new("tenant_id", Guid.NewGuid().ToString()),
            new("role", roleName),
            new(ClaimTypes.Role, roleName)
        };

        foreach (var permission in permissions)
        {
            claims.Add(new Claim("permission", permission.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "TestJwt", nameType: "sub", roleType: "role"));
    }

    private static ClaimsPrincipal CreatePlatformUser(string roleName, params PlatformPermission[] permissions)
    {
        var claims = new List<Claim>
        {
            new("sub", Guid.NewGuid().ToString()),
            new("user_realm", "Platform"),
            new("is_platform_admin", "true"),
            new("role", roleName),
            new(ClaimTypes.Role, roleName)
        };

        foreach (var permission in permissions)
        {
            claims.Add(new Claim("platform_permission", permission.ToString()));
            claims.Add(new Claim("permission", permission.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType: "TestJwt", nameType: "sub", roleType: "role"));
    }

    [Theory]
    [InlineData(ShopRole.Administrator, AuthorizationPolicyNames.ViewReports, true)]
    [InlineData(ShopRole.Administrator, AuthorizationPolicyNames.ViewOperationalReports, true)]
    [InlineData(ShopRole.Administrator, AuthorizationPolicyNames.ViewFinancialReports, true)]
    [InlineData(ShopRole.Administrator, AuthorizationPolicyNames.ExportReports, true)]
    [InlineData(ShopRole.Administrator, PlatformAuthorizationPolicyNames.PlatformReports, false)]
    [InlineData(ShopRole.Receptionist, AuthorizationPolicyNames.ViewReports, true)]
    [InlineData(ShopRole.Receptionist, AuthorizationPolicyNames.ViewOperationalReports, true)]
    [InlineData(ShopRole.Receptionist, AuthorizationPolicyNames.ViewFinancialReports, false)]
    [InlineData(ShopRole.Receptionist, AuthorizationPolicyNames.ExportReports, false)]
    [InlineData(ShopRole.Receptionist, PlatformAuthorizationPolicyNames.PlatformReports, false)]
    [InlineData(ShopRole.Operator, AuthorizationPolicyNames.ViewReports, true)]
    [InlineData(ShopRole.Operator, AuthorizationPolicyNames.ViewOperationalReports, false)]
    [InlineData(ShopRole.Operator, AuthorizationPolicyNames.ViewFinancialReports, false)]
    [InlineData(ShopRole.Operator, AuthorizationPolicyNames.ExportReports, false)]
    [InlineData(ShopRole.Operator, PlatformAuthorizationPolicyNames.PlatformReports, false)]
    public async Task BuiltInShopRoles_ShouldMatchSegmentedReportPolicyMatrix(
        ShopRole role,
        string policyName,
        bool expectedAllowed)
    {
        var authService = BuildAuthorizationService();
        var permissions = ShopRolePermissions.GetPermissions(role).ToArray();
        var user = CreateShopUser(role.ToString(), permissions);

        var result = await authService.AuthorizeAsync(user, policyName);

        Assert.Equal(expectedAllowed, result.Succeeded);
    }

    [Theory]
    [InlineData(AuthorizationPolicyNames.ViewReports, true)]
    [InlineData(AuthorizationPolicyNames.ViewOperationalReports, true)]
    [InlineData(AuthorizationPolicyNames.ViewFinancialReports, true)]
    [InlineData(AuthorizationPolicyNames.ExportReports, true)]
    [InlineData(PlatformAuthorizationPolicyNames.PlatformReports, false)]
    public async Task CustomRole_WithConfigureStoreAndViewReports_ShouldHaveFullShopReportAccess(
        string policyName,
        bool expectedAllowed)
    {
        var authService = BuildAuthorizationService();
        var user = CreateShopUser("GerenteGeral", ShopPermission.ConfigureStore, ShopPermission.ViewReports);

        var result = await authService.AuthorizeAsync(user, policyName);

        Assert.Equal(expectedAllowed, result.Succeeded);
    }

    [Theory]
    [InlineData(AuthorizationPolicyNames.ViewReports, true)]
    [InlineData(AuthorizationPolicyNames.ViewOperationalReports, true)]
    [InlineData(AuthorizationPolicyNames.ViewFinancialReports, false)]
    [InlineData(AuthorizationPolicyNames.ExportReports, false)]
    [InlineData(PlatformAuthorizationPolicyNames.PlatformReports, false)]
    public async Task CustomRole_WithViewReportsAndManageCashier_ShouldHaveOperationalReportAccessOnly(
        string policyName,
        bool expectedAllowed)
    {
        var authService = BuildAuthorizationService();
        var user = CreateShopUser("CaixaLider", ShopPermission.ViewReports, ShopPermission.ManageCashier);

        var result = await authService.AuthorizeAsync(user, policyName);

        Assert.Equal(expectedAllowed, result.Succeeded);
    }

    [Theory]
    [InlineData(AuthorizationPolicyNames.ViewReports, true)]
    [InlineData(AuthorizationPolicyNames.ViewOperationalReports, false)]
    [InlineData(AuthorizationPolicyNames.ViewFinancialReports, false)]
    [InlineData(AuthorizationPolicyNames.ExportReports, false)]
    [InlineData(PlatformAuthorizationPolicyNames.PlatformReports, false)]
    public async Task CustomRole_WithOnlyViewReports_ShouldHaveBaseReportAccessOnly(
        string policyName,
        bool expectedAllowed)
    {
        var authService = BuildAuthorizationService();
        var user = CreateShopUser("PolidorSenior", ShopPermission.ViewReports);

        var result = await authService.AuthorizeAsync(user, policyName);

        Assert.Equal(expectedAllowed, result.Succeeded);
    }

    [Theory]
    [InlineData(AuthorizationPolicyNames.ViewReports)]
    [InlineData(AuthorizationPolicyNames.ViewOperationalReports)]
    [InlineData(AuthorizationPolicyNames.ViewFinancialReports)]
    [InlineData(AuthorizationPolicyNames.ExportReports)]
    [InlineData(PlatformAuthorizationPolicyNames.PlatformReports)]
    public async Task CustomRole_WithoutViewReportsOrConfigureStore_ShouldBeDeniedAllReportPolicies(string policyName)
    {
        var authService = BuildAuthorizationService();
        var user = CreateShopUser("AtendenteSemRelatorios", ShopPermission.ManageCashier, ShopPermission.ViewCustomers);

        var result = await authService.AuthorizeAsync(user, policyName);

        Assert.False(result.Succeeded);
    }

    [Theory]
    [InlineData(PlatformRole.SuperAdmin)]
    [InlineData(PlatformRole.PlatformSupport)]
    [InlineData(PlatformRole.PlatformBillingAdmin)]
    [InlineData(PlatformRole.PlatformAuditor)]
    public async Task PlatformRoles_WithViewSystemMetrics_ShouldAccessPlatformReports_AndBeDeniedShopReports(
        PlatformRole role)
    {
        var authService = BuildAuthorizationService();
        var permissions = PlatformRolePermissions.GetPermissions(role).ToArray();
        var user = CreatePlatformUser(role.ToString(), permissions);

        Assert.True((await authService.AuthorizeAsync(user, PlatformAuthorizationPolicyNames.PlatformReports)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(user, AuthorizationPolicyNames.ViewReports)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(user, AuthorizationPolicyNames.ViewOperationalReports)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(user, AuthorizationPolicyNames.ViewFinancialReports)).Succeeded);
        Assert.False((await authService.AuthorizeAsync(user, AuthorizationPolicyNames.ExportReports)).Succeeded);
    }

    [Fact]
    public async Task PlatformUser_WithoutViewSystemMetricsClaimOrAuthorizedRole_ShouldBeDeniedPlatformReports()
    {
        var authService = BuildAuthorizationService();
        var user = CreatePlatformUser("PlatformGuest", PlatformPermission.ViewAuditLogs);

        var result = await authService.AuthorizeAsync(user, PlatformAuthorizationPolicyNames.PlatformReports);

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task PlatformUser_WithExplicitViewSystemMetricsPlatformPermissionClaim_ShouldAccessPlatformReports()
    {
        var authService = BuildAuthorizationService();
        var user = CreatePlatformUser("PlatformAnalyst", PlatformPermission.ViewSystemMetrics);

        var result = await authService.AuthorizeAsync(user, PlatformAuthorizationPolicyNames.PlatformReports);

        Assert.True(result.Succeeded);
    }

    [Theory]
    [InlineData(AuthorizationPolicyNames.ViewReports)]
    [InlineData(AuthorizationPolicyNames.ViewOperationalReports)]
    [InlineData(AuthorizationPolicyNames.ViewFinancialReports)]
    [InlineData(AuthorizationPolicyNames.ExportReports)]
    [InlineData(PlatformAuthorizationPolicyNames.PlatformReports)]
    public async Task UnauthenticatedUser_ShouldBeDeniedAllReportPolicies(string policyName)
    {
        var authService = BuildAuthorizationService();
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        var result = await authService.AuthorizeAsync(anonymous, policyName);

        Assert.False(result.Succeeded);
    }
}

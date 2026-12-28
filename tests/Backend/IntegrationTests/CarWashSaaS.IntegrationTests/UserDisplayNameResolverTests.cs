using CarWashSaaS.Api.Services;
using CarWashSaaS.Identity.Application;
using CarWashSaaS.Identity.Domain;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;
using CarWashSaaS.YardOperations.Domain;

namespace CarWashSaaS.IntegrationTests;

public sealed class UserDisplayNameResolverTests
{
    private readonly Guid _tenantId = Guid.NewGuid();

    private sealed class FakeTeamMemberRepository(IReadOnlyCollection<TeamMember> members) : ITeamMemberRepository
    {
        public Task<IReadOnlyCollection<TeamMember>> ListByTenantAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<TeamMember>>(members.Where(m => m.TenantId == tenantId).ToList());

        public Task<TeamMember?> GetByIdAsync(Guid tenantId, Guid id, CancellationToken ct = default) =>
            Task.FromResult(members.FirstOrDefault(m => m.TenantId == tenantId && m.Id == id));

        public Task<TeamMember?> GetByEmailAsync(Guid tenantId, string? email, CancellationToken ct = default) =>
            Task.FromResult(string.IsNullOrWhiteSpace(email)
                ? null
                : members.FirstOrDefault(m => m.TenantId == tenantId && string.Equals(m.Email, email.Trim(), StringComparison.OrdinalIgnoreCase)));

        public Task<TeamMember?> GetByUserIdAsync(Guid tenantId, Guid userId, CancellationToken ct = default) =>
            Task.FromResult(members.FirstOrDefault(m => m.TenantId == tenantId && m.UserId == userId));

        public Task AddAsync(TeamMember teamMember, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateAsync(TeamMember teamMember, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeIdentityUserRepository(IReadOnlyCollection<IdentityUserSnapshot> users) : IIdentityUserRepository
    {
        public Task<IdentityUserSnapshot?> FindByEmailAsync(string email, CancellationToken ct = default) =>
            Task.FromResult(users.FirstOrDefault(u => string.Equals(u.Email, email, StringComparison.OrdinalIgnoreCase)));

        public Task<IdentityUserSnapshot?> FindByIdAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult(users.FirstOrDefault(u => u.Id == userId));

        public Task<bool> CheckPasswordAsync(Guid userId, string password, CancellationToken ct = default) => Task.FromResult(true);

        public Task<Result<IdentityUserSnapshot>> CreateUserAsync(Guid tenantId, string email, string password, ShopRole role, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<IReadOnlyCollection<IdentityUserSnapshot>> ListByTenantAsync(Guid tenantId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyCollection<IdentityUserSnapshot>>(users.Where(u => u.TenantId == tenantId).ToList());

        public Task<Result> SetActiveStatusAsync(Guid userId, bool isActive, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());

        public Task<Result> UpdateUserAsync(Guid userId, string email, string? newPassword, ShopRole? role, bool isActive, CancellationToken ct = default) =>
            Task.FromResult(Result.Success());
    }

    [Fact]
    public async Task ResolveDisplayNameAsync_ReturnsTeamMemberFullName_WhenLinkedByUserId()
    {
        var userId = Guid.NewGuid();
        var member = TeamMember.Create(_tenantId, "Lucas Almeida", "Recepcionista", "lucas@loja.com", userId, "Receptionist").Value!;
        var resolver = new UserDisplayNameResolver(
            new FakeTeamMemberRepository([member]),
            new FakeIdentityUserRepository([]));

        var name = await resolver.ResolveDisplayNameAsync(_tenantId, userId, "lucas@loja.com");

        Assert.Equal("Lucas Almeida", name);
    }

    [Fact]
    public async Task ResolveDisplayNameAsync_FallsBackToTeamMemberByEmail_WhenUserIdNotLinked()
    {
        var userId = Guid.NewGuid();
        var member = TeamMember.Create(_tenantId, "Fernanda Costa", "Gerente", "fernanda@loja.com").Value!;
        var resolver = new UserDisplayNameResolver(
            new FakeTeamMemberRepository([member]),
            new FakeIdentityUserRepository([]));

        var name = await resolver.ResolveDisplayNameAsync(_tenantId, userId, "fernanda@loja.com");

        Assert.Equal("Fernanda Costa", name);
    }

    [Fact]
    public async Task ResolveDisplayNameAsync_FallsBackToIdentityEmail_WhenNoTeamMemberExists()
    {
        var adminId = Guid.NewGuid();
        var adminUser = new IdentityUserSnapshot(adminId, _tenantId, "admin@loja.com", ShopRole.Administrator);
        var resolver = new UserDisplayNameResolver(
            new FakeTeamMemberRepository([]),
            new FakeIdentityUserRepository([adminUser]));

        var name = await resolver.ResolveDisplayNameAsync(_tenantId, adminId);

        Assert.Equal("admin@loja.com", name);
    }

    [Fact]
    public async Task ResolveDisplayNamesAsync_BatchResolvesTeamMembersAndIdentityFallback()
    {
        var operatorId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var member = TeamMember.Create(_tenantId, "Rafael Souza", "Lavador", "rafael@loja.com", operatorId, "Operator").Value!;
        var adminUser = new IdentityUserSnapshot(adminId, _tenantId, "dono@loja.com", ShopRole.Administrator);

        var resolver = new UserDisplayNameResolver(
            new FakeTeamMemberRepository([member]),
            new FakeIdentityUserRepository([adminUser]));

        var resolved = await resolver.ResolveDisplayNamesAsync(_tenantId, [operatorId, adminId]);

        Assert.Equal("Rafael Souza", resolved[operatorId]);
        Assert.Equal("dono@loja.com", resolved[adminId]);
    }
}

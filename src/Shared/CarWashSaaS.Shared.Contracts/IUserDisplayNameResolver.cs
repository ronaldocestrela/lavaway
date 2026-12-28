namespace CarWashSaaS.Shared.Contracts;

public interface IUserDisplayNameResolver
{
    Task<string?> ResolveDisplayNameAsync(
        Guid tenantId,
        Guid? userId,
        string? email = null,
        CancellationToken ct = default);

    Task<IReadOnlyDictionary<Guid, string>> ResolveDisplayNamesAsync(
        Guid tenantId,
        IEnumerable<Guid> userIds,
        CancellationToken ct = default);
}

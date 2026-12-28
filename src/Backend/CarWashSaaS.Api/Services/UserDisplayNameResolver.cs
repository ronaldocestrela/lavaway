using CarWashSaaS.Identity.Application;
using CarWashSaaS.Shared.Contracts;
using CarWashSaaS.YardOperations.Application;

namespace CarWashSaaS.Api.Services;

public sealed class UserDisplayNameResolver(
    ITeamMemberRepository teamMemberRepository,
    IIdentityUserRepository identityUserRepository) : IUserDisplayNameResolver
{
    public async Task<string?> ResolveDisplayNameAsync(
        Guid tenantId,
        Guid? userId,
        string? email = null,
        CancellationToken ct = default)
    {
        if (tenantId != Guid.Empty)
        {
            if (userId.HasValue && userId.Value != Guid.Empty)
            {
                var memberByUserId = await teamMemberRepository.GetByUserIdAsync(tenantId, userId.Value, ct);
                if (!string.IsNullOrWhiteSpace(memberByUserId?.FullName))
                {
                    return memberByUserId.FullName.Trim();
                }
            }

            if (!string.IsNullOrWhiteSpace(email))
            {
                var memberByEmail = await teamMemberRepository.GetByEmailAsync(tenantId, email.Trim(), ct);
                if (!string.IsNullOrWhiteSpace(memberByEmail?.FullName))
                {
                    return memberByEmail.FullName.Trim();
                }
            }
        }

        if (userId.HasValue && userId.Value != Guid.Empty)
        {
            var identityUser = await identityUserRepository.FindByIdAsync(userId.Value, ct);
            if (!string.IsNullOrWhiteSpace(identityUser?.Email))
            {
                if (tenantId != Guid.Empty)
                {
                    var memberByIdentityEmail = await teamMemberRepository.GetByEmailAsync(tenantId, identityUser.Email.Trim(), ct);
                    if (!string.IsNullOrWhiteSpace(memberByIdentityEmail?.FullName))
                    {
                        return memberByIdentityEmail.FullName.Trim();
                    }
                }

                return identityUser.Email.Trim();
            }
        }

        return string.IsNullOrWhiteSpace(email) ? null : email.Trim();
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ResolveDisplayNamesAsync(
        Guid tenantId,
        IEnumerable<Guid> userIds,
        CancellationToken ct = default)
    {
        var distinctIds = userIds
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();

        if (distinctIds.Length == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var result = new Dictionary<Guid, string>(distinctIds.Length);
        var membersByEmail = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (tenantId != Guid.Empty)
        {
            var members = await teamMemberRepository.ListByTenantAsync(tenantId, ct);
            var idSet = new HashSet<Guid>(distinctIds);

            foreach (var member in members)
            {
                if (string.IsNullOrWhiteSpace(member.FullName))
                {
                    continue;
                }

                var fullName = member.FullName.Trim();

                if (member.UserId.HasValue && idSet.Contains(member.UserId.Value))
                {
                    result.TryAdd(member.UserId.Value, fullName);
                }

                if (!string.IsNullOrWhiteSpace(member.Email))
                {
                    membersByEmail.TryAdd(member.Email.Trim(), fullName);
                }
            }
        }

        foreach (var userId in distinctIds)
        {
            if (result.ContainsKey(userId))
            {
                continue;
            }

            var identityUser = await identityUserRepository.FindByIdAsync(userId, ct);
            if (string.IsNullOrWhiteSpace(identityUser?.Email))
            {
                continue;
            }

            var normalizedEmail = identityUser.Email.Trim();
            if (membersByEmail.TryGetValue(normalizedEmail, out var matchedFullName))
            {
                result[userId] = matchedFullName;
            }
            else
            {
                result[userId] = normalizedEmail;
            }
        }

        return result;
    }
}

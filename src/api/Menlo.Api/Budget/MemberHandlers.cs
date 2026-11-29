using Menlo.Application.Auth;
using Microsoft.EntityFrameworkCore;

namespace Menlo.Api.Budget;

/// <summary>
/// The household's members. Menlo keeps no member list of its own: a member is someone who has signed in, so has a
/// <c>User</c> record.
/// </summary>
public sealed class MemberHandlers(IUserContext users)
{
    /// <summary>
    /// Lists the members who have signed in, by name, for a payer picker.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The members.</returns>
    public async Task<IReadOnlyList<MemberDto>> ListAsync(CancellationToken cancellationToken)
    {
        var members = await users.Users
            .AsNoTracking()
            .Select(user => new { user.Id, user.DisplayName })
            .ToListAsync(cancellationToken);

        return members
            .OrderBy(member => member.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(member => member.Id.Value)
            .Select(member => new MemberDto(member.Id.Value, member.DisplayName))
            .ToList();
    }
}

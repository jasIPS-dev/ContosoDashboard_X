using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace ContosoDashboard.Services;

public sealed record CurrentUser(int UserId, string Name, string Role, string? Department);

public interface ICurrentUserContext
{
    Task<CurrentUser?> GetCurrentUserAsync();
}

public sealed class CurrentUserContext : ICurrentUserContext
{
    public const string DepartmentClaimType = "Department";

    private readonly AuthenticationStateProvider _authenticationStateProvider;

    public CurrentUserContext(AuthenticationStateProvider authenticationStateProvider)
    {
        _authenticationStateProvider = authenticationStateProvider;
    }

    public async Task<CurrentUser?> GetCurrentUserAsync()
    {
        var state = await _authenticationStateProvider.GetAuthenticationStateAsync();
        return Parse(state.User);
    }

    public static CurrentUser? Parse(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) ||
            userId <= 0)
        {
            return null;
        }

        var role = principal.FindFirstValue(ClaimTypes.Role);
        if (string.IsNullOrWhiteSpace(role))
        {
            return null;
        }

        return new(
            userId,
            principal.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            role,
            principal.FindFirstValue(DepartmentClaimType));
    }
}
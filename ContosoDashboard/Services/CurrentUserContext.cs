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
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUserContext(
        AuthenticationStateProvider authenticationStateProvider,
        IHttpContextAccessor httpContextAccessor)
    {
        _authenticationStateProvider = authenticationStateProvider;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<CurrentUser?> GetCurrentUserAsync()
    {
        // Controller (HTTP) requests carry the authenticated principal on the HttpContext;
        // Blazor circuits fall back to the circuit's authentication state.
        var httpContextUser = _httpContextAccessor.HttpContext?.User;
        if (httpContextUser is not null && Parse(httpContextUser) is { } currentUser)
        {
            return currentUser;
        }

        try
        {
            var state = await _authenticationStateProvider.GetAuthenticationStateAsync();
            return Parse(state.User);
        }
        catch (InvalidOperationException)
        {
            // No circuit authentication state is available outside an active circuit; fail closed.
            return null;
        }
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
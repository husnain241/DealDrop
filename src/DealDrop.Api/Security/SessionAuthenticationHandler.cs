using System.Security.Claims;
using System.Text.Encodings.Web;
using DealDrop.Application.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace DealDrop.Api.Security;

internal sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string SchemeName = "DealDropSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (SessionCookies.Read(Request) is not { } credential)
        {
            return AuthenticateResult.NoResult();
        }

        var accounts = Context.RequestServices.GetRequiredService<AccountService>();
        var session = await accounts.FindSessionAsync(credential, Context.RequestAborted);
        if (session is null)
        {
            return AuthenticateResult.NoResult();
        }

        Context.Features.Set(session);
        return AuthenticateResult.Success(new AuthenticationTicket(CreatePrincipal(session.User), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        ApiProblems.WriteAsync(Context, StatusCodes.Status401Unauthorized, "UNAUTHENTICATED", "Authentication required");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        ApiProblems.WriteAsync(Context, StatusCodes.Status403Forbidden, "FORBIDDEN", "Access forbidden");

    internal static ClaimsPrincipal CreatePrincipal(AccountDto user) => new(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Role, user.Role)], SchemeName));
}

internal static class SessionCookies
{
    internal const string Name = "__Host-dealdrop-session";

    internal static string? Read(HttpRequest request) => request.Cookies[Name];

    internal static void Append(HttpResponse response, CreatedSession session) =>
        response.Cookies.Append(Name, session.Credential, Options(session.ExpiresAt));

    internal static void Clear(HttpResponse response) => response.Cookies.Delete(Name, Options());

    private static CookieOptions Options(DateTimeOffset? expires = null) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expires,
        IsEssential = true
    };
}

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc.Filters;

namespace DealDrop.Api.Security;

internal sealed class BrowserAntiforgery(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    internal const string Header = "X-XSRF-TOKEN";
    internal const string RequestCookie = "XSRF-TOKEN";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            return;
        }

        if (request.Headers.TryGetValue(Header, out var value) && value.Count == 1 &&
            !string.IsNullOrWhiteSpace(value[0]))
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context.HttpContext);
                return;
            }
            catch (AntiforgeryValidationException)
            {
                // Return a stable public error for every failed token check.
            }
        }

        context.Result = ApiProblems.Result(context.HttpContext, StatusCodes.Status400BadRequest,
            "CSRF_VALIDATION_FAILED", "A valid antiforgery token is required");
    }

    internal void Issue(HttpContext context)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append(RequestCookie, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            Secure = true,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true
        });
    }
}

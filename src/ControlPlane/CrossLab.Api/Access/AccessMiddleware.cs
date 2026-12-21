using System.Net.Http.Headers;
using CrossLab.Application.Identity;
using CrossLab.Contracts;
using CrossLab.Domain.Identity;

namespace CrossLab.Api.Access;

/// <summary>
/// The only place that decides whether a request may reach an endpoint. It establishes the
/// <see cref="AccessContext"/> that every later query is filtered by.
/// </summary>
internal sealed class AccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, AccessContext access, AccessResolver resolver)
    {
        // Routing answers 404, 405 and 415 itself, with endpoints that nobody mapped.
        if (context.GetEndpoint() is not RouteEndpoint endpoint)
        {
            await next(context);
            return;
        }

        access.IpAddress = context.Connection.RemoteIpAddress?.ToString();
        var rule = endpoint.Metadata.GetMetadata<AccessRule>();
        switch (rule?.Kind)
        {
            case null:
                // Fails closed: somebody added an endpoint and forgot to say who may call it.
                await DenyAsync(context, StatusCodes.Status403Forbidden, "This endpoint has no access rule.");
                return;
            case AccessKind.Public:
                if (CarriesCookie(context) && !PassesCsrf(context))
                {
                    await DenyAsync(context, StatusCodes.Status403Forbidden, CsrfMessage);
                    return;
                }

                await next(context);
                return;
            case AccessKind.OwnSecret:
                access.UseSystem();
                await next(context);
                return;
        }

        var bearer = ReadBearer(context);
        var credential = bearer ?? context.Request.Cookies[AuthCookies.Access];
        if (bearer is null && credential is not null && !PassesCsrf(context))
        {
            await DenyAsync(context, StatusCodes.Status403Forbidden, CsrfMessage);
            return;
        }

        if (!TryReadOrganization(context, out var organization))
        {
            await DenyAsync(context, StatusCodes.Status400BadRequest, "The organization id is not valid.");
            return;
        }

        var outcome = await resolver.ResolveAsync(credential, organization, context.RequestAborted);
        if (outcome is AccessOutcome.Anonymous or AccessOutcome.Rejected)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer realm=\"CrossLab\"";
            await DenyAsync(context, StatusCodes.Status401Unauthorized, "Sign in or send a valid API key.");
            return;
        }

        if (outcome == AccessOutcome.WrongOrganization)
        {
            // The same answer for an organization that does not exist.
            await DenyAsync(context, StatusCodes.Status403Forbidden, "You do not belong to this organization.");
            return;
        }

        var allowed = rule.Kind switch
        {
            AccessKind.SignedIn => true,
            AccessKind.Person => access.ApiKeyId is null,
            AccessKind.PlatformAdmin => access.IsPlatformAdmin,
            _ => access.OrganizationId is not null && access.Can(rule.Permission!),
        };
        if (!allowed)
        {
            await DenyAsync(context, StatusCodes.Status403Forbidden, rule.Kind switch
            {
                AccessKind.Person => "API keys cannot do this. Sign in as a person.",
                AccessKind.PlatformAdmin => "Only an administrator of this installation may do this.",
                _ when access.OrganizationId is null => "Select an organization first.",
                _ => $"Your role does not include '{rule.Permission}'.",
            });
            return;
        }

        // Answers depend on who asks: shared caches must not keep them.
        context.Response.Headers.CacheControl = "no-store";
        await next(context);
    }

    internal static string? ReadBearer(HttpContext context) =>
        AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header)
        && string.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrWhiteSpace(header.Parameter)
            ? header.Parameter.Trim()
            : null;

    private const string CsrfMessage = $"Requests that use the sign-in cookie must send the {CrossLabHeaders.Csrf} header.";

    private static bool CarriesCookie(HttpContext context) =>
        context.Request.Cookies.ContainsKey(AuthCookies.Access) || context.Request.Cookies.ContainsKey(AuthCookies.Refresh);

    /// <summary>
    /// A foreign page can make a browser send our cookies but cannot add a custom header without a CORS
    /// preflight, which this API never grants. SameSite=Strict cookies are the second line of defence.
    /// </summary>
    private static bool PassesCsrf(HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)
        || (context.Request.Headers.ContainsKey(CrossLabHeaders.Csrf)
            && context.Request.Headers["Sec-Fetch-Site"].ToString() is not "cross-site");

    private static bool TryReadOrganization(HttpContext context, out Guid? organization)
    {
        organization = null;
        var raw = context.Request.Headers[CrossLabHeaders.Organization].ToString();
        if (raw.Length == 0)
        {
            raw = context.Request.Query["org"].ToString();
        }

        if (raw.Length == 0)
        {
            return true;
        }

        var valid = Guid.TryParse(raw, out var id);
        organization = id;
        return valid;
    }

    private static Task DenyAsync(HttpContext context, int status, string detail) =>
        TypedResults.Problem(detail, statusCode: status).ExecuteAsync(context);
}

using CrossLab.Application.Identity;
using CrossLab.Contracts;
using Microsoft.Extensions.Options;

namespace CrossLab.Api.Access;

/// <summary>
/// Browsers keep their tokens in cookies that page scripts cannot read. The refresh token is sent only to the
/// sign-in endpoints.
/// </summary>
internal sealed class AuthCookies(IOptions<AuthOptions> options)
{
    public const string Access = "crosslab_access";
    public const string Refresh = "crosslab_refresh";

    public void Write(HttpContext context, SignIn signIn)
    {
        var refreshExpires = signIn.Session.RefreshExpiresAt < signIn.Session.AbsoluteExpiresAt
            ? signIn.Session.RefreshExpiresAt
            : signIn.Session.AbsoluteExpiresAt;
        context.Response.Cookies.Append(Access, signIn.AccessToken, Options(context, "/", signIn.Session.AccessExpiresAt));
        context.Response.Cookies.Append(Refresh, signIn.RefreshToken, Options(context, $"/{ApiRoutes.Auth}", refreshExpires));
    }

    public void Clear(HttpContext context)
    {
        context.Response.Cookies.Delete(Access, Options(context, "/", null));
        context.Response.Cookies.Delete(Refresh, Options(context, $"/{ApiRoutes.Auth}", null));
    }

    private CookieOptions Options(HttpContext context, string path, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = options.Value.SecureCookies ?? context.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = path,
        Expires = expires,
        IsEssential = true,
    };
}

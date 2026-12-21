using CrossLab.Application.Identity;

namespace CrossLab.Api.Hosting;

internal static class SystemScope
{
    /// <summary>A scope for background work, which acts for every organization.</summary>
    public static AsyncServiceScope CreateSystemScope(this IServiceScopeFactory scopes)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AccessContext>().UseSystem();
        return scope;
    }
}

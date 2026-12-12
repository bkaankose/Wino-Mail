#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.Android.Views.Debug;

/// <summary>
/// <c>--es command organization</c> logs the API the app talks to, the local override variables and the organization
/// state; <c>--es kind refresh</c> forces a refresh first.
/// </summary>
internal static class DebugOrganization
{
    public static async Task<string> DescribeAsync(IServiceProvider services, bool refresh)
    {
        var api = services.GetRequiredService<IWinoAccountApiClient>();
        var organizations = services.GetRequiredService<IWinoOrganizationService>();
        if (refresh)
            await organizations.RefreshAsync(force: true);

        var state = organizations.Current;
        return $"WINO_API_URL={Environment.GetEnvironmentVariable("WINO_API_URL") ?? "(unset)"}; " +
               $"WINO_WEB_URL={Environment.GetEnvironmentVariable("WINO_WEB_URL") ?? "(unset)"}; " +
               $"api={api.ApiBaseUri}; website={organizations.ManagementUri}; " +
               $"enabled={services.GetRequiredService<IPlatformCapabilities>().OrganizationSettings}; " +
               $"organization={state.OrganizationName}; tier={state.PlanDisplayName}; active={state.IsActive}; " +
               $"role={state.Role}; kind={(state.IsBusinessIdentity ? "business" : "personal")}; " +
               $"lastRefresh={organizations.LastRefreshedUtc:O}; failed={organizations.LastRefreshFailed}";
    }
}
#endif

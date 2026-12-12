using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.MacOS.Views.Settings;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The Business page; the shared OrganizationShellCoordinator and BusinessPageViewModel come from the shared registration.</summary>
public static partial class MacViewModelRegistration
{
    static partial void RegisterOrganizationViews(IServiceCollection services)
    {
        services.AddTransient<BusinessPageViewController>();
    }
}

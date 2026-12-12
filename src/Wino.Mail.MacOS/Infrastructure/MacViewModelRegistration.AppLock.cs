using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Views.Settings;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The app lock cover and the App lock settings page.</summary>
public static partial class MacViewModelRegistration
{
    static partial void RegisterAppLockViews(IServiceCollection services)
    {
        services.AddSingleton(provider => new MacAppLockCoordinator(provider.GetRequiredService<IAppLockService>(),
            provider.GetRequiredService<IDispatcher>(), provider.GetRequiredService<IOrganizationShellCoordinator>()));
        services.AddTransient<AppLockPageViewController>();
    }
}

using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.Linux.Infrastructure.Voice;
using Wino.Mail.ViewModels.Lifecycle;

namespace Wino.Mail.Linux.Infrastructure;

internal static partial class LinuxViewModelRegistration
{
    static partial void RegisterIntelligence(IServiceCollection services)
    {
        services.AddSingleton<LinuxVoiceHotKeyAccess>();
        services.AddSingleton<LinuxVoiceCoordinator>();
        services.AddSingleton<IApplicationLifecycleHook>(provider => provider.GetRequiredService<LinuxVoiceCoordinator>());
    }
}

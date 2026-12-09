using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.Linux.Rendering;
using Wino.Mail.Rendering;

namespace Wino.Mail.Linux.Infrastructure;

internal static partial class LinuxViewModelRegistration
{
    static partial void RegisterMail(IServiceCollection services)
    {
        services.AddSingleton<LinuxSenderPictureProvider>();
        services.AddSingleton<LinuxEngineSystemSettings>();
        services.AddSingleton<IMailEngineBackendFactory, LinuxMailEngineBackendFactory>();
        services.AddMailRendering();
#if DEBUG
        // Wino.Mail.Search is referenced in Debug only; ExperimentalFeatures.LocalIntelligence follows the same configuration.
        Wino.Mail.Search.AdvancedSearchRegistration.AddAdvancedSearch(services);
#endif
    }
}

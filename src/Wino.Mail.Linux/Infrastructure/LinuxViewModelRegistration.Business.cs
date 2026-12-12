using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Lifecycle;

namespace Wino.Mail.Linux.Infrastructure;

internal static partial class LinuxViewModelRegistration
{
    static partial void RegisterBusiness(IServiceCollection services)
    {
        services.AddSingleton(provider => new OrganizationShellHook(provider, provider.GetRequiredService<IDispatcher>()));
        services.AddSingleton<IApplicationLifecycleHook>(provider => provider.GetRequiredService<OrganizationShellHook>());
    }
}

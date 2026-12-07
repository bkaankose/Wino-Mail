using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Views.Mail;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Mail mode views and ViewModels. Owned by the Mail feature. Lifetimes follow the Windows App.xaml.cs registrations.</summary>
public static partial class MacViewModelRegistration
{
    static partial void RegisterMailViews(IServiceCollection services)
    {
        // The reader ViewModel needs the appearance; Windows registers this in its platform container.
        services.TryAddSingleton<IUnderlyingThemeService, MacUnderlyingThemeService>();
        services.TryAddSingleton<MacSenderPictureProvider>();
        // One person hub for every surface: a Mac shows one transient popover at a time.
        services.TryAddSingleton<Views.Contacts.PersonHubPresenter>();

        services.AddTransient<MailListPageViewController>();
        services.AddTransient<MailRenderingPageViewController>();
        services.AddTransient<ComposePageViewController>();
        services.AddTransient<IdlePageViewController>();
    }
}

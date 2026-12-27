using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.MacOS.Views.Settings;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Mail filter views (rule list and rule editor) and the automatic replies view.</summary>
public static partial class MacViewModelRegistration
{
    static partial void RegisterFilterSettingsViews(IServiceCollection services)
    {
        // Same types and transient lifetime as the WinUI registration.
        services.AddTransient<MailFiltersPageViewController>();
        services.AddTransient<MailFilterEditorPageViewController>();
        services.AddTransient<AutomaticRepliesPageViewController>();
        services.AddTransient<VirtualFoldersPageViewController>();
        services.AddTransient<VirtualFolderEditorPageViewController>();
        services.AddTransient<MailingListsPageViewController>();
#if DEBUG
        MailingListsDebug.Register();
        MailFiltersDebug.Register();
#endif
    }
}

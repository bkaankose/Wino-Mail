using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Views.Settings;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>Account mail filters (the rule list and the rule editor) and automatic replies.</summary>
public sealed partial class MacPageRegistry
{
    partial void RegisterFilterSettingsPages()
    {
        // Parameters as on Windows: the account Guid, then a MailFilterEditorNavigationParameter.
        Register<MailFiltersPageViewController>(WinoPage.MailFiltersPage, MacPageHost.SettingsWindow);
        Register<MailFilterEditorPageViewController>(WinoPage.MailFilterEditorPage, MacPageHost.SettingsWindow);
        Register<AutomaticRepliesPageViewController>(WinoPage.AutomaticRepliesPage, MacPageHost.SettingsWindow);
        // Virtual folders: the list, then the editor with a VirtualFolderEditorNavigationParameter.
        Register<VirtualFoldersPageViewController>(WinoPage.VirtualFoldersPage, MacPageHost.SettingsWindow);
        Register<VirtualFolderEditorPageViewController>(WinoPage.VirtualFolderEditorPage, MacPageHost.SettingsWindow);
        Register<MailingListsPageViewController>(WinoPage.MailingListsPage, MacPageHost.SettingsWindow);
    }
}

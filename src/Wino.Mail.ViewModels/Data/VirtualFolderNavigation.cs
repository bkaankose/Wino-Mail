#nullable enable
using System;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;

namespace Wino.Mail.ViewModels.Data;

/// <summary>Opens the virtual folder editor under Settings › Virtual folders from anywhere in the app.</summary>
public static class VirtualFolderNavigation
{
    public static SettingsNavigationRoute CreateEditorRoute(string? folderName, VirtualFolderEditorNavigationParameter parameter)
        => new([
            new SettingsNavigationRouteStep(Translator.VirtualFolders_Title, WinoPage.VirtualFoldersPage),
            new SettingsNavigationRouteStep(string.IsNullOrWhiteSpace(folderName) ? Translator.VirtualFolderEditor_NewTitle : folderName,
                                            WinoPage.VirtualFolderEditorPage,
                                            parameter)
        ]);

    /// <summary>Switches to Settings and opens the editor; a null id creates a virtual folder.</summary>
    public static void OpenEditor(INavigationService navigationService, string? folderName, Guid? virtualFolderId, Guid? contextAccountId)
        => navigationService.ChangeApplicationMode(WinoApplicationMode.Settings, new ShellModeActivationContext
        {
            Parameter = new SettingsPageActivationContext(
                WinoPage.VirtualFolderEditorPage,
                CreateEditorRoute(folderName, new VirtualFolderEditorNavigationParameter(virtualFolderId, contextAccountId))),
            SuppressStartupFlows = true
        });
}

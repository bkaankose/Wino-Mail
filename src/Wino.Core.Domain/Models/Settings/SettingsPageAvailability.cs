#nullable enable
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Core.Domain.Models.Settings;

/// <summary>
/// Which settings pages are listed and reachable on the current platform. The S/MIME page needs certificate
/// support from the platform. The Wino Intelligence page is always listed because it also explains the
/// subscription to signed-out users; only its sub-pages are gated on the entitlement.
/// </summary>
public static class SettingsPageAvailability
{
    public static bool IsAvailable(WinoPage page, bool isSmimeSupported) => page switch
    {
        WinoPage.SignatureAndEncryptionPage => isSmimeSupported,
        _ => true
    };

    /// <summary>
    /// The full platform rule: besides S/MIME, the Companion page needs a tray
    /// or menu bar companion, Widgets / Live Tiles needs Windows widgets and tiles, Keyboard shortcuts needs hardware keyboard shortcut handling, Backup and restore needs
    /// backup files the platform can save and open by path, App lock needs the platform lock prompt and secure storage, and
    /// Accessibility needs a head that implements Accessibility mode. MCP Server needs a head with its approval window.
    /// </summary>
    public static bool IsAvailable(WinoPage page, IPlatformCapabilities capabilities) => page switch
    {
        WinoPage.CompanionSettingsPage => capabilities.Tray,
        WinoPage.WidgetsLiveTilesSettingsPage => capabilities.WidgetsAndLiveTiles,
        WinoPage.VoiceControlSettingsPage => capabilities.VoiceControl,
        WinoPage.VoiceBrainPage => capabilities.VoiceControl,
        WinoPage.KeyboardShortcutsPage => capabilities.KeyboardShortcuts,
        WinoPage.BackupRestorePage => capabilities.FileBackup,
        WinoPage.AppLockPage => capabilities.AppLock,
        WinoPage.CommandPaletteSettingsPage => capabilities.CommandPalette,
        WinoPage.OnDeviceAiPage => capabilities.LocalAi || capabilities.DeviceTextModel,
        WinoPage.AccessibilityPage => capabilities.AccessibilityMode,
        WinoPage.McpServerPage => capabilities.McpServer,
        WinoPage.SharedMailboxesPage => capabilities.SharedMailboxSettings,
        WinoPage.VirtualFoldersPage => capabilities.VirtualFolders,
        WinoPage.VirtualFolderEditorPage => capabilities.VirtualFolders,
        WinoPage.MailingListsPage => capabilities.MailingLists,
        _ => IsAvailable(page, capabilities.Smime)
    };
}

#if DEBUG
namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Debug bridge: <c>pick-file PATH</c> makes the next file panels return PATH (no path restores the panel),
/// <c>mailfile-state</c> describes the open import sheet and <c>mailfile-toggle FOLDER</c> picks or leaves out a folder.
/// The import itself runs the real command, sheet and service.
/// </summary>
internal static class MailFileImportDebug
{
    public static void Register()
    {
        MacDebugBridge.Register("pick-file", args =>
        {
            AppKitDialogService.DebugPickedFile = args.Length > 0 ? string.Join(' ', args) : null;
            return Task.FromResult(AppKitDialogService.DebugPickedFile ?? "panel");
        });
        MacDebugBridge.Register("mailfile-state", _ => Task.FromResult(Describe()));
        MacDebugBridge.Register("mailfile-toggle", args =>
        {
            var name = string.Join(' ', args);
            if (AppKitDialogService.DebugMailFileImport?.Folders.FirstOrDefault(item => item.Name == name) is not { } folder) return Task.FromResult("no such folder");
            folder.IsSelected = !folder.IsSelected;
            return Task.FromResult(Describe());
        });
    }

    private static string Describe()
        => AppKitDialogService.DebugMailFileImport is not { } model
            ? "no sheet"
            : $"reading={model.IsReading} ready={model.IsReady} can={model.CanImport} error='{model.ErrorMessage}' name='{model.RootFolderName}' account='{model.SelectedAccount}' count='{model.SelectedCountText}' range='{model.RangeNotice}' folders="
              + string.Join("; ", model.Folders.Select(item => $"{item.Depth}:{item}={item.IsSelected}"));
}
#endif

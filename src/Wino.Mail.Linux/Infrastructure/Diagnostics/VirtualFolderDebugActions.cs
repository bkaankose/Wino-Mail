#if DEBUG
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Linux.Views.Dialogs;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.Linux.Views.Settings;

namespace Wino.Mail.Linux.Infrastructure.Diagnostics;

/// <summary>
/// <c>debug-virtual-folders</c> <c>as</c>: <c>['open-list']</c>, <c>['open-editor', name|'new']</c>,
/// <c>['list-state', path]</c>, <c>['list-move', name, offset]</c>, <c>['editor-state', path]</c>,
/// <c>['editor-preset', key]</c>, <c>['editor-tiles', path]</c> (which account tiles show selected), <c>['editor-junk', 'on'|'off']</c> (toggles the check button, which has no AT-SPI action), <c>['editor-account', name, 'on'|'off']</c> (sets the option, not a tile), <c>['editor-add-condition']</c> (nor has a button row), <c>['appearance', 'icon'|'text'|'background', value|'-']</c>,
/// <c>['appearance', 'save'|'cancel']</c>, <c>['appearance-state', path]</c>, <c>['mail-state', path]</c>,
/// <c>['folders-state', path]</c> (the open folder configuration page), <c>['folders-move', name, offset]</c>,
/// <c>['scroll', label, fraction]</c> (scrolls the scrolled window around the labelled widget).
/// </summary>
internal static class VirtualFolderDebugActions
{
    public static void Register(Adw.Application application, Func<IServiceProvider?> services)
    {
        var action = Gio.SimpleAction.New("debug-virtual-folders", GLib.VariantType.New("as"));
        action.OnActivate += (_, args) =>
        {
            var arguments = args.Parameter?.GetStrv(out var _) ?? [];
            RunAsync(services, arguments).ConfigureAwait(false);
        };
        application.AddAction(action);
    }

    private static async Task RunAsync(Func<IServiceProvider?> services, string[] arguments)
    {
        try
        {
            var provider = services() ?? throw new InvalidOperationException("The services are not ready.");
            switch (arguments)
            {
                case ["open-list"]:
                    await provider.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.VirtualFoldersPage, null);
                    break;
                case ["open-editor", var name]:
                    Guid? id = null;
                    if (name != "new")
                    {
                        id = (await provider.GetRequiredService<IVirtualFolderService>().GetAllAsync())
                            .FirstOrDefault(definition => string.Equals(definition.Folder.Name, name, StringComparison.Ordinal))?.Folder.Id
                            ?? throw new InvalidOperationException($"No virtual folder '{name}'.");
                    }
                    await provider.GetRequiredService<ISettingsWindowPresenter>().ShowAsync(WinoPage.VirtualFolderEditorPage, new VirtualFolderEditorNavigationParameter(id, null));
                    break;
                case ["list-state", var path]:
                    DebugActions.WriteText(path, (VirtualFoldersPage.DebugCurrent ?? throw new InvalidOperationException("No list is open.")).DebugDescribe());
                    break;
                case ["list-move", var name, var offset]:
                    Serilog.Log.Information("Debug action: virtual folder move {Result}.", VirtualFoldersPage.DebugCurrent?.DebugMove(name, int.Parse(offset)));
                    break;
                case ["editor-state", var path]:
                    DebugActions.WriteText(path, (VirtualFolderEditorPage.DebugCurrent ?? throw new InvalidOperationException("No editor is open.")).DebugDescribe());
                    break;
                case ["editor-tiles", var path]:
                    DebugActions.WriteText(path, (VirtualFolderEditorPage.DebugCurrent ?? throw new InvalidOperationException("No editor is open.")).DebugAccountTiles());
                    break;
                case ["editor-junk", var state]:
                    Serilog.Log.Information("Debug action: editor junk {Result}.", (VirtualFolderEditorPage.DebugCurrent ?? throw new InvalidOperationException("No editor is open.")).DebugJunk(state == "on"));
                    break;
                case ["editor-account", var account, var state]:
                    Serilog.Log.Information("Debug action: editor account {Result}.", (VirtualFolderEditorPage.DebugCurrent ?? throw new InvalidOperationException("No editor is open.")).DebugAccount(account, state == "on"));
                    break;
                case ["editor-add-condition"]:
                    (VirtualFolderEditorPage.DebugCurrent ?? throw new InvalidOperationException("No editor is open.")).DebugAddCondition();
                    break;
                case ["editor-preset", var key]:
                    (VirtualFolderEditorPage.DebugCurrent ?? throw new InvalidOperationException("No editor is open.")).DebugPreset(key);
                    break;
                case ["appearance", var verb, ..]:
                    var open = VirtualFolderAppearanceDialog.DebugOpen ?? throw new InvalidOperationException("The appearance dialog is not open.");
                    var value = arguments.Length > 2 && arguments[2] != "-" ? arguments[2] : null;
                    switch (verb)
                    {
                        case "icon": open.Icon(Enum.Parse<AccountGroupIcon>(value ?? nameof(AccountGroupIcon.Folder))); break;
                        case "text": open.Text(value); break;
                        case "background": open.Background(value); break;
                        case "save": open.Save(); break;
                        case "cancel": open.Cancel(); break;
                    }
                    break;
                case ["appearance-state", var path]:
                    DebugActions.WriteText(path, VirtualFolderAppearanceDialog.DebugOpen?.Describe() ?? "closed");
                    break;
                case ["mail-state", var path]:
                    DebugActions.WriteText(path, MailListView.DebugCurrent?.DebugVirtualFolderState() ?? "no list");
                    break;
                case ["folders-state", var path]:
                    DebugActions.WriteText(path, FolderCustomizationPage.DebugCurrent?.DebugDescribe() ?? "no page");
                    break;
                case ["folders-move", var name, var offset]:
                    Serilog.Log.Information("Debug action: folder configuration move {Result}.", FolderCustomizationPage.DebugCurrent?.DebugMove(name, int.Parse(offset)));
                    break;
                case ["scroll", var label, var fraction]:
                    var widget = DebugActions.FindWidget(label) ?? throw new InvalidOperationException($"No widget is labelled '{label}'.");
                    var parent = widget.GetParent();
                    while (parent is not null and not Gtk.ScrolledWindow) parent = parent.GetParent();
                    if (parent is Gtk.ScrolledWindow { } scrolled && scrolled.GetVadjustment() is { } adjustment)
                        adjustment.SetValue(double.Parse(fraction, System.Globalization.CultureInfo.InvariantCulture) * (adjustment.GetUpper() - adjustment.GetPageSize()));
                    break;
                default:
                    throw new ArgumentException($"Unknown debug-virtual-folders arguments: {string.Join(' ', arguments)}");
            }
            Serilog.Log.Information("Debug action debug-virtual-folders {Verb} done.", arguments.FirstOrDefault());
        }
        catch (Exception exception) { Serilog.Log.Error(exception, "Debug action debug-virtual-folders failed."); }
    }
}
#endif

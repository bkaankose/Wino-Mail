#if DEBUG
using System.Text;
using AppKit;
using CoreGraphics;
using Foundation;
using ObjCRuntime;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Infrastructure.CommandPalette;
using Wino.Mail.ViewModels.CommandPalette;

namespace Wino.Mail.MacOS.Views.CommandPalette;

internal sealed partial class CommandPaletteViewController
{
    internal void DebugType(string text)
    {
        FocusSearch();
        if (_search.CurrentEditor is NSTextView editor) editor.InsertText(new NSString(text), new NSRange(nint.MaxValue, 0));
    }

    internal void DebugCommand(string selector)
    {
        FocusSearch();
        if (!SearchCommand(selector) && _search.CurrentEditor is NSTextView editor) editor.PerformSelector(new Selector(selector), editor, 0);
    }

    internal PaletteItemCell? DebugCell(int index) => index >= 0 && index < _rows.Count ? _table.GetView(0, index, true) as PaletteItemCell : null;

    internal void DebugClick(int index)
    {
        if (index < 0 || index >= _rows.Count) return;
        _table.SelectRow(index, false);
        if (_rows[index].IsItem) Activate(_rows[index]);
    }

    internal void DebugHover(int index, bool hovered)
    {
        if (DebugCell(index) is { } cell) cell.IsHovered = hovered;
    }

    internal string DebugDump()
    {
        var text = new StringBuilder();
        text.Append($"query='{_search.StringValue}' scope='{(_scope.Hidden ? "" : _scopeLabel.StringValue)}' firstResponder={View.Window?.FirstResponder?.GetType().Name} ");
        text.Append($"selectedRow={_table.SelectedRow} empty={(_empty.Hidden ? "-" : _empty.StringValue)} footer='{_footer.StringValue}'\n");
        for (var index = 0; index < _rows.Count; index++)
        {
            var row = _rows[index];
            var kind = row.IsSectionHeader ? "SECTION" : row.IsAccountHeader ? "ACCOUNT" : row.IsHeader ? "HEADER" : "item";
            text.Append($"{index:00} {(row.IsSelected ? ">" : " ")} {kind} {row.Title}");
            if (row.IsAccountHeader) text.Append($" <{row.AccountAddress}>");
            if (row.IsItem)
            {
                text.Append($" [{row.Kind}]");
                if (row.HasSubtitle) text.Append($" sub='{row.Subtitle}'");
                if (row.HasAccountIcon) text.Append(" badge");
                if (row.HasUnreadCount) text.Append($" unread={row.UnreadCount}");
                if (row.HasShortcut) text.Append($" key={row.ShortcutText}");
                if (row.IsToggle) text.Append($" on={row.IsOn}");
                if (row.IsChoice) text.Append($" value='{row.SelectedOptionTitle}' editing={row.IsEditingChoice}");
                if (row.IsPinned) text.Append(" pinned");
                if (!row.IsEnabled) text.Append($" disabled='{row.DisabledReason}'");
                if (_table.GetView(0, index, false) is PaletteItemCell cell) text.Append($" cell[{cell.DebugState}]");
            }
            text.Append('\n');
        }
        return text.ToString();
    }
}

internal sealed partial class PaletteItemCell
{
    internal string DebugState => $"pin={(_pin.Hidden ? "hidden" : "shown")} switch={(_switch.Hidden ? "-" : _switch.State.ToString())} popup={(_choices.Hidden ? "-" : _choices.TitleOfSelectedItem)} alpha={_content.AlphaValue:0.0}";

    internal void DebugPressSwitch() => _switch.PerformClick(_switch);

    internal void DebugPressPin() => _pin.PerformClick(_pin);

    internal void DebugCancelMenu() => _choices.Menu?.CancelTracking();

    internal string DebugChoose(string title)
    {
        if (_choices.Hidden) return "not editing";
        var index = _choices.IndexOfItem(title);
        if (index < 0) return "no item " + title;
        _choices.SelectItem(index);
        _choices.SendAction(_choices.Action, _choices.Target);
        return "chose " + title;
    }
}

/// <summary>
/// Debug bridge: "palette open|close|toggle|menu|deactivate|dump", "palette type TEXT", "palette key
/// up|down|pageup|pagedown|enter|esc|tab|pin|pinup|pindown|shortcut", "palette click N", "palette hover N",
/// "palette switch N", "palette pinbtn N", "palette choose N TITLE". Keys go through the field editor or, for
/// modifier keys, as real key events through NSApplication.
/// </summary>
internal static class CommandPaletteDebug
{
    public static void Register(Func<MacCommandPaletteHost?> host, Func<CommandPaletteController?> controller, Func<NSMenuItem?> menuItem, Func<NSWindow?> mainWindow)
    {
        MacDebugBridge.Register("palette", async args =>
        {
            if (host() is not { } palette || controller() is not { } control) return "palette not started";
            var view = palette.View;
            var verb = args.Length > 0 ? args[0].ToLowerInvariant() : "dump";
            var rest = args.Length > 1 ? string.Join(' ', args[1..]) : string.Empty;
            int Index() => int.Parse(args[1]);
            switch (verb)
            {
                case "open":
                    await control.OpenAsync();
                    break;
                case "close":
                    control.Close();
                    break;
                case "toggle":
                    await control.ToggleAsync();
                    break;
                case "menu":
                    if (menuItem() is not { Menu: { } menu } item) return "no menu item";
                    menu.PerformActionForItem(menu.IndexOf(item));
                    await Task.Delay(400);
                    break;
                case "deactivate":
                    mainWindow()?.MakeKeyAndOrderFront(null);
                    await Task.Delay(300);
                    break;
                case "type":
                    view.DebugType(rest);
                    await Task.Delay(400);
                    break;
                case "key":
                    if (!Key(view, rest)) return "unknown key " + rest;
                    await Task.Delay(400);
                    break;
                case "click":
                    view.DebugClick(Index());
                    await Task.Delay(600);
                    break;
                case "hover":
                    view.DebugHover(Index(), true);
                    break;
                case "switch":
                    view.DebugCell(Index())?.DebugPressSwitch();
                    await Task.Delay(500);
                    break;
                case "pinbtn":
                    view.DebugCell(Index())?.DebugPressPin();
                    await Task.Delay(500);
                    break;
                case "choose":
                    var result = view.DebugCell(Index())?.DebugChoose(string.Join(' ', args[2..])) ?? "no cell";
                    await Task.Delay(600);
                    return result + "\n" + State(palette, control) + view.DebugDump();
                case "cancelmenu":
                    var tracking = NSRunLoop.Current.CurrentMode;
                    view.DebugCell(Index())?.DebugCancelMenu();
                    await Task.Delay(400);
                    return $"runLoopMode={tracking}\n" + State(palette, control) + view.DebugDump();
                case "look":
                    palette.Panel.Appearance = args[1] switch
                    {
                        "light" => NSAppearance.GetAppearance(NSAppearance.NameAqua),
                        "dark" => NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
                        _ => null
                    };
                    return "look=" + args[1];
                case "record":
                    if (Find<Settings.HotKeyRecorderView>(NSApplication.SharedApplication.KeyWindow?.ContentView) is not { } recorder) return "no recorder in the key window";
                    recorder.BeginRecording();
                    return $"recording={recorder.IsRecording}";
                case "sendkey":
                    var modifiers = (NSEventModifierMask)0;
                    foreach (var part in args[1].Split('+'))
                        modifiers |= part switch { "cmd" => NSEventModifierMask.CommandKeyMask, "shift" => NSEventModifierMask.ShiftKeyMask, "alt" => NSEventModifierMask.AlternateKeyMask, "ctrl" => NSEventModifierMask.ControlKeyMask, _ => 0 };
                    Send(modifiers, args[3], ushort.Parse(args[2]));
                    await Task.Delay(600);
                    return "sent; keyWindow=" + NSApplication.SharedApplication.KeyWindow?.GetType().Name + " menu='" + menuItem()?.KeyEquivalent + "' mask=" + menuItem()?.KeyEquivalentModifierMask + " hidden=" + menuItem()?.Hidden;
                case "settingsswitch":
                    if (Find<NSSwitch>(NSApplication.SharedApplication.KeyWindow?.ContentView) is not { } toggle) return "no switch";
                    toggle.PerformClick(toggle);
                    await Task.Delay(400);
                    return "switch=" + toggle.State + " menu='" + menuItem()?.KeyEquivalent + "' hidden=" + menuItem()?.Hidden;
                case "dump":
                    break;
                default:
                    return "usage: palette open|close|toggle|menu|deactivate|dump|type TEXT|key K|click N|hover N|switch N|pinbtn N|choose N TITLE";
            }

            return State(palette, control) + (palette.IsVisible ? view.DebugDump() : string.Empty);
        });
    }

    private static T? Find<T>(NSView? view) where T : NSView
    {
        if (view is null || view.Hidden) return null;
        if (view is T match) return match;
        foreach (var child in view.Subviews)
            if (Find<T>(child) is { } found) return found;
        return null;
    }

    private static string State(MacCommandPaletteHost palette, CommandPaletteController control)
        => $"open={control.IsOpen} visible={palette.IsVisible} key={palette.Panel.IsKeyWindow} frame={palette.Panel.Frame} canOpen={palette.CanOpen} keyWindow={NSApplication.SharedApplication.KeyWindow?.GetType().Name}\n";

    private static bool Key(CommandPaletteViewController view, string key)
    {
        switch (key)
        {
            case "up": view.DebugCommand("moveUp:"); return true;
            case "down": view.DebugCommand("moveDown:"); return true;
            case "pageup": view.DebugCommand("scrollPageUp:"); return true;
            case "pagedown": view.DebugCommand("scrollPageDown:"); return true;
            case "enter": view.DebugCommand("insertNewline:"); return true;
            case "esc": view.DebugCommand("cancelOperation:"); return true;
            case "tab": view.DebugCommand("insertTab:"); return true;
            case "pin": Send(NSEventModifierMask.CommandKeyMask, "p", 35); return true;
            case "pinup": Send(NSEventModifierMask.AlternateKeyMask, "", 126); return true;
            case "pindown": Send(NSEventModifierMask.AlternateKeyMask, "", 125); return true;
            case "shortcut": Send(NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask, "o", 31); return true;
            default: return false;
        }
    }

    private static void Send(NSEventModifierMask modifiers, string characters, ushort keyCode)
    {
        var window = NSApplication.SharedApplication.KeyWindow;
        var keyDown = NSEvent.KeyEvent(NSEventType.KeyDown, CGPoint.Empty, modifiers, NSProcessInfo.ProcessInfo.SystemUptime,
            window?.WindowNumber ?? 0, null, characters, characters, false, keyCode);
        if (keyDown is not null) NSApplication.SharedApplication.SendEvent(keyDown);
    }
}
#endif

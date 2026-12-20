#if DEBUG
using AppKit;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Services.Interfaces;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Debug-only bridge for remote development without screen access. It polls
/// {container tmp}/wino-debug/cmd; each line is one command, results go to out.log and
/// snapshots to *.png in the same folder. Snapshots render the app's own windows, so they need
/// no Screen Recording permission (behind-window vibrancy renders as its fallback colour).
///
/// Commands: snap NAME · snap2x NAME · seedmail · seedstore · mode Mail|Calendar|Contacts|Tasks · settings [WinoPage] ·
/// page WinoPage · theme NAME|Default · appearance light|dark|system · iconstyle mono|color ·
/// size WIDTH HEIGHT · sleep MS · front · windows · switch WINDOW TITLE[|LABEL] · scroll WINDOW TITLE|top|bottom
/// Feature code can add commands with <see cref="Register"/>.
/// </summary>
public static class MacDebugBridge
{
    // The app is sandboxed, so this resolves inside ~/Library/Containers/com.winomail.macos/Data/tmp.
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "wino-debug");
    private static readonly Dictionary<string, Func<string[], Task<string>>> Commands = new(StringComparer.OrdinalIgnoreCase);
    private static IServiceProvider? _services;
    private static NSTimer? _timer;
    private static bool _busy;

    public static void Register(string name, Func<string[], Task<string>> handler) => Commands[name] = handler;

    public static void Start(IServiceProvider services)
    {
        _services = services;
        Directory.CreateDirectory(Folder);
        RegisterBuiltIns();
        // Common modes, so a modal alert (which runs the loop in the modal mode) does not stop the bridge.
        _timer = NSTimer.CreateRepeatingTimer(0.5, timer => { _ = PollAsync(); });
        NSRunLoop.Main.AddTimer(_timer, NSRunLoopMode.Common);
    }

    private static async Task PollAsync()
    {
        var path = Path.Combine(Folder, "cmd");
        if (_busy || !File.Exists(path)) return;
        _busy = true;
        try
        {
            var lines = await File.ReadAllLinesAsync(path);
            File.Delete(path);
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                string result;
                try
                {
                    result = Commands.TryGetValue(parts[0], out var handler) ? await handler(parts[1..]) : "unknown command";
                }
                catch (Exception exception)
                {
                    result = "error: " + exception;
                }
                await File.AppendAllTextAsync(Path.Combine(Folder, "out.log"), $"{DateTime.Now:HH:mm:ss} {line} -> {result}\n");
            }
            await File.AppendAllTextAsync(Path.Combine(Folder, "out.log"), "DONE\n");
        }
        finally { _busy = false; }
    }

    internal static T Get<T>() where T : notnull => _services!.GetRequiredService<T>();

    private static void RegisterBuiltIns()
    {
        Register("sleep", async args => { await Task.Delay(args.Length > 0 ? int.Parse(args[0]) : 500); return "ok"; });
        Register("snap", args => Task.FromResult(Snap(args.Length > 0 ? args[0] : "snap")));
        Register("expander", args =>
        {
            var expanders = new List<Wino.Mail.Controls.AppKit.Settings.WinoSettingsExpander>();
            void Collect(NSView view)
            {
                if (view is Wino.Mail.Controls.AppKit.Settings.WinoSettingsExpander expander) expanders.Add(expander);
                foreach (var child in view.Subviews) Collect(child);
            }
            foreach (var window in AllWindows().Where(item => item.IsVisible && item.ContentView is not null)) Collect(window.ContentView!);
            if (args.Length == 0) return Task.FromResult(string.Join(", ", expanders.Select((item, index) => $"{index}:{item.HeaderCard.Header}={item.IsExpanded}")));
            var target = expanders[int.Parse(args[0])];
            target.IsExpanded = args.Length > 1 ? bool.Parse(args[1]) : !target.IsExpanded;
            return Task.FromResult($"{target.HeaderCard.Header}={target.IsExpanded}");
        });
        Register("mode", args =>
        {
            var mode = Enum.Parse<WinoApplicationMode>(args[0], true);
            return Task.FromResult(Get<AppKitNavigationService>().ChangeApplicationMode(mode) ? "ok" : "refused");
        });
        Register("settings", args =>
        {
            var navigation = Get<AppKitNavigationService>();
            if (args.Length == 0) return Task.FromResult(navigation.ChangeApplicationMode(WinoApplicationMode.Settings) ? "ok" : "refused");
            // "settings PAGE GUID" passes an account id (Customize folder list, Mail filters).
            object? parameter = args.Length > 1 && Guid.TryParse(args[1], out var id) ? id : null;
            return Task.FromResult(navigation.Navigate(Enum.Parse<WinoPage>(args[0], true), parameter) ? "ok" : "refused");
        });
        Register("page", args => Task.FromResult(Get<AppKitNavigationService>().Navigate(Enum.Parse<WinoPage>(args[0], true)) ? "ok" : "refused"));
        Register("theme", async args =>
        {
            var themes = Get<INewThemeService>();
            var all = await themes.GetAvailableThemesAsync();
            var theme = all.FirstOrDefault(item => string.Equals(item.ThemeName, args[0], StringComparison.OrdinalIgnoreCase));
            if (theme is null) return "no theme " + args[0];
            await themes.SelectThemeAsync(theme.Id, true);
            return "ok";
        });
        Register("appearance", args =>
        {
            Get<INewThemeService>().RootTheme = args[0].ToLowerInvariant() switch
            {
                "light" => ApplicationElementTheme.Light,
                "dark" => ApplicationElementTheme.Dark,
                _ => ApplicationElementTheme.Default
            };
            return Task.FromResult("ok");
        });
        // "seedmail" adds the shared demo account with its folders and mails (MailDebugSeed), then opens Mail.
        Register("seedmail", async _ =>
        {
            var result = await Wino.Mail.ViewModels.Diagnostics.MailDebugSeed.SeedAsync(_services!);
            Get<AppKitNavigationService>().ChangeApplicationMode(WinoApplicationMode.Mail);
            return result;
        });
        // "seedstore" adds the store screenshot demo (StoreListingDebugSeed): Outlook, Gmail and iCloud accounts with mail,
        // calendars, contacts and tasks. Run it on an empty data folder.
        Register("seedstore", async _ =>
        {
            var result = await Wino.Mail.ViewModels.Diagnostics.StoreListingDebugSeed.SeedAsync(_services!);
            Get<AppKitNavigationService>().ChangeApplicationMode(WinoApplicationMode.Mail);
            return result;
        });
        // "clearattention" removes the attention state the demo's token-less Outlook and Gmail accounts get after a sync.
        Register("clearattention", async _ =>
        {
            var accounts = Get<IAccountService>();
            int cleared = 0;
            foreach (var account in await accounts.GetAccountsAsync())
            {
                if (account.AttentionReason == AccountAttentionReason.None) continue;
                account.AttentionReason = AccountAttentionReason.None;
                await accounts.UpdateAccountAsync(account);
                cleared++;
            }
            return $"cleared {cleared}";
        });
        // "wsnap NAME" captures the shell window as the window server composites it (glass and vibrancy included). It needs
        // Screen Recording permission for Wino Mail; the first call shows the system prompt.
        Register("wsnap", args =>
        {
            if (!CGPreflightScreenCaptureAccess())
            {
                CGRequestScreenCaptureAccess();
                return Task.FromResult("no screen recording permission; prompt requested");
            }
            // "wsnap NAME [TITLE]" captures the largest titled window, or the one whose title contains TITLE; a window with
            // an attached sheet is captured with the sheet over it.
            var title = string.Join(' ', args.Skip(1));
            var window = AllWindows().Where(item => item.IsVisible && item.StyleMask.HasFlag(NSWindowStyle.Titled)
                && (title.Length == 0 || item.Title.Contains(title, StringComparison.OrdinalIgnoreCase))).MaxBy(item => item.Frame.Width * item.Frame.Height);
            if (window is null) return Task.FromResult("no window");
            IntPtr handle;
            if (window.AttachedSheet is { } sheet && NSScreen.Screens.FirstOrDefault() is { } primary)
            {
                var frame = window.Frame;
                var bounds = new CoreGraphics.CGRect(frame.X, primary.Frame.Height - frame.Bottom, frame.Width, frame.Height);
                // kCGWindowListOptionOnScreenBelowWindow | kCGWindowListOptionIncludingWindow, relative to the sheet.
                handle = CGWindowListCreateImage(bounds, 12, (uint)sheet.WindowNumber, 9);
            }
            else
            {
                // kCGWindowListOptionIncludingWindow, kCGWindowImageBoundsIgnoreFraming | kCGWindowImageBestResolution
                handle = CGWindowListCreateImage(CoreGraphics.CGRect.Null, 8, (uint)window.WindowNumber, 9);
            }
            if (handle == IntPtr.Zero) return Task.FromResult("capture failed");
            using var image = ObjCRuntime.Runtime.GetINativeObject<CoreGraphics.CGImage>(handle, true)!;
            using var rep = new NSBitmapImageRep(image);
            using var data = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary());
            var file = Path.Combine(Folder, (args.Length > 0 ? args[0] : "wsnap") + ".png");
            data?.Save(NSUrl.FromFilename(file), true);
            return Task.FromResult($"{Path.GetFileName(file)} {image.Width}x{image.Height}");
        });
        // "snap2x NAME" is snap at twice the window's point size, for Retina-size store screenshots on a 1x display.
        Register("snap2x", args => Task.FromResult(Snap(args.Length > 0 ? args[0] : "snap2x", 2)));
        // "pref NAME" prints a preference; "pref NAME VALUE" sets it (bool, number, string or enum member name).
        Register("live", _ =>
        {
            var lines = Wino.Presentation.AppKit.WinoLiveObjects.Snapshot().Select(entry => $"{entry.Type}={entry.Count}({entry.Disposed}d)");
            var rss = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
            return Task.FromResult($"rss={rss}MB managed={GC.GetTotalMemory(false) / (1024 * 1024)}MB " + string.Join(' ', lines));
        });
        Register("gc", _ =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            return Task.FromResult($"managed={GC.GetTotalMemory(false) / (1024 * 1024)}MB");
        });
        Register("chain", args =>
        {
            var report = new System.Text.StringBuilder();
            foreach (var instance in Wino.Presentation.AppKit.WinoLiveObjects.Instances(args[0]).OfType<NSView>().Take(6))
            {
                if (instance.Handle == IntPtr.Zero) { report.AppendLine("disposed"); continue; }
                var chain = new List<string>();
                NSView? view = instance;
                int guard = 0;
                while (view is not null && guard++ < 40) { chain.Add(view.GetType().Name); view = view.Superview; }
                report.AppendLine($"window={(instance.Window is null ? "none" : "yes")} retain={instance.RetainCount} chain={string.Join(" < ", chain)}");
            }
            return Task.FromResult(report.ToString());
        });
        Register("roots", _ =>
        {
            var report = new System.Text.StringBuilder();
            void Dump(string name, IEnumerable<string> targets)
            {
                var groups = targets.GroupBy(t => t).Select(g => $"{g.Key.Split('.').Last()}x{g.Count()}");
                report.Append(name).Append(": ").Append(string.Join(' ', groups)).Append(Environment.NewLine);
            }
            var preferences = Get<IPreferencesService>();
            Dump("PreferenceChanged", Wino.Presentation.AppKit.WinoLiveObjects.EventTargets(preferences.GetType(), preferences, "PreferenceChanged"));
            Dump("AccentChanged", Wino.Presentation.AppKit.WinoLiveObjects.EventTargets(typeof(Wino.Presentation.AppKit.WinoStyle), null, "AccentChanged"));
            Dump("BackdropChanged", Wino.Presentation.AppKit.WinoLiveObjects.EventTargets(typeof(Wino.Presentation.AppKit.WinoStyle), null, "BackdropChanged"));
            Dump("StyleChanged", Wino.Presentation.AppKit.WinoLiveObjects.EventTargets(typeof(Wino.Presentation.AppKit.WinoIcons), null, "StyleChanged"));
            var sync = Get<ISynchronizationManager>();
            foreach (var evt in sync.GetType().GetEvents()) Dump("Sync." + evt.Name, Wino.Presentation.AppKit.WinoLiveObjects.EventTargets(sync.GetType(), sync, evt.Name));
            return Task.FromResult(report.ToString());
        });
        Register("pref", args =>
        {
            var preferences = Get<IPreferencesService>();
            var property = typeof(IPreferencesService).GetProperty(args[0]);
            if (property is null) return Task.FromResult("no preference " + args[0]);
            if (args.Length > 1)
            {
                var text = string.Join(' ', args.Skip(1));
                var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                object value = type.IsEnum ? Enum.Parse(type, text, true) : Convert.ChangeType(text, type, System.Globalization.CultureInfo.InvariantCulture);
                property.SetValue(preferences, value);
            }
            return Task.FromResult($"{args[0]}={property.GetValue(preferences)}");
        });
        Register("iconstyle", args =>
        {
            Get<IPreferencesService>().IconStyle = args[0].StartsWith("c", StringComparison.OrdinalIgnoreCase) ? WinoIconStyle.Colorful : WinoIconStyle.Monochrome;
            return Task.FromResult("ok");
        });
        Register("size", args =>
        {
            // In the background there is no main window; the largest titled window is the shell, not the status item.
            var window = NSApplication.SharedApplication.MainWindow
                ?? AllWindows().Where(item => item.IsVisible && item.StyleMask.HasFlag(NSWindowStyle.Titled)).MaxBy(item => item.Frame.Width * item.Frame.Height);
            if (window is null) return Task.FromResult("no window");
            var frame = window.Frame;
            window.SetFrame(new CoreGraphics.CGRect(frame.X, frame.Y, (nfloat)double.Parse(args[0]), (nfloat)double.Parse(args[1])), true);
            return Task.FromResult("ok");
        });
        // "wsize WIDTH HEIGHT TITLE" sizes the first visible window whose title contains TITLE, keeping its top-left corner.
        Register("wsize", args =>
        {
            var title = string.Join(' ', args.Skip(2));
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.Title.Contains(title, StringComparison.OrdinalIgnoreCase));
            if (window is null) return Task.FromResult("no window");
            var frame = window.Frame;
            var height = (nfloat)double.Parse(args[1]);
            window.SetFrame(new CoreGraphics.CGRect(frame.X, frame.Bottom - height, (nfloat)double.Parse(args[0]), height), true);
            return Task.FromResult($"{window.Frame}");
        });
        Register("front", _ =>
        {
            // Lets a full-screen capture on the Mac show Wino without granting System Events access.
            NSApplication.SharedApplication.Activate();
            foreach (var window in AllWindows().Where(item => item.IsVisible)) window.OrderFrontRegardless();
            return Task.FromResult("ok");
        });
        // "fitwide CLASS MIN" writes the views (hidden ones marked) of that window whose own fitting width is at least MIN to fitwide.txt:
        // the views that keep a window from getting narrower.
        Register("fitwide", args =>
        {
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.GetType().Name == args[0]);
            if (window?.ContentView is null) return Task.FromResult("no window");
            var minimum = double.Parse(args[1]);
            var builder = new System.Text.StringBuilder();
            void Walk(NSView view, int depth)
            {
                var width = view.FittingSize.Width;
                if (width >= minimum)
                    builder.Append(' ', depth * 2).Append(view.GetType().Name).Append(" fit=").Append(Math.Round(width))
                        .Append(" frame=").Append(Math.Round(view.Frame.Width)).Append(view.Hidden ? " hidden" : string.Empty)
                        .Append(' ').Append(view.AccessibilityIdentifier)
                        .Append(view is NSTextField field ? $" \"{field.StringValue}\" lines={field.MaximumNumberOfLines} hres={view.GetContentCompressionResistancePriority(NSLayoutConstraintOrientation.Horizontal)}" : string.Empty)
                        .AppendLine();
                foreach (var child in view.Subviews) Walk(child, depth + 1);
            }
            Walk(window.ContentView, 0);
            File.WriteAllText(Path.Combine(Folder, "fitwide.txt"), builder.ToString());
            return Task.FromResult("fitwide.txt");
        });
        // "tree CLASS [DEPTH]" writes the view tree of the first visible window of that class to tree.txt.
        Register("tree", args =>
        {
            // "tree TYPE|TITLE-PREFIX [DEPTH]": a sheet is a plain NSWindow like the status item, so its title picks it.
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.GetType().Name == args[0])
                ?? AllWindows().FirstOrDefault(item => item.IsVisible && item.Title.StartsWith(args[0], StringComparison.OrdinalIgnoreCase));
            if (window?.ContentView is null) return Task.FromResult("no window");
            int maxDepth = args.Length > 1 ? int.Parse(args[1]) : 12;
            var builder = new System.Text.StringBuilder();
            void Walk(NSView view, int depth)
            {
                builder.Append(' ', depth * 2).Append(view.GetType().Name).Append(' ').Append(view.Frame.ToString())
                    .Append(view.Hidden ? " hidden" : string.Empty).AppendLine();
                if (depth < maxDepth) foreach (var child in view.Subviews) Walk(child, depth + 1);
            }
            Walk(window.ContentView, 0);
            File.WriteAllText(Path.Combine(Folder, "tree.txt"), builder.ToString());
            return Task.FromResult("tree.txt");
        });
        // "lsnap NAME" renders each window's layer tree instead of its drawing, for views that
        // cacheDisplay leaves blank (layer-backed scroll content).
        Register("lsnap", args =>
        {
            var saved = new List<string>();
            int index = 0;
            foreach (var window in AllWindows().Where(item => item.IsVisible && item.ContentView is not null))
            {
                var view = window.ContentView!.Superview ?? window.ContentView!;
                view.LayoutSubtreeIfNeeded();
                view.DisplayIfNeeded();
                if (view.Layer is null) continue;
                nfloat scale = window.BackingScaleFactor;
                int width = (int)(view.Bounds.Width * scale), height = (int)(view.Bounds.Height * scale);
                using var space = CoreGraphics.CGColorSpace.CreateSrgb();
                using var context = new CoreGraphics.CGBitmapContext(null, width, height, 8, width * 4, space, CoreGraphics.CGImageAlphaInfo.PremultipliedFirst);
                context.ScaleCTM(scale, scale);
                if (view.IsFlipped) { context.TranslateCTM(0, view.Bounds.Height); context.ScaleCTM(1, -1); }
                view.Layer.RenderInContext(context);
                using var image = context.ToImage();
                if (image is null) continue;
                var rep = new NSBitmapImageRep(image);
                using var data = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary());
                var name = args.Length > 0 ? args[0] : "lsnap";
                var file = Path.Combine(Folder, index == 0 ? $"{name}.png" : $"{name}-{index}.png");
                data?.Save(NSUrl.FromFilename(file), true);
                saved.Add($"{Path.GetFileName(file)} ({window.GetType().Name})");
                index++;
            }
            return Task.FromResult(saved.Count == 0 ? "no layer-backed windows" : string.Join(", ", saved));
        });
        // "dsnap CLASS NAME" renders the document view of the largest scroll view in that window.
        Register("dsnap", args =>
        {
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.GetType().Name == args[0]);
            if (window?.ContentView is null) return Task.FromResult("no window");
            NSScrollView? best = null;
            void Find(NSView view)
            {
                if (view is NSScrollView scroll && !scroll.Hidden && scroll.DocumentView is not null
                    && (best is null || scroll.Frame.Width * scroll.Frame.Height > best.Frame.Width * best.Frame.Height)) best = scroll;
                foreach (var child in view.Subviews) Find(child);
            }
            Find(window.ContentView);
            if (best?.DocumentView is not { } document) return Task.FromResult("no scroll view");
            document.LayoutSubtreeIfNeeded();
            var rep = document.BitmapImageRepForCachingDisplayInRect(document.Bounds);
            if (rep is null) return Task.FromResult("empty");
            document.CacheDisplay(document.Bounds, rep);
            using var data = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary());
            var file = Path.Combine(Folder, (args.Length > 1 ? args[1] : "dsnap") + ".png");
            data?.Save(NSUrl.FromFilename(file), true);
            return Task.FromResult(Path.GetFileName(file) + " " + document.Bounds.ToString());
        });
        // "menus" lists the main menu titles and their items.
        Register("menus", _ => Task.FromResult(string.Join(" || ",
            (NSApplication.SharedApplication.MainMenu?.Items ?? []).Select(item =>
                $"{item.Submenu?.Title ?? item.Title}: " + string.Join(", ", (item.Submenu?.Items ?? []).Where(child => !child.IsSeparatorItem).Select(child => child.Title + (child.Hidden ? "[hidden]" : "") + (child.Alternate ? "[alt]" : "")))))));
        // "raise TITLE" activates the app and brings the first visible window whose title contains TITLE to the front.
        Register("raise", args =>
        {
            var title = string.Join(' ', args);
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.Title.Contains(title, StringComparison.OrdinalIgnoreCase));
            if (window is null) return Task.FromResult("no window");
            NSApplication.SharedApplication.Activate();
            window.MakeKeyAndOrderFront(null);
            return Task.FromResult($"{window.Frame}");
        });
        // "tooltips [WINDOW TITLE]" writes the tooltips of the visible views and toolbar items of the first visible titled
        // window (or the one whose title contains WINDOW TITLE) to tooltips.txt, segmented controls per segment.
        Register("tooltips", args =>
        {
            var title = string.Join(' ', args);
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.StyleMask.HasFlag(NSWindowStyle.Titled)
                && (title.Length == 0 || item.Title.Contains(title, StringComparison.OrdinalIgnoreCase)));
            if (window?.ContentView is null) return Task.FromResult("no window");
            var tips = new List<string>();
            foreach (var item in window.Toolbar?.Items ?? [])
                if (!string.IsNullOrEmpty(item.ToolTip)) tips.Add("toolbar: " + item.ToolTip);
            void Walk(NSView view)
            {
                if (view.IsHiddenOrHasHiddenAncestor) return;
                if (!string.IsNullOrEmpty(view.ToolTip)) tips.Add($"{view.GetType().Name}: {view.ToolTip}");
                if (view is NSSegmentedControl segments)
                    for (nint index = 0; index < segments.SegmentCount; index++)
                        if (segments.GetToolTip(index) is { Length: > 0 } tip) tips.Add($"{view.GetType().Name}[{index}]: {tip}");
                foreach (var child in view.Subviews) Walk(child);
            }
            Walk(window.ContentView.Superview ?? window.ContentView);
            File.WriteAllLines(Path.Combine(Folder, "tooltips.txt"), tips);
            return Task.FromResult($"tooltips.txt ({tips.Count})");
        });
        Register("windows", _ => Task.FromResult(string.Join(" | ",
            AllWindows().Where(item => item.IsVisible).Select(item => $"{item.GetType().Name} '{item.Title}' {item.Frame.Width}x{item.Frame.Height}"))));
        // press WINDOW TITLE|BUTTON TITLE: presses the first enabled button with that title in the visible window with that
        // title. "type:NSPanel" selects windows by class, and an empty or * title searches every visible window.
        Register("press", args => Task.FromResult(Press(string.Join(' ', args))));
        // key NAME [command] [control] [alt] [shift]: posts a key down and up to the key window through the event queue, so
        // monitors, key equivalents and the first responder see it as a typed key. NAME is a stored key name (F6, Number1,
        // Down, Enter, Escape, Tab, 219).
        Register("key", async args =>
        {
            if (args.Length == 0 || !Wino.Platform.MacOS.Services.MacHotKeyKeys.TryGetKeyCode(args[0], out var keyCode)) return "usage: key NAME [command] [control] [alt] [shift]";
            var window = NSApplication.SharedApplication.KeyWindow ?? NSApplication.SharedApplication.MainWindow;
            if (window is null) return "no key window";
            NSEventModifierMask flags = 0;
            foreach (var modifier in args.Skip(1))
                flags |= modifier.ToLowerInvariant() switch
                {
                    "command" or "cmd" => NSEventModifierMask.CommandKeyMask,
                    "control" or "ctrl" => NSEventModifierMask.ControlKeyMask,
                    "alt" or "option" => NSEventModifierMask.AlternateKeyMask,
                    "shift" => NSEventModifierMask.ShiftKeyMask,
                    _ => 0
                };
            var characters = KeyCharacters(args[0]);
            if (KeyCodeIsFunction(args[0])) flags |= NSEventModifierMask.FunctionKeyMask;
            foreach (var type in new[] { NSEventType.KeyDown, NSEventType.KeyUp })
            {
                var keyEvent = NSEvent.KeyEvent(type, CoreGraphics.CGPoint.Empty, flags, NSProcessInfo.ProcessInfo.SystemUptime, window.WindowNumber, null,
                    characters, characters, false, keyCode);
                if (keyEvent is not null) NSApplication.SharedApplication.PostEvent(keyEvent, false);
            }
            await Task.Delay(400);
            return Responder();
        });
        // responder: the key window and its first responder (type, accessibility role and label, a table's selected rows).
        Register("responder", _ => Task.FromResult(Responder()));
        // drawer-menu ROW|ITEM: runs an item of a visible drawer row's menu (Remind me, Repeat, Priority, Categories), as a click does.
        Register("drawer-menu", args => Task.FromResult(DrawerMenu(string.Join(' ', args))));
        // choose WINDOW TITLE|ITEM TITLE: selects an item of the first visible pop-up button in that window that has it, and
        // sends the pop-up's action as a selection does.
        Register("choose", args => Task.FromResult(Choose(string.Join(' ', args))));
        // switch WINDOW TITLE|LABEL: clicks the visible switch with that accessibility label, as a click does.
        // switch WINDOW TITLE: lists the window's visible switches as LABEL=on|off(enabled|disabled).
        Register("switch", args => Task.FromResult(Switch(string.Join(' ', args))));
        // scroll WINDOW TITLE|top|bottom: scrolls the window's widest vertical scroll view, for snapshots of long pages.
        Register("scroll", args =>
        {
            var parts = string.Join(' ', args).Split('|', 2);
            if (parts.Length != 2) return Task.FromResult("usage: scroll WINDOW TITLE|top|bottom");
            var window = AllWindows().FirstOrDefault(item => item.IsVisible && item.Title == parts[0].Trim());
            if (window?.ContentView is null) return Task.FromResult("no window");
            var scrolls = new List<NSScrollView>();
            void Collect(NSView view)
            {
                if (view is NSScrollView { HasVerticalScroller: true, DocumentView: not null } found) scrolls.Add(found);
                foreach (var child in view.Subviews.Where(child => !child.Hidden)) Collect(child);
            }
            Collect(window.ContentView);
            // The widest one is the page; a sidebar is a narrower scroll view.
            if (scrolls.MaxBy(item => item.Frame.Width) is not { } scroll) return Task.FromResult("no scroll view");
            var document = scroll.DocumentView!;
            var y = parts[1].Trim() == "bottom" ? Math.Max(0, document.Frame.Height - scroll.ContentView.Bounds.Height) : 0;
            scroll.ContentView.ScrollToPoint(new CoreGraphics.CGPoint(0, y));
            scroll.ReflectScrolledClipView(scroll.ContentView);
            return Task.FromResult($"y={y}");
        });
    }

    private static bool KeyCodeIsFunction(string name)
        => name.Length >= 2 && name[0] is 'F' or 'f' && int.TryParse(name.AsSpan(1), out _)
           || name.ToUpperInvariant() is "UP" or "DOWN" or "LEFT" or "RIGHT" or "HOME" or "END" or "PAGEUP" or "PAGEDOWN";

    private static string KeyCharacters(string name)
    {
        var upper = name.ToUpperInvariant();
        if (upper.Length >= 2 && upper[0] == 'F' && int.TryParse(upper.AsSpan(1), out var function)) return ((char)(0xF704 + function - 1)).ToString();
        return upper switch
        {
            "UP" => "\uF700",
            "DOWN" => "\uF701",
            "LEFT" => "\uF702",
            "RIGHT" => "\uF703",
            "HOME" => "\uF729",
            "END" => "\uF72B",
            "PAGEUP" => "\uF72C",
            "PAGEDOWN" => "\uF72D",
            "ENTER" => "\r",
            "TAB" => "\t",
            "ESCAPE" => "\u001b",
            "SPACE" => " ",
            "BACK" => "\u007f",
            _ => Wino.Platform.MacOS.Services.MacHotKeyKeys.Display(name).ToLowerInvariant()
        };
    }

    private static string Responder()
    {
        var window = NSApplication.SharedApplication.KeyWindow ?? NSApplication.SharedApplication.MainWindow;
        if (window is null) return "no key window";
        var responder = window.FirstResponder;
        var view = responder is NSText { FieldEditor: true, Delegate: NSView edited } ? edited : responder as NSView;
        var description = responder?.GetType().Name ?? "none";
        if (view is not null)
        {
            var label = view.AccessibilityLabel;
            for (var parent = view.Superview; string.IsNullOrEmpty(label) && parent is not null; parent = parent.Superview) label = parent.AccessibilityLabel;
            description += $" role={view.AccessibilityRole} label='{label}'";
        }
        if (view is NSTableView table) description += $" rows={table.RowCount} selected=[{string.Join(",", table.SelectedRows.ToArray())}]";
        return $"window='{window.Title}' responder={description}";
    }

    private static string Switch(string spec)
    {
        var parts = spec.Split('|', 2);
        var title = parts[0].Trim();
        var switches = new List<NSSwitch>();
        void Collect(NSView view)
        {
            if (view is NSSwitch item) switches.Add(item);
            foreach (var child in view.Subviews.Where(child => !child.Hidden)) Collect(child);
        }
        foreach (var window in AllWindows().Where(item => item.IsVisible && item.ContentView is not null && (item.Title == title || title is "*")))
            Collect(window.ContentView!);
        if (parts.Length == 1)
            return string.Join("; ", switches.Select(item => $"{item.AccessibilityLabel}={(item.State == 1 ? "on" : "off")}({(item.Enabled ? "enabled" : "disabled")})"));
        var target = switches.FirstOrDefault(item => item.AccessibilityLabel == parts[1].Trim());
        if (target is null) return "no switch " + parts[1].Trim();
        if (!target.Enabled) return "disabled " + parts[1].Trim();
        target.PerformClick(target);
        return $"{target.AccessibilityLabel}={(target.State == 1 ? "on" : "off")}";
    }

    private static string Choose(string spec)
    {
        var parts = spec.Split('|', 2);
        if (parts.Length != 2) return "usage: choose WINDOW TITLE|ITEM TITLE";
        var title = parts[0].Trim();
        var item = parts[1].Trim();
        foreach (var window in AllWindows().Where(candidate => candidate.IsVisible && candidate.ContentView is not null && (candidate.Title == title || title is "*")))
        {
            var popup = FindPopUp(window.ContentView!, item);
            if (popup is null) continue;
            popup.SelectItem(item);
            popup.SendAction(popup.Action, popup.Target);
            return "chose " + item;
        }
        return "no pop-up with " + item + " in " + title;
    }

    private static NSPopUpButton? FindPopUp(NSView view, string item)
    {
        if (view is NSPopUpButton popup && !popup.Hidden && popup.ItemTitles().Contains(item)) return popup;
        foreach (var child in view.Subviews.Where(child => !child.Hidden))
        {
            var found = FindPopUp(child, item);
            if (found is not null) return found;
        }
        return null;
    }

    private static string DrawerMenu(string spec)
    {
        var parts = spec.Split('|', 2);
        if (parts.Length != 2) return "usage: drawer-menu ROW|ITEM";
        var label = parts[0].Trim();
        var item = parts[1].Trim();
        Wino.Mail.Controls.AppKit.ToDo.WinoDrawerActionRow? found = null;
        void Collect(NSView view)
        {
            if (view.Hidden || found is not null) return;
            if (view is Wino.Mail.Controls.AppKit.ToDo.WinoDrawerActionRow drawerRow && drawerRow.Text == label && drawerRow.Menu is not null)
            {
                found = drawerRow;
                return;
            }
            foreach (var child in view.Subviews) Collect(child);
        }
        foreach (var window in AllWindows().Where(candidate => candidate.IsVisible && candidate.ContentView is not null))
            Collect(window.ContentView!);
        if (found?.Menu is not { } menu) return "no visible drawer row " + label;
        var index = Array.FindIndex(menu.Items, candidate => candidate.Title == item);
        if (index < 0) return "no item " + item + " in " + label;
        menu.PerformActionForItem(index);
        return "ran " + item;
    }

    private static string Press(string spec)
    {
        var parts = spec.Split('|', 2);
        if (parts.Length != 2) return "usage: press WINDOW TITLE|BUTTON TITLE";
        var title = parts[0].Trim();
        var anyWindow = title is "" or "*";
        var byType = title.StartsWith("type:", StringComparison.Ordinal) ? title[5..] : null;
        var windows = AllWindows().Where(item => item.IsVisible && item.ContentView is not null
            && (anyWindow || (byType is null ? item.Title == title : item.GetType().Name == byType)));
        foreach (var window in windows)
        {
            var button = FindButton(window.ContentView!, parts[1].Trim());
            if (button is null) continue;
            button.PerformClick(button);
            return "pressed " + parts[1];
        }
        return "no button " + parts[1] + " in " + (anyWindow ? "any window" : title);
    }

    private static NSButton? FindButton(NSView view, string title)
    {
        if (view is NSButton button && button.Title == title && button.Enabled) return button;
        foreach (var child in view.Subviews.Where(child => !child.Hidden))
        {
            var found = FindButton(child, title);
            if (found is not null) return found;
        }
        return null;
    }

    private static NSWindow[] AllWindows() => NSApplication.SharedApplication.DangerousWindows.ToArray();

    /// <summary>Renders every visible app window (frame view included, so the toolbar shows) to PNG.</summary>
    public static string Snap(string name, int scale = 1)
    {
        var saved = new List<string>();
        int index = 0;
        foreach (var window in AllWindows().Where(item => item.IsVisible && item.ContentView is not null))
        {
            var view = window.ContentView!.Superview ?? window.ContentView!;
            view.LayoutSubtreeIfNeeded();
            var rep = scale == 1 ? view.BitmapImageRepForCachingDisplayInRect(view.Bounds) : ScaledRep(view.Bounds.Size, scale);
            if (rep is null) continue;
            view.CacheDisplay(view.Bounds, rep);
            using var data = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png, new NSDictionary());
            var file = Path.Combine(Folder, index == 0 ? $"{name}.png" : $"{name}-{index}.png");
            data?.Save(NSUrl.FromFilename(file), true);
            saved.Add($"{Path.GetFileName(file)} ({window.GetType().Name})");
            index++;
        }
        return saved.Count == 0 ? "no visible windows" : string.Join(", ", saved);
    }

    private const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    [System.Runtime.InteropServices.DllImport(CoreGraphicsLibrary)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)]
    private static extern bool CGPreflightScreenCaptureAccess();

    [System.Runtime.InteropServices.DllImport(CoreGraphicsLibrary)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.I1)]
    private static extern bool CGRequestScreenCaptureAccess();

    // Deprecated in favour of ScreenCaptureKit but still present; this is a debug-only capture path.
    [System.Runtime.InteropServices.DllImport(CoreGraphicsLibrary)]
    private static extern IntPtr CGWindowListCreateImage(CoreGraphics.CGRect bounds, uint listOption, uint windowId, uint imageOption);

    // A bitmap with more pixels than points: cacheDisplay then draws the view at that scale.
    private static NSBitmapImageRep ScaledRep(CoreGraphics.CGSize size, int scale)
    {
        var rep = new NSBitmapImageRep(IntPtr.Zero, (nint)(size.Width * scale), (nint)(size.Height * scale), 8, 4, true, false, "NSDeviceRGBColorSpace", 0, 0);
        rep.Size = size;
        return rep;
    }
}
#endif

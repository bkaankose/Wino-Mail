using AppKit;
using CoreGraphics;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.ObjectModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Calendar;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Common;
using Wino.Core.Domain.Models.Contacts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Presentation.AppKit;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Common.Data;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>
/// Native dialogs: NSAlert sheets for prompts, window sheets for pickers and small forms, attached
/// to the key window (main window or Settings window). Specialized editors that are not ported yet
/// say so with a message instead of failing silently (docs/macos-design-decisions.md, A13/A14).
/// </summary>
public sealed partial class AppKitDialogService(IDispatcher dispatcher, Func<NSWindow?> owner, Action<Exception> error, IServiceProvider? services = null) : IMailDialogService
{
    private readonly SemaphoreSlim _presentations = new(1, 1);

    /// <summary>
    /// The window a new sheet hangs from: the key window, or the deepest sheet already attached to it.
    /// A sheet begun on a window that already shows one is queued by AppKit until the first closes, so
    /// a panel opened from a sheet (the event editor's Add attachment) never appeared and held the
    /// presentation gate for good.
    /// </summary>
    private NSWindow ResolveOwner() => ResolveOwner(false);

    /// <param name="preferSetupWindow">
    /// Account setup prompts (progress, server certificates) belong to the open Add account window even when another
    /// window happens to be key, for example after the user clicked the shell while the account was being added.
    /// </param>
    private NSWindow ResolveOwner(bool preferSetupWindow)
    {
        var key = NSApplication.SharedApplication.KeyWindow;
        var window = (preferSetupWindow ? VisibleSetupWindow() : null)
            ?? (key is { IsVisible: true } && key.StyleMask.HasFlag(NSWindowStyle.Titled) ? key : null)
            ?? owner() ?? NSApplication.SharedApplication.MainWindow ?? throw new InvalidOperationException("No owning window is available.");
        while (window.AttachedSheet is { } sheet) window = sheet;
        return window;
    }

    private static NSWindow? VisibleSetupWindow()
        => AppWindows.All().OfType<WelcomeWindow>().FirstOrDefault(window => window.IsVisible);

    private async Task<T> PresentAsync<T>(Func<NSWindow, Task<T>> present, bool preferSetupWindow = false)
    {
        await _presentations.WaitAsync();
        try
        {
            Task<T>? operation = null;
            await dispatcher.ExecuteOnUIThread(() => operation = present(ResolveOwner(preferSetupWindow)));
            return await operation!;
        }
        finally { _presentations.Release(); }
    }

    private Task<int> AlertAsync(string title, string description, string[] buttons, NSView? accessory = null,
        NSAlertStyle style = NSAlertStyle.Informational, Action<NSAlert>? configure = null, Action<NSAlert>? completed = null) => PresentAsync(window =>
    {
        var alert = new NSAlert { MessageText = title ?? string.Empty, InformativeText = description ?? string.Empty, AlertStyle = style, AccessoryView = accessory };
        foreach (string button in buttons) alert.AddButton(button);
        configure?.Invoke(alert);
        var completion = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        NSObject? closing = null;
        closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => window.EndSheet(alert.Window, NSModalResponse.Cancel), window);
        alert.BeginSheet(window, response =>
        {
            if (closing is not null) { NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose(); }
            completed?.Invoke(alert);
            completion.TrySetResult(response == (nint)(long)NSModalResponse.Cancel ? -1 : (int)response - 1000);
            alert.Dispose();
        });
        return completion.Task;
    });

    private static NSAlertStyle StyleFor(WinoCustomMessageDialogIcon? icon) => icon switch
    {
        WinoCustomMessageDialogIcon.Warning or WinoCustomMessageDialogIcon.Error => NSAlertStyle.Warning,
        _ => NSAlertStyle.Informational
    };

    public async Task<bool> ShowConfirmationDialogAsync(string question, string title, string confirmationButtonTitle)
    {
        // The shared "Yes" stays on Windows; Mac alerts name the action (HIG), so a known destructive confirmation
        // gets its verb and the destructive button style.
        var isDiscardDraft = title == Translator.DialogMessage_DiscardDraftConfirmationTitle && confirmationButtonTitle == Translator.Buttons_Yes;
        var confirm = isDiscardDraft ? Translator.Buttons_Discard : confirmationButtonTitle;
        return await AlertAsync(title, question, [confirm, Translator.Buttons_Cancel],
            configure: isDiscardDraft ? alert => alert.Buttons[0].HasDestructiveAction = true : null) == 0;
    }

    public async Task<bool?> ShowAccessibilityModeOfferAsync()
    {
        // Not now, Escape and the window closing are all an answer; the offer is never shown again.
        return await AlertAsync(Translator.AccessibilityMode_OfferTitle, Translator.AccessibilityMode_OfferMessage,
            [Translator.AccessibilityMode_OfferTurnOn, Translator.AccessibilityMode_OfferNotNow],
            configure: alert => alert.Buttons[1].KeyEquivalent = "\u001b") == 0;
    }

    public async Task<bool?> ShowProductHuntLaunchAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "ProductHunt", "Postcard.png");
        NSImageView? picture = null;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            var size = new CGSize(440, 191);
            picture = new NSImageView(new CGRect(CGPoint.Empty, size))
            {
                Image = new NSImage(path) { Size = size },
                ImageScaling = NSImageScale.ProportionallyUpOrDown,
                AccessibilityElement = false
            };
        });
        try
        {
            var text = string.Join("\n\n", Translator.ProductHuntLaunch_Message, Translator.ProductHuntLaunch_Story, Translator.ProductHuntLaunch_Signature);
            return await AlertAsync(Translator.ProductHuntLaunch_Title, text, [Translator.ProductHuntLaunch_Open, Translator.Buttons_Close], picture,
                configure: alert => alert.Buttons[1].KeyEquivalent = "\u001b") == 0;
        }
        finally { await dispatcher.ExecuteOnUIThread(() => picture?.Dispose()); }
    }

    public async Task ShowMessageAsync(string message, string title, WinoCustomMessageDialogIcon icon) =>
        await AlertAsync(title, message, [Translator.Buttons_OK], style: StyleFor(icon));

    public async Task<ThreeButtonDialogResult> ShowThreeButtonDialogAsync(string title, string description, string primaryButtonText, string secondaryButtonText, string cancelButtonText, WinoCustomMessageDialogIcon? icon = null) =>
        await AlertAsync(title, description, [primaryButtonText, secondaryButtonText, cancelButtonText], style: StyleFor(icon)) switch
        {
            0 => ThreeButtonDialogResult.Primary,
            1 => ThreeButtonDialogResult.Secondary,
            _ => ThreeButtonDialogResult.Cancel
        };

    public async Task<bool> ShowOpenLinkConfirmationAsync(string? linkText, System.Uri originalUri, System.Uri cleanedUri, int removedParameterCount, string? browserName)
        => await AlertAsync(Translator.OpenLinkDialog_Title,
            Wino.Core.Domain.Models.Reader.OpenLinkConfirmationText.GetMessage(linkText, cleanedUri, removedParameterCount, browserName),
            [Translator.OpenLinkDialog_OpenLink, Translator.Buttons_Cancel]) == 0;

    public async Task<bool> ShowWinoCustomMessageDialogAsync(string title, string description, string approveButtonText, WinoCustomMessageDialogIcon? icon, string cancelButtonText = "", string dontAskAgainConfigurationKey = "")
    {
        var configuration = services?.GetService<IConfigurationService>();
        bool dontAsk = !string.IsNullOrEmpty(dontAskAgainConfigurationKey) && configuration is not null;
        // Same contract as Windows: a key already marked "don't ask again" answers without showing.
        if (dontAsk && configuration!.Get(dontAskAgainConfigurationKey, false)) return false;

        bool suppressed = false;
        var buttons = string.IsNullOrEmpty(cancelButtonText) ? new[] { approveButtonText } : new[] { approveButtonText, cancelButtonText };
        var result = await AlertAsync(title, description, buttons, style: StyleFor(icon),
            configure: alert =>
            {
                if (!dontAsk) return;
                alert.ShowsSuppressionButton = true;
                alert.SuppressionButton.Title = Translator.Dialog_DontAskAgain;
            },
            completed: alert => suppressed = dontAsk && alert.SuppressionButton?.State == NSCellStateValue.On);
        if (suppressed) configuration!.Set(dontAskAgainConfigurationKey, true);
        return result == 0;
    }

    public async Task<string> ShowTextInputDialogAsync(string currentInput, string dialogTitle, string dialogDescription, string primaryButtonText)
    {
        NSTextField? field = null;
        await dispatcher.ExecuteOnUIThread(() => field = new NSTextField(new CGRect(0, 0, 320, 24)) { StringValue = currentInput ?? string.Empty });
        try
        {
            if (await AlertAsync(dialogTitle, dialogDescription, [primaryButtonText, Translator.Buttons_Cancel], field,
                    configure: alert => alert.Window.InitialFirstResponder = field) != 0) return null!;
            string? input = null;
            await dispatcher.ExecuteOnUIThread(() => input = field!.StringValue);
            return input!;
        }
        finally { await dispatcher.ExecuteOnUIThread(() => field?.Dispose()); }
    }

    public void InfoBarMessage(string title, string message, InfoBarMessageType messageType) => ShowNotice(title, message, messageType);
    public void InfoBarMessage(string title, string message, InfoBarMessageType messageType, string actionButtonText, Action action) => ShowActionNotice(title, message, actionButtonText, action);

    /// <summary>
    /// Info-bar messages show inline at the top of the issuing window (Windows ShellInfoBar), with an
    /// alert only when no titled window can host the bar.
    /// </summary>
    private async void ShowNotice(string title, string message, InfoBarMessageType type)
    {
        try
        {
            bool shown = false;
            await dispatcher.ExecuteOnUIThread(() => shown = InlineInfoBarPresenter.TryShow(InfoBarWindow(), title, message, type));
            if (!shown) await AlertAsync(title, message, [Translator.Buttons_OK], style: type is InfoBarMessageType.Error or InfoBarMessageType.Warning ? NSAlertStyle.Warning : NSAlertStyle.Informational);
        }
        catch (Exception exception) { error(exception); }
    }

    private async void ShowActionNotice(string title, string message, string button, Action action)
    {
        try
        {
            bool shown = false;
            await dispatcher.ExecuteOnUIThread(() => shown = InlineInfoBarPresenter.TryShow(InfoBarWindow(), title, message, InfoBarMessageType.Information, button, action));
            if (!shown && await ShowConfirmationDialogAsync(message, title, button)) action();
        }
        catch (Exception exception) { error(exception); }
    }

    /// <summary>A message the shared code sent through the messenger; a keyed one stays until closed (MacInfoBarMessageRelay).</summary>
    internal async void ShowRequestedInfoBar(Wino.Core.Domain.Messaging.Client.Shell.InfoBarMessageRequested message)
    {
        try
        {
            var title = message.Title ?? string.Empty;
            var text = message.Message ?? string.Empty;
            var action = !string.IsNullOrEmpty(message.ActionButtonTitle) ? message.Action : null;
            bool shown = false;
            await dispatcher.ExecuteOnUIThread(() => shown = InlineInfoBarPresenter.TryShow(InfoBarWindow(), title, text, message.Severity,
                action is null ? null : message.ActionButtonTitle, action, message.CloseKey));
            if (shown) return;

            if (action is not null) { if (await ShowConfirmationDialogAsync(text, title, message.ActionButtonTitle)) action(); }
            else await AlertAsync(title, text, [Translator.Buttons_OK], style: message.Severity is InfoBarMessageType.Error or InfoBarMessageType.Warning ? NSAlertStyle.Warning : NSAlertStyle.Informational);
        }
        catch (Exception exception) { error(exception); }
    }

    /// <summary>The key window, or the window a sheet hangs from, else the main window.</summary>
    private NSWindow? InfoBarWindow()
    {
        var key = NSApplication.SharedApplication.KeyWindow;
        if (key is { IsSheet: true }) key = key.SheetParent;
        if (key is { IsVisible: true } && key.StyleMask.HasFlag(NSWindowStyle.Titled)) return key;
        return owner() ?? NSApplication.SharedApplication.MainWindow;
    }

    private static string NotYetOnMac => Translator.MacOS_FeatureNotAvailable;

    public void ShowNotSupportedMessage() => ShowNotice(Translator.Info_UnsupportedFunctionalityTitle, NotYetOnMac, InfoBarMessageType.Information);
    public void ShowReadOnlyCalendarMessage() => ShowNotice(Translator.CalendarReadOnly_Title, Translator.CalendarReadOnly_Message, InfoBarMessageType.Warning);

    public async Task<CalendarEventTargetType?> ShowRecurringEventDeleteDialogAsync() =>
        await AlertAsync(Translator.DialogMessage_DeleteRecurringEventTitle, Translator.DialogMessage_DeleteRecurringEventMessage,
            [Translator.CalendarContextMenu_ThisEventOnly, Translator.CalendarContextMenu_AllEventsInSeries, Translator.Buttons_Cancel],
            style: NSAlertStyle.Warning) switch
        {
            0 => CalendarEventTargetType.Single,
            1 => CalendarEventTargetType.Series,
            _ => null
        };

    public Task<bool> ShowHardDeleteConfirmationAsync()
        => ShowWinoCustomMessageDialogAsync(Translator.DialogMessage_HardDeleteConfirmationMessage, Translator.DialogMessage_HardDeleteConfirmationTitle,
            Translator.Buttons_Yes, WinoCustomMessageDialogIcon.Warning, Translator.Buttons_No);

    #region File panels

    private Task<string[]> PickPathsAsync(bool directory, bool multiple, params object[] typeFilters) => PresentAsync(window =>
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.CanChooseDirectories = directory; panel.CanChooseFiles = !directory; panel.AllowsMultipleSelection = multiple;
        var extensions = typeFilters.OfType<string>().Select(value => value.TrimStart('.')).Where(value => value.Length > 0 && value != "*").ToArray();
#pragma warning disable CA1422 // AllowedFileTypes keeps extension filters simple; UTType mapping is not needed here.
        if (extensions.Length > 0) panel.AllowedFileTypes = extensions;
#pragma warning restore CA1422
        var completion = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => panel.Cancel(null), window);
        panel.BeginSheet(window, response =>
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose();
            completion.TrySetResult((long)response == 1 ? panel.Urls.Select(url => url.Path!).ToArray() : Array.Empty<string>());
            panel.Dispose();
        });
        return completion.Task;
    });

    public async Task<string> PickWindowsFolderAsync() => (await PickPathsAsync(true, false)).FirstOrDefault()!;

    public async Task<byte[]> PickWindowsFileContentAsync(params object[] typeFilters)
    {
        // Like Windows, a cancelled pick is an empty array; shared callers test Length, not null.
        string? path = (await PickPathsAsync(false, false, typeFilters)).FirstOrDefault();
        return path is null ? [] : await File.ReadAllBytesAsync(path);
    }

    public async Task<List<SharedFile>> PickFilesAsync(params object[] typeFilters)
    {
        var result = new List<SharedFile>();
        foreach (string path in await PickPathsAsync(false, true, typeFilters)) result.Add(new(path, await File.ReadAllBytesAsync(path)));
        return result;
    }

    public async Task<List<PickedFileMetadata>> PickFilesMetadataAsync(params object[] typeFilters) =>
        (await PickFilePathsAsync(typeFilters)).Select(path => new PickedFileMetadata(path, new FileInfo(path).Length)).ToList();

    private Task<string[]> PickFilePathsAsync(object[] typeFilters)
    {
#if DEBUG
        if (DebugPickedFile is { } file) return Task.FromResult<string[]>([file]);
#endif
        return PickPathsAsync(false, true, typeFilters);
    }

    /// <summary>
    /// Returns the exact file URL the user confirmed. The sandbox grants write access to that path
    /// only, so callers must write there and not to another name in the same folder.
    /// </summary>
    public Task<string> PickFilePathAsync(string saveFileName) => PresentAsync(window =>
    {
        var panel = NSSavePanel.SavePanel; panel.NameFieldStringValue = saveFileName;
        panel.CanCreateDirectories = true;
        // Keep the suggested extension when the user renames the file, so the matching open panel
        // (for example the .winosnap filter on restore) still finds it. Other types stay allowed.
        var extension = Path.GetExtension(saveFileName).TrimStart('.');
        if (extension.Length > 0)
        {
#pragma warning disable CA1422 // AllowedFileTypes keeps extension filters simple; UTType mapping is not needed here.
            panel.AllowedFileTypes = [extension];
#pragma warning restore CA1422
            panel.AllowsOtherFileTypes = true;
        }
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = NSNotificationCenter.DefaultCenter.AddObserver(NSWindow.WillCloseNotification, _ => panel.Cancel(null), window);
        panel.BeginSheet(window, response => { NSNotificationCenter.DefaultCenter.RemoveObserver(closing); closing.Dispose(); completion.TrySetResult((long)response == 1 ? panel.Url?.Path! : null!); panel.Dispose(); });
        return completion.Task;
    });

    #endregion

    #region Pickers

    public async Task<IMailItemFolder?> ShowMoveMailFolderDialogAsync(List<IMailItemFolder> availableFolders)
    {
        var picked = await PickAsync(Translator.MoveMailDialog_Title, null, availableFolders,
            folder => folder.ChildFolders ?? (IEnumerable<IMailItemFolder>)Array.Empty<IMailItemFolder>(),
            folder => folder.ResolvedDisplayName ?? string.Empty,
            folder => WinoIcons.Image(SpecialFolderGlyphs.GetGlyph(folder), 14),
            folder => WinoStyle.FromHexString(folder.TextColorHex),
            folder => folder.IsMoveTarget,
            Translator.MailOperation_Move,
            folder => folder.IsMoveTarget ? null : string.Format(Translator.MoveMailDialog_InvalidFolderMessage, folder.ResolvedDisplayName));
        return picked;
    }

    public async Task<IMailItemFolder?> PickFolderAsync(Guid accountId, PickFolderReason reason, IFolderService folderService)
    {
        var structure = await folderService.GetFolderStructureForAccountAsync(accountId, false);
        return await ShowMoveMailFolderDialogAsync(structure.Folders);
    }

    public async Task<MailAccount?> ShowAccountPickerDialogAsync(List<MailAccount> availableAccounts)
    {
        var picked = await PickAsync(Translator.AccountPickerDialog_Title, null, availableAccounts,
            _ => Array.Empty<MailAccount>(),
            account => string.IsNullOrWhiteSpace(account.DisplayAddress) ? account.Name : $"{account.Name} — {account.DisplayAddress}",
            account => WinoIcons.Image(account.IsLocalOnly ? WinoIconGlyph.Laptop : Wino.Mail.Controls.AppKit.Common.WinoAccountIconView.ProviderGlyph(Wino.Mail.ViewModels.Data.MailAccountIconInfoFactory.CreateProviderFallback(account.ProviderType, account.SpecialImapProvider).Provider, false), 16),
            account => WinoStyle.FromHexString(account.AccountColorHex) ?? WinoStyle.AvatarColor(account.Address),
            _ => true,
            Translator.Buttons_Continue);
        return picked;
    }

    /// <summary>
    /// A titled sheet with a filter field and a native outline of items. Return confirms the
    /// selection, Escape cancels, double-click confirms. Non-selectable items explain why.
    /// </summary>
    private Task<T?> PickAsync<T>(string title, string? description, IReadOnlyList<T> roots, Func<T, IEnumerable<T>> children,
        Func<T, string> text, Func<T, NSImage?> symbol, Func<T, NSColor?> tint, Func<T, bool> selectable, string confirmTitle,
        Func<T, string?>? invalid = null) where T : class => PresentAsync(window =>
    {
        var completion = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sheet = new NSWindow(new CGRect(0, 0, 380, 460), NSWindowStyle.Titled | NSWindowStyle.Resizable, NSBackingStore.Buffered, false);
        sheet.ReleaseWhenClosed(false);

        var source = new PickerSource<T>(roots, children, text, symbol, tint, selectable);
        var outline = PickerOutline();
        var column = new NSTableColumn("item") { ResizingMask = NSTableColumnResizing.Autoresizing };
        outline.AddColumn(column);
        outline.OutlineTableColumn = column;
        outline.DataSource = source;
        outline.Delegate = source;
        var scroll = new NSScrollView { DocumentView = outline, HasVerticalScroller = true, BorderType = NSBorderType.BezelBorder, TranslatesAutoresizingMaskIntoConstraints = false };

        var heading = WinoStyle.Label(title, WinoStyle.Heading);
        var filter = new NSSearchField { PlaceholderString = Translator.SearchBarPlaceholder, TranslatesAutoresizingMaskIntoConstraints = false };
        var message = WinoStyle.Label(description, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        message.Hidden = string.IsNullOrEmpty(description);
        var cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
        var confirm = new NSButton { Title = confirmTitle, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\r", Enabled = false };

        void Finish(T? result)
        {
            if (completion.Task.IsCompleted) return;
            completion.TrySetResult(result);
            window.EndSheet(sheet);
        }

        void UpdateState()
        {
            var item = source.ItemAt(outline, outline.SelectedRow);
            var reason = item is null ? null : invalid?.Invoke(item);
            confirm.Enabled = item is not null && selectable(item);
            message.StringValue = reason ?? description ?? string.Empty;
            message.TextColor = reason is null ? WinoStyle.SecondaryText : WinoStyle.Critical;
            message.Hidden = string.IsNullOrEmpty(message.StringValue);
        }

        source.SelectionChanged = UpdateState;
        filter.Changed += (_, _) => { source.Filter = filter.StringValue; outline.ReloadData(); if (string.IsNullOrEmpty(source.Filter)) outline.ExpandItem(null, true); UpdateState(); };
        outline.DoubleClick += (_, _) => { var item = source.ItemAt(outline, outline.ClickedRow); if (item is not null && selectable(item)) Finish(item); };
        cancel.Activated += (_, _) => Finish(null);
        confirm.Activated += (_, _) => { var item = source.ItemAt(outline, outline.SelectedRow); if (item is not null && selectable(item)) Finish(item); };

        var buttons = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), cancel, confirm);
        var stack = WinoLayout.VStack(WinoStyle.Space3, heading, filter, scroll, message, buttons);
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        foreach (var view in new NSView[] { filter, scroll, buttons, message }) view.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        scroll.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        WinoLayout.Fill(stack, sheet.ContentView!);
        sheet.InitialFirstResponder = filter;

        outline.ReloadData();
        outline.ExpandItem(null, true);
        window.BeginSheet(sheet, _ =>
        {
            completion.TrySetResult(null);
            outline.DataSource = null;
            outline.Delegate = null;
            source.Dispose();
            sheet.Dispose();
        });
        return completion.Task;
    });

    /// <summary>
    /// The list in the picker sheets. A source list draws its sidebar material, a light gray well in a dark sheet, and
    /// shows an unfocused selection as accent text on gray; the inset style uses the control background and the system
    /// selection, whose label colours invert on the emphasized highlight.
    /// </summary>
    private static NSOutlineView PickerOutline() => new()
    {
        HeaderView = null,
        RowHeight = 26,
        Style = NSTableViewStyle.Inset,
        SelectionHighlightStyle = NSTableViewSelectionHighlightStyle.Regular,
        BackgroundColor = NSColor.ControlBackground,
        IndentationPerLevel = 14
    };

    private sealed class PickerSource<T>(IReadOnlyList<T> roots, Func<T, IEnumerable<T>> children, Func<T, string> text,
        Func<T, NSImage?> symbol, Func<T, NSColor?> tint, Func<T, bool> selectable, Func<T, bool>? header = null) : NSOutlineViewDataSource, INSOutlineViewDelegate where T : class
    {
        private readonly Dictionary<T, Box> _boxes = new(ReferenceEqualityComparer.Instance);
        public string Filter { get; set; } = string.Empty;
        public Action? SelectionChanged { get; set; }

        private sealed class Box(T item) : NSObject { public T Item { get; } = item; }

        private Box BoxFor(T item)
        {
            if (!_boxes.TryGetValue(item, out var box)) _boxes[item] = box = new Box(item);
            return box;
        }

        private IEnumerable<T> Flatten(IEnumerable<T> items) => items.SelectMany(item => new[] { item }.Concat(Flatten(children(item))));

        private IList<T> Items(NSObject? parent)
        {
            if (!string.IsNullOrWhiteSpace(Filter))
                return parent is null
                    ? Flatten(roots).Where(item => header?.Invoke(item) != true && text(item).Contains(Filter, StringComparison.CurrentCultureIgnoreCase)).ToList()
                    : Array.Empty<T>();
            return parent is Box box ? children(box.Item).ToList() : roots.ToList();
        }

        public T? ItemAt(NSOutlineView outline, nint row) => row >= 0 && outline.ItemAtRow(row) is Box box ? box.Item : null;

        public override nint GetChildrenCount(NSOutlineView outlineView, NSObject? item) => Items(item).Count;
        public override NSObject GetChild(NSOutlineView outlineView, nint childIndex, NSObject? item) => BoxFor(Items(item)[(int)childIndex]);
        public override bool ItemExpandable(NSOutlineView outlineView, NSObject item) => Items(item).Count > 0;

        private bool IsHeader(NSObject? item) => header is not null && item is Box box && header(box.Item);

        [Export("outlineView:shouldSelectItem:")]
        public bool ShouldSelectItem(NSOutlineView outlineView, NSObject item) => !IsHeader(item);

        [Export("outlineView:heightOfRowByItem:")]
        public nfloat GetRowHeight(NSOutlineView outlineView, NSObject item) => IsHeader(item) ? 32 : 26;

        [Export("outlineView:shouldCollapseItem:")]
        public bool ShouldCollapseItem(NSOutlineView outlineView, NSObject item) => !IsHeader(item);

        [Export("outlineView:shouldShowOutlineCellForItem:")]
        public bool ShouldShowOutlineCell(NSOutlineView outlineView, NSObject item) => !IsHeader(item);

        [Export("outlineView:viewForTableColumn:item:")]
        public NSView GetView(NSOutlineView outlineView, NSTableColumn? tableColumn, NSObject item)
        {
            var value = ((Box)item).Item;
            var cell = outlineView.MakeView("picker", this) as NSTableCellView;
            if (cell is null)
            {
                cell = new NSTableCellView { Identifier = "picker" };
                var image = new NSImageView { TranslatesAutoresizingMaskIntoConstraints = false };
                var label = WinoStyle.Label(string.Empty);
                cell.ImageView = image;
                cell.TextField = label;
                WinoLayout.Size(image, 16, 16);
                WinoLayout.Fill(WinoLayout.HStack(6, image, label), cell, 0, 2, 0, 4);
            }
            var isHeader = header?.Invoke(value) == true;
            cell.TextField!.StringValue = text(value);
            cell.TextField.Font = isHeader ? WinoStyle.CaptionStrong : WinoStyle.Body;
            cell.TextField.TextColor = isHeader ? NSColor.SecondaryLabel : selectable(value) ? NSColor.Label : NSColor.TertiaryLabel;
            cell.ImageView!.Image = symbol(value);
            cell.ImageView.ContentTintColor = tint(value) ?? WinoStyle.Accent;
            cell.ImageView.Hidden = isHeader;
            return cell;
        }

        [Export("outlineViewSelectionDidChange:")]
        public void SelectionDidChange(NSNotification notification) => SelectionChanged?.Invoke();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { foreach (var box in _boxes.Values) box.Dispose(); _boxes.Clear(); SelectionChanged = null; }
            base.Dispose(disposing);
        }
    }

    #endregion

    #region Keyboard shortcut and account order

    public Task<KeyboardShortcutDialogResult> ShowKeyboardShortcutDialogAsync(KeyboardShortcut? existingShortcut = null) => PresentAsync(window =>
    {
        var completion = new TaskCompletionSource<KeyboardShortcutDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shortcuts = services?.GetService<IKeyboardShortcutService>();
        var sheet = new NSWindow(new CGRect(0, 0, 420, 250), NSWindowStyle.Titled, NSBackingStore.Buffered, false);
        sheet.ReleaseWhenClosed(false);

        var modes = new[] { WinoApplicationMode.Mail, WinoApplicationMode.Calendar, WinoApplicationMode.Contacts, WinoApplicationMode.Tasks };
        var modeNames = new[] { Translator.KeyboardShortcuts_ModeMail, Translator.KeyboardShortcuts_ModeCalendar, Translator.ContactsPage_Title, Translator.ToDoPage_Title };
        var modePicker = new NSPopUpButton();
        modePicker.AddItems(modeNames);
        var actionPicker = new NSPopUpButton();
        var recorder = new ShortcutRecorder();
        var errorLabel = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.Critical, 0);
        errorLabel.Hidden = true;
        errorLabel.PreferredMaxLayoutWidth = 380;
        List<KeyboardShortcutActionViewModel> actions = [];

        // An Accessibility mode key belongs to one action and works in every mode; only its key changes here.
        var accessibilityAction = existingShortcut is not null && AccessibilityShortcuts.IsAccessibilityAction(existingShortcut.Action)
            ? existingShortcut.Action
            : KeyboardShortcutAction.None;
        var existingId = existingShortcut is null || existingShortcut.Id == Guid.Empty ? (Guid?)null : existingShortcut.Id;

        void RefreshActions(KeyboardShortcutAction selected)
        {
            var mode = modes[Math.Max(0, (int)modePicker.IndexOfSelectedItem)];
            actions = (accessibilityAction != KeyboardShortcutAction.None ? [accessibilityAction] : ActionsFor(mode))
                .Select(action => new KeyboardShortcutActionViewModel(mode, action)).ToList();
            actionPicker.RemoveAllItems();
            actionPicker.AddItems(actions.Select(action => action.DisplayName).ToArray());
            var index = actions.FindIndex(action => action.Action == selected);
            actionPicker.SelectItem(Math.Max(0, index));
        }

        if (existingShortcut is not null)
        {
            modePicker.SelectItem(Math.Max(0, Array.IndexOf(modes, existingShortcut.Mode)));
            recorder.SetShortcut(existingShortcut.Key, existingShortcut.ModifierKeys);
        }
        RefreshActions(existingShortcut?.Action ?? KeyboardShortcutAction.None);
        if (accessibilityAction != KeyboardShortcutAction.None)
        {
            modePicker.SelectItem(Array.IndexOf(modes, AccessibilityShortcuts.StorageMode));
            modePicker.Enabled = false;
            actionPicker.Enabled = false;
            recorder.AccessibilityLabel = $"{actions[0].DisplayName}, {Translator.KeyboardShortcuts_KeyCombination}";
        }
        modePicker.Activated += (_, _) => RefreshActions(KeyboardShortcutAction.None);

        var cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
        var save = new NSButton { Title = Translator.Buttons_Save, BezelStyle = NSBezelStyle.Rounded };
        void Finish(KeyboardShortcutDialogResult result) { if (completion.TrySetResult(result)) window.EndSheet(sheet); }
        void ShowError(string text) { errorLabel.StringValue = text; errorLabel.Hidden = false; FitSheetHeight(); }
        void FitSheetHeight()
        {
            sheet.ContentView!.LayoutSubtreeIfNeeded();
            var height = sheet.ContentView.FittingSize.Height;
            var frame = sheet.Frame;
            var content = sheet.ContentRectFor(frame);
            var delta = height - content.Height;
            if (Math.Abs(delta) < 0.5) return;
            sheet.SetFrame(new CGRect(frame.X, frame.Y - delta, frame.Width, frame.Height + delta), true);
        }

        cancel.Activated += (_, _) => Finish(KeyboardShortcutDialogResult.Canceled());
        save.Activated += async (_, _) =>
        {
            try
            {
                errorLabel.Hidden = true;
                if (string.IsNullOrWhiteSpace(recorder.Key)) { ShowError(Translator.KeyboardShortcuts_EnterKey); return; }
                var mode = modes[Math.Max(0, (int)modePicker.IndexOfSelectedItem)];
                var index = (int)actionPicker.IndexOfSelectedItem;
                if (index < 0 || index >= actions.Count || actions[index].Action == KeyboardShortcutAction.None) { ShowError(Translator.KeyboardShortcuts_SelectOperation); return; }
                var candidate = new KeyboardShortcut { Mode = mode, Key = recorder.Key, ModifierKeys = recorder.Modifiers, Action = actions[index].Action };
                if (shortcuts is not null)
                {
                    if (!shortcuts.IsShortcutAllowed(candidate)) { ShowError(Translator.KeyboardShortcuts_InvalidShortcut); return; }
                    if (await shortcuts.IsKeyCombinationInUseAsync(mode, recorder.Key, recorder.Modifiers, existingId, actions[index].Action)) { ShowError(Translator.KeyboardShortcuts_ShortcutInUse); return; }
                }
                Finish(KeyboardShortcutDialogResult.Success(mode, recorder.Key, recorder.Modifiers, actions[index].Action));
            }
            catch (Exception exception)
            {
                error(exception);
                ShowError(Translator.KeyboardShortcuts_FailedToSave);
            }
        };

        var grid = new NSGridView { TranslatesAutoresizingMaskIntoConstraints = false, RowSpacing = 10, ColumnSpacing = 12 };
        grid.AddRow([RightLabel(Translator.KeyboardShortcuts_Mode), modePicker]);
        grid.AddRow([RightLabel(Translator.KeyboardShortcuts_Action), actionPicker]);
        grid.AddRow([RightLabel(Translator.KeyboardShortcuts_KeyCombination), recorder]);
        var title = WinoStyle.Label(existingShortcut is null ? Translator.KeyboardShortcuts_Add : Translator.KeyboardShortcuts_EditTitle, WinoStyle.Heading);
        var buttons = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), cancel, save);
        var stack = WinoLayout.VStack(WinoStyle.Space3, title, grid, errorLabel, buttons);
        stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
        buttons.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        errorLabel.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor, 1, -40).Active = true;
        WinoLayout.Size(recorder, 220, 26);
        WinoLayout.Fill(stack, sheet.ContentView!);
        sheet.InitialFirstResponder = recorder;
        // The sheet takes its content's height, so the grid rows are never stretched apart.
        FitSheetHeight();

        window.BeginSheet(sheet, _ => { completion.TrySetResult(KeyboardShortcutDialogResult.Canceled()); sheet.Dispose(); });
        return completion.Task;
    });

    private static NSTextField RightLabel(string text)
    {
        var label = WinoStyle.Label(text, WinoStyle.Body, WinoStyle.SecondaryText);
        label.Alignment = NSTextAlignment.Right;
        return label;
    }

    private static KeyboardShortcutAction[] ActionsFor(WinoApplicationMode mode) => mode switch
    {
        WinoApplicationMode.Mail =>
        [
            KeyboardShortcutAction.NewMail, KeyboardShortcutAction.ToggleReadUnread, KeyboardShortcutAction.ToggleFlag,
            KeyboardShortcutAction.ToggleArchive, KeyboardShortcutAction.Delete, KeyboardShortcutAction.Move,
            KeyboardShortcutAction.Reply, KeyboardShortcutAction.ReplyAll, KeyboardShortcutAction.Forward, KeyboardShortcutAction.Send,
            KeyboardShortcutAction.CreateTaskFromMail
        ],
        WinoApplicationMode.Calendar => [KeyboardShortcutAction.NewEvent, KeyboardShortcutAction.Delete],
        _ => Enum.GetValues<KeyboardShortcutAction>()
            .Where(action => action != KeyboardShortcutAction.None && !AccessibilityShortcuts.IsAccessibilityAction(action)).ToArray()
    };

    /// <summary>Focusable field that records one key combination using Mac modifier names.</summary>
    private sealed class ShortcutRecorder : WinoSurfaceView
    {
        private readonly NSTextField _label;
        public string Key { get; private set; } = string.Empty;
        public ModifierKeys Modifiers { get; private set; }

        public ShortcutRecorder()
        {
            Fill = NSColor.TextBackground;
            Stroke = WinoStyle.GroupStroke;
            CornerRadius = WinoStyle.ControlRadius;
            _label = WinoStyle.Label(Translator.KeyboardShortcuts_PressKeysHere, WinoStyle.Body, WinoStyle.TertiaryText);
            _label.Alignment = NSTextAlignment.Center;
            WinoLayout.Fill(_label, this, 4, 8, 4, 8);
            AccessibilityElement = true;
            AccessibilityRole = NSAccessibilityRoles.TextFieldRole;
            AccessibilityLabel = Translator.KeyboardShortcuts_KeyCombination;
        }

        public override bool AcceptsFirstResponder() => true;
        public override bool BecomeFirstResponder() { Stroke = WinoStyle.Accent; StrokeWidth = 2; return true; }
        public override bool ResignFirstResponder() { Stroke = WinoStyle.GroupStroke; StrokeWidth = 1; return true; }
        public override void MouseDown(NSEvent theEvent) => Window?.MakeFirstResponder(this);

        public override bool PerformKeyEquivalent(NSEvent theEvent)
        {
            // Capture Command combinations here instead of letting menus consume them.
            if (Window?.FirstResponder != this) return false;
            KeyDown(theEvent);
            return true;
        }

        public override void KeyDown(NSEvent theEvent)
        {
            var key = KeyName(theEvent);
            if (key is null) return;
            var flags = theEvent.ModifierFlags;
            var modifiers = ModifierKeys.None;
            if (flags.HasFlag(NSEventModifierMask.CommandKeyMask)) modifiers |= ModifierKeys.Command;
            if (flags.HasFlag(NSEventModifierMask.ControlKeyMask)) modifiers |= ModifierKeys.Control;
            if (flags.HasFlag(NSEventModifierMask.AlternateKeyMask)) modifiers |= ModifierKeys.Alt;
            if (flags.HasFlag(NSEventModifierMask.ShiftKeyMask)) modifiers |= ModifierKeys.Shift;
            SetShortcut(key, modifiers);
        }

        public void SetShortcut(string? key, ModifierKeys modifiers)
        {
            Key = key ?? string.Empty;
            Modifiers = modifiers;
            if (string.IsNullOrEmpty(Key))
            {
                _label.StringValue = Translator.KeyboardShortcuts_PressKeysHere;
                _label.TextColor = WinoStyle.TertiaryText;
                return;
            }
            _label.StringValue = ShortcutKeys.Display(modifiers, Key);
            _label.TextColor = WinoStyle.PrimaryText;
            AccessibilityValue = new NSString(_label.StringValue);
        }

        private static string? KeyName(NSEvent theEvent) => ShortcutKeys.KeyName(theEvent);
    }

    #endregion

    public IAccountCreationDialog GetAccountCreationDialog(AccountCreationDialogResult result) => new AccountProgress(dispatcher, () => ResolveOwner(true), error);

    /// <summary>
    /// Required by <see cref="IDialogServiceBase"/>, but no shared code calls it: Mac account creation
    /// goes through the onboarding provider page. Returns the cancel result, which is what Windows
    /// returns when its NewAccountDialog is dismissed.
    /// </summary>
    public Task<AccountCreationDialogResult> ShowAccountProviderSelectionDialogAsync(List<IProviderDetail> availableProviders)
    {
        Serilog.Log.Warning("ShowAccountProviderSelectionDialogAsync was called; the Mac uses the onboarding provider page instead.");
        return Task.FromResult<AccountCreationDialogResult>(null!);
    }
    /// <summary>
    /// Windows ImapValidationFailedDialog as a warning alert sheet: the error, the protocol log in a
    /// scrolling monospaced view, Close as the default button and Copy diagnostics.
    /// </summary>
    public async Task ShowImapValidationFailedDialogAsync(string errorMessage, string protocolLog)
    {
        NSView? accessory = null;
        await dispatcher.ExecuteOnUIThread(() => accessory = Views.Onboarding.ImapValidationLogView.Create(protocolLog));
        var choice = await AlertAsync(Translator.ImapValidationFailedDialog_Title, errorMessage,
            [Translator.Buttons_Close, Translator.ImapValidationFailedDialog_Copy], accessory, NSAlertStyle.Warning);
        if (choice != 1) return;
        await dispatcher.ExecuteOnUIThread(() =>
        {
            var pasteboard = NSPasteboard.GeneralPasteboard;
            pasteboard.ClearContents();
            pasteboard.SetStringForType($"{errorMessage}{Environment.NewLine}{Environment.NewLine}{protocolLog}", NSPasteboard.NSPasteboardTypeString);
        });
    }
    public async Task<WinoAccount?> ShowWinoAccountRegistrationDialogAsync()
    {
        var profile = services!.GetRequiredService<IWinoAccountProfileService>();
        var email = await PresentAsync(window => new Views.Account.WinoAccountRegistrationSheet(profile).PresentAsync(window));
        if (!string.IsNullOrWhiteSpace(email))
            await ShowMessageAsync(string.Format(Translator.WinoAccount_EmailConfirmationSentDialog_Message, email), Translator.WinoAccount_EmailConfirmationSentDialog_Title, WinoCustomMessageDialogIcon.Information);
        return null;
    }

    /// <summary>Same flow as Windows: sign-in sheet, then the confirmation sheet or the reset-sent alert when the sheet asks for it.</summary>
    public async Task<WinoAccount?> ShowWinoAccountLoginDialogAsync()
    {
        var profile = services!.GetRequiredService<IWinoAccountProfileService>();
        var externalSignIn = services.GetService<IWinoAccountExternalSignInService>();
        var outcome = await PresentAsync(window => new Views.Account.WinoAccountLoginSheet(profile, externalSignIn).PresentAsync(window));
        if (outcome is { ConfirmationDetails: { } details, PendingConfirmationEmail: { Length: > 0 } pending })
        {
            if (await PresentAsync(window => new Views.Account.WinoAccountEmailConfirmationSheet(profile, pending, details).PresentAsync(window)))
                await ShowMessageAsync(string.Format(Translator.WinoAccount_EmailConfirmationResentDialog_Message, pending), Translator.WinoAccount_EmailConfirmationResentDialog_Title, WinoCustomMessageDialogIcon.Information);
            return null;
        }
        if (outcome is { PasswordResetEmail: { Length: > 0 } reset })
        {
            await ShowMessageAsync(string.Format(Translator.WinoAccount_ForgotPasswordDialog_SuccessMessage, reset), Translator.WinoAccount_ForgotPasswordDialog_SuccessTitle, WinoCustomMessageDialogIcon.Information);
            return null;
        }
        return outcome?.Account;
    }
    public Task<bool> ShowWinoAccountExportDialogAsync() => ShowConfirmationDialogAsync(
        $"{Translator.WinoAccount_Management_ExportDialog_Confirmation}\n\n{Translator.WinoAccount_Management_ExportDialog_EncryptionNotice}\n\n{Translator.WinoAccount_Management_ExportDialog_AccountsDisclaimer} {Translator.WinoAccount_Management_ExportDialog_AccountsRelogin_Device}",
        Translator.WinoAccount_Management_ExportDialog_Title, Translator.WinoAccount_Management_LocalDataExportAction);

    // Account work never owns the modal gate: browser authentication must remain presentable.
    private sealed class AccountProgress(IDispatcher dispatcher, Func<NSWindow?> owner, Action<Exception> error) : IAccountCreationDialog
    {
        private NSWindow? _sheet;
        private NSWindow? _parent;
        private CancellationTokenSource? _cancellation;
        public AccountCreationDialogState State { get; set; }

        public Task ShowDialogAsync(CancellationTokenSource cancellationTokenSource) => dispatcher.ExecuteOnUIThread(() =>
        {
            _cancellation = cancellationTokenSource;
            _sheet = new NSWindow(new CGRect(0, 0, 400, 150), NSWindowStyle.Titled, NSBackingStore.Buffered, false);
            _sheet.ReleaseWhenClosed(false);
            var spinner = new NSProgressIndicator { Style = NSProgressIndicatorStyle.Spinning, ControlSize = NSControlSize.Small, Indeterminate = true };
            spinner.StartAnimation(null);
            var title = WinoStyle.Label(Translator.MacOS_AccountCreation_Title, WinoStyle.Heading);
            var label = WinoStyle.Label(Translator.MacOS_AccountCreation_BrowserMessage, WinoStyle.Body, WinoStyle.SecondaryText, 0);
            label.PreferredMaxLayoutWidth = 340;
            var cancel = new NSButton { Title = Translator.Buttons_Cancel, BezelStyle = NSBezelStyle.Rounded, KeyEquivalent = "\u001b" };
            cancel.Activated += (_, _) => cancellationTokenSource.Cancel();
            var stack = WinoLayout.VStack(WinoStyle.Space3, WinoLayout.HStack(WinoStyle.Space2, spinner, title), label, WinoLayout.HStack(0, WinoLayout.Spacer(), cancel));
            stack.EdgeInsets = new NSEdgeInsets(18, 20, 16, 20);
            WinoLayout.Fill(stack, _sheet.ContentView!);
            _parent = owner();
            if (_parent is not null) _parent.BeginSheet(_sheet, _ => { });
            else { _sheet.Center(); _sheet.MakeKeyAndOrderFront(null); }
        });

        public async void Complete(bool cancel)
        {
            try
            {
                if (cancel) _cancellation?.Cancel();
                await dispatcher.ExecuteOnUIThread(() =>
                {
                    if (_sheet is null) return;
                    if (_parent is not null) _parent.EndSheet(_sheet); else _sheet.Close();
                    _sheet.Dispose();
                    _sheet = null;
                });
            }
            catch (Exception exception) { error(exception); }
        }
    }
}

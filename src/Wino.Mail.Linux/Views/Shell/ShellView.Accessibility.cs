using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Views.Mail;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Shell;

/// <summary>
/// The window-level accessibility options: the pane, mode and message keys, the main list taking the focus when a
/// mode appears, after the app lock and when the window comes back from the background, the list after a folder chosen
/// from the keyboard, the message text after Enter, and the one-time offer. Each returns at once when its option is not
/// in effect; the F6, Escape and Enter keys the Linux shell always had stay as they are.
/// </summary>
internal sealed partial class ShellView
{
    private const long KeyboardFolderChoiceMilliseconds = 5000;
    private const long JustShownMilliseconds = 1500;

    private AccessibilityBehavior? _accessibility;
    private AccessibilityAnnouncements? _announcements;
    private bool _listFocusAfterModeSwitch;
    private long _keyboardFolderChoiceAt;
    private long _contentShownAt;
    private int _messageTextFocusVersion;

    internal AccessibilityBehavior Accessibility => _accessibility ??= _services.GetRequiredService<AccessibilityBehavior>();

    internal AccessibilityAnnouncements Announcements => _announcements ??= _services.GetRequiredService<AccessibilityAnnouncements>();

    /// <summary>The keys of "Pane and item keys"; false when the key did nothing.</summary>
    internal bool HandleAccessibilityKey(KeyboardShortcutAction action)
    {
        if (IsReleased || !Accessibility.PaneAndItemKeys) return false;
        switch (action)
        {
            case KeyboardShortcutAction.NextPane: return CycleFocus(1);
            case KeyboardShortcutAction.PreviousPane: return CycleFocus(-1);
            case KeyboardShortcutAction.GoToNavigationPane: return FocusPane(ShellPane.Sidebar);
            case KeyboardShortcutAction.GoToList: return FocusPane(ShellPane.Content);
            case KeyboardShortcutAction.GoToOpenItem: return FocusPane(ShellPane.Detail) || (_layout.IsTrailingPanelShown && FocusPane(ShellPane.Trailing));
            case KeyboardShortcutAction.NextMessage or KeyboardShortcutAction.PreviousMessage:
                if (ActiveMode != WinoApplicationMode.Mail || _content is not MailListView list) return false;
                var inText = _content is IUsesReadingPane && !_pane.IsCovered && _pane.CurrentView is MailReaderView { IsMessageTextFocused: true };
                return list.OpenAdjacentMessage(action == KeyboardShortcutAction.NextMessage ? 1 : -1, inText);
        }

        if (AccessibilityShortcuts.GetTargetMode(action) is not { } mode) return false;
        if (ActiveMode == mode)
        {
            FocusPane(ShellPane.Content);
            return true;
        }
        SwitchMode(mode);
        return true;
    }

    /// <summary>The mails of the focused list row when it is outside the selection (arrow keys that only move focus).</summary>
    internal IReadOnlyList<Guid>? FocusedListItemIds(Gtk.Widget? focus)
        => !IsReleased && Accessibility.KeysActOnFocusedItem && _content is MailListView list ? list.AccessibilityFocusedItemIds(focus) : null;

    internal bool ListOwnsMailKeys(Gtk.Widget? focus)
        => !IsReleased && Accessibility.KeysActOnFocusedItem && _content is MailListView list && list.ContainsFocus(focus);

    /// <summary>"Enter opens the message text" and the message keys: the reader's text takes the focus once the message rendered.</summary>
    internal void FocusMessageTextWhenLoaded(Guid mailUniqueId) => Observe(FocusMessageTextAsync(mailUniqueId));

    private async Task FocusMessageTextAsync(Guid mailUniqueId)
    {
        var version = ++_messageTextFocusVersion;
        var waited = Stopwatch.StartNew();
        while (_pane.CurrentView is not MailReaderView || _pane.IsCovered)
        {
            if (IsReleased || version != _messageTextFocusVersion || waited.ElapsedMilliseconds > 3000) return;
            await Task.Delay(50);
        }
        if (_pane.CurrentView is MailReaderView reader && version == _messageTextFocusVersion && await reader.FocusMessageTextWhenLoadedAsync(mailUniqueId) && !IsReleased)
            ShowKeyboardFocus();
    }

    private void WireAccessibility()
    {
        if (Window is not { } window) return;
        // "Start in the main list" when the window comes back from the background (closing hides it there).
        Bindings.Own(GtkSignals.OnNotify(window, "visible", () =>
        {
            if (!IsReleased && Window?.GetVisible() == true && Accessibility.StartInMainList) MainLoop.Post(FocusMainList);
        }));
        // On every activation, because the app can stay open from before the launch.
        Bindings.Own(GtkSignals.OnNotify(window, "is-active", () => Observe(AnnounceProductHuntLaunchAsync())));
        var appLock = _services.GetService<AppLockCoordinator>();
        if (appLock is null) return;
        Action unlocked = () =>
        {
            if (!IsReleased && Accessibility.StartInMainList) MainLoop.Post(FocusMainList);
        };
        appLock.Unlocked += unlocked;
        Bindings.Own(new ActionDisposable(() => appLock.Unlocked -= unlocked));
    }

    private void FocusMainList()
    {
        if (IsReleased || _navigation.MainWindow?.IsLocked == true) return;
        if (FocusPane(ShellPane.Content)) Serilog.Log.Debug("Accessibility: the main list took the focus.");
    }

    /// <summary>A mode is being activated: its main list takes the focus once it has loaded, wherever the focus was.</summary>
    private void NoteModeActivation() => _listFocusAfterModeSwitch = Accessibility.StartInMainList;

    /// <summary>
    /// Enter on a sidebar row. Without "Focus the list after choosing a folder" the content pane takes the focus at once,
    /// as it always did. With it, the list of what the row opened takes the focus once it has loaded, and an empty one
    /// is announced instead. The row's navigation may already have shown the new page, may still be loading it, or may
    /// open nothing new (the folder already shown); each is handled.
    /// </summary>
    private void KeyboardFolderChosen()
    {
        if (IsReleased) return;
        if (!Accessibility.FocusListAfterFolderChoice)
        {
            MainLoop.Post(() => FocusPane(ShellPane.Content));
            return;
        }
        if (_contentShownAt != 0 && Stopwatch.GetElapsedTime(_contentShownAt).TotalMilliseconds < JustShownMilliseconds)
        {
            MainLoop.Post(FocusChosenList);
            return;
        }
        _keyboardFolderChoiceAt = Stopwatch.GetTimestamp();
        Observe(FocusWhenNothingNewOpensAsync(_contentVersion));
    }

    private async Task FocusWhenNothingNewOpensAsync(int version)
    {
        await Task.Delay(400);
        if (IsReleased || _keyboardFolderChoiceAt == 0 || version != _contentVersion || !_navigation.PendingNavigation.IsCompleted) return;
        _keyboardFolderChoiceAt = 0;
        FocusChosenList();
    }

    private void FocusChosenList()
    {
        if (IsReleased) return;
        if (_content is MailListView { IsEmptyForAccessibility: true }) Announcements.Announce(Translator.NoMessageEmptyFolder);
        else FocusPane(ShellPane.Content);
    }

    /// <summary>
    /// Called by <see cref="FocusNewContent"/> once a new content page has loaded. True when an accessibility option moved the
    /// focus (or kept it on purpose), so the normal rule must not run.
    /// </summary>
    private bool FocusNewContentForAccessibility()
    {
        var afterModeSwitch = _listFocusAfterModeSwitch;
        _listFocusAfterModeSwitch = false;
        var afterFolderChoice = _keyboardFolderChoiceAt != 0 && Stopwatch.GetElapsedTime(_keyboardFolderChoiceAt).TotalMilliseconds < KeyboardFolderChoiceMilliseconds;
        _keyboardFolderChoiceAt = 0;
        if (!afterModeSwitch && !afterFolderChoice) return false;

        if (afterFolderChoice)
        {
            FocusChosenList();
            return true;
        }
        if (_content is MailListView { IsEmptyForAccessibility: true }) return false;
        FocusPane(ShellPane.Content);
        return true;
    }

    /// <summary>The one-time offer for people who already use Wino: after the shell has loaded and the app lock is open.</summary>
    private async Task OfferAccessibilityModeAsync()
    {
        if (_services.GetService<AppLockCoordinator>() is { } appLock) await appLock.WaitForUnlockAsync();
        if (IsReleased) return;
        var wasOn = Accessibility.StartInMainList;
        if (await _services.GetRequiredService<AccessibilityModeOffer>().OfferIfNeededAsync() && !wasOn && Accessibility.StartInMainList && !IsReleased)
            MainLoop.Post(FocusMainList);
    }

    private async Task AnnounceProductHuntLaunchAsync()
    {
        if (_services.GetService<AppLockCoordinator>() is { } appLock) await appLock.WaitForUnlockAsync();
        if (IsReleased || Window?.IsActive != true) return;
        await _services.GetRequiredService<ProductHuntLaunchAnnouncement>().ShowIfDueAsync();
    }
}

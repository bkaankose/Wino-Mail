using AppKit;
using Foundation;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.MacOS.Views.Mail.Compose;
using Wino.Mail.ViewModels;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Find in the open message (Windows MailRenderingPage find box) with the composer's find bar, without replace.
/// The shared <see cref="MailRenderingPageViewModel"/> owns the query, the matches and the status; the bar sits above
/// the body card. Cmd+F opens it (also from the message list while this reader shows a message), Cmd+G and
/// Shift+Cmd+G step, Return and Shift+Return step in the field, Escape or Done closes it and returns focus to the message.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private const ushort FindEscapeKeyCode = 53;
    private ComposeFindBar _findBar = null!;
    private NSObject? _findKeyMonitor;
    private bool _findBarSyncing;

    private NSView BuildFindBar()
    {
        _findBar = new ComposeFindBar(supportsReplace: false) { Hidden = true };
        _findBar.QueryChanged += (_, _) =>
        {
            if (!_findBarSyncing) ViewModel.FindQuery = _findBar.Query;
        };
        _findBar.NextRequested += (_, _) => ViewModel.FindNextCommand.Execute(null);
        _findBar.PreviousRequested += (_, _) => ViewModel.FindPreviousCommand.Execute(null);
        _findBar.CloseRequested += (_, _) => CloseFindAndFocusMessage();
        return _findBar;
    }

    private void InitializeFind()
    {
        ViewModel.MessageFinder = _reader;
        ViewModel.FocusFindRequested -= ViewModel_FocusFindRequested;
        ViewModel.FocusFindRequested += ViewModel_FocusFindRequested;

        Bind(nameof(ViewModel.IsFindVisible), vm => vm.IsFindVisible, SetFindBarVisible);
        Bind(nameof(ViewModel.FindQuery), vm => vm.FindQuery, query =>
        {
            if (_findBar.Query == query) return;
            _findBarSyncing = true;
            try { _findBar.SetQuery(query); }
            finally { _findBarSyncing = false; }
        });
        Bind(nameof(ViewModel.FindStatusText), vm => vm.FindStatusText, status =>
        {
            UpdateFindStatus();
            if (ViewModel.IsFindVisible) AnnounceFind(status);
        });
        Bind(nameof(ViewModel.HasNoFindMatches), vm => vm.HasNoFindMatches, _ => UpdateFindStatus());
        Bind(nameof(ViewModel.FindMatchCount), vm => vm.FindMatchCount, _ => UpdateFindStatus());

        if (_findKeyMonitor is null)
            _findKeyMonitor = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, HandleFindKeyDown);
    }

    private void FindDispose()
    {
        ViewModel.FocusFindRequested -= ViewModel_FocusFindRequested;
        ViewModel.MessageFinder = null;
        if (_findKeyMonitor is null) return;
        NSEvent.RemoveMonitor(_findKeyMonitor);
        _findKeyMonitor = null;
    }

    private void UpdateFindStatus()
        => _findBar.SetStatus(ViewModel.FindStatusText, ViewModel.HasNoFindMatches, ViewModel.FindMatchCount > 0);

    private void SetFindBarVisible(bool visible)
    {
        if (_findBar.Hidden != visible) return;
        NSAnimationContext.RunAnimation(context =>
        {
            context.Duration = NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion ? 0 : 0.15;
            context.AllowsImplicitAnimation = true;
            _findBar.Hidden = !visible;
            View.LayoutSubtreeIfNeeded();
        });

        // The bar also closes when another message is selected; focus inside it would otherwise be lost.
        if (!visible && _findBar.ContainsFirstResponder(View.Window?.FirstResponder))
            View.Window?.MakeFirstResponder(_mailView);
    }

    private void ViewModel_FocusFindRequested(object? sender, EventArgs e)
        => _ = Dispatcher.ExecuteOnUIThread(() =>
        {
            if (Bindings.IsDisposed || !ViewModel.IsFindVisible) return;
            SetFindBarVisible(true);
            _findBar.FocusSearch();
        });

    private void CloseFindAndFocusMessage()
    {
        ViewModel.CloseFindCommand.Execute(null);
        if (!_disposedReader) View.Window?.MakeFirstResponder(_mailView);
    }

    private void RefreshFind()
    {
        if (!_disposedReader) ViewModel.RefreshFind();
    }

    private void AnnounceFind(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        NSAccessibility.PostNotification(View.Window ?? (NSObject)View, new NSString("AXAnnouncementRequested"),
            NSDictionary.FromObjectAndKey(new NSString(text), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    }

    private NSEvent? HandleFindKeyDown(NSEvent theEvent)
    {
        if (Bindings.IsDisposed || _disposedReader || !ViewLoaded || View.Window is not { } window || theEvent.Window != window) return theEvent;
        if (View.IsHiddenOrHasHiddenAncestor || window.AttachedSheet is not null || NSApplication.SharedApplication.ModalWindow is not null) return theEvent;

        var responder = window.FirstResponder;
        if (ComposePageViewController.HasMarkedText(responder)) return theEvent;

        var inReader = responder is NSView view && (view == View || view.IsDescendantOf(View));
        var flags = theEvent.ModifierFlags & (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.AlternateKeyMask | NSEventModifierMask.ShiftKeyMask | NSEventModifierMask.ControlKeyMask);

        if (theEvent.KeyCode == FindEscapeKeyCode && flags == 0)
        {
            if (!inReader || !ViewModel.IsFindVisible) return theEvent;
            CloseFindAndFocusMessage();
            return null;
        }

        var key = theEvent.CharactersIgnoringModifiers?.ToLowerInvariant();
        if (key == "f" && flags == NSEventModifierMask.CommandKeyMask)
        {
            // Outside the reader only a non-text responder (the message list) hands Cmd+F to this reader; text fields
            // and other editors keep it. A Mail shortcut the user put on Cmd+F wins.
            if ((!inReader && IsTextResponder(responder)) || !ViewModel.CanOpenFind || IsFindShortcutTakenByUser()) return theEvent;
            if (!theEvent.IsARepeat) ViewModel.OpenFind();
            return null;
        }

        if (key == "g" && ViewModel.IsFindVisible && (inReader || !IsTextResponder(responder)))
        {
            if (flags == NSEventModifierMask.CommandKeyMask)
            {
                ViewModel.FindNextCommand.Execute(null);
                return null;
            }
            if (flags == (NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ShiftKeyMask))
            {
                ViewModel.FindPreviousCommand.Execute(null);
                return null;
            }
        }

        return theEvent;
    }

    private static bool IsTextResponder(NSResponder? responder)
        => responder is NSText or NSTextField || (responder is NSView && responder.RespondsToSelector(new ObjCRuntime.Selector("insertText:replacementRange:")));

    private bool IsFindShortcutTakenByUser()
        => _services.GetService<IKeyboardShortcutService>()?.EnabledShortcutsSnapshot.Any(shortcut =>
               shortcut.Mode == WinoApplicationMode.Mail &&
               shortcut.ModifierKeys == ModifierKeys.Command &&
               string.Equals(shortcut.Key?.Trim(), "F", StringComparison.OrdinalIgnoreCase)) == true;
}

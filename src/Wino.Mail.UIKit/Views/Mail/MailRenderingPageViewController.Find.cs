using Foundation;
using GameController;
using ObjCRuntime;
using UIKit;
using Wino.Core.Domain;
using Wino.Mail.UIKit.Views.Mail.Compose;
using Wino.Mail.ViewModels;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// Find in the open message (Windows MailRenderingPage find box, Mac reader find bar) with the composer's find bar,
/// without replace. The shared <see cref="MailRenderingPageViewModel"/> owns the query, the matches and the status; the
/// bar sits at the top of the reader above the scrolling message, and while it shows the reader ends at the keyboard so
/// the engine reveals matches in the visible part. The Find command in More opens it. With a hardware keyboard, Cmd+F
/// opens it, Cmd+G and Shift+Cmd+G step, and Escape or Done closes it.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private ComposeFindBar? _findBar;
    private NSLayoutConstraint? _columnBottom;
    private NSLayoutConstraint? _columnKeyboardBottom;
    private bool _findBarSyncing;
    private bool _findKeyCommandsInstalled;

    private ComposeFindBar BuildFindBar()
    {
        var bar = new ComposeFindBar(supportsReplace: false) { Hidden = true };
        bar.QueryChanged += (_, _) =>
        {
            if (!_findBarSyncing) ViewModel.FindQuery = bar.Query;
        };
        bar.NextRequested += (_, _) => ViewModel.FindNextCommand.Execute(null);
        bar.PreviousRequested += (_, _) => ViewModel.FindPreviousCommand.Execute(null);
        bar.CloseRequested += (_, _) => CloseFindAndFocusMessage();
        _findBar = bar;
        InstallFindKeyCommands();
        return bar;
    }

    private void InitializeFind()
    {
        ViewModel.MessageFinder = _reader;
        ViewModel.FocusFindRequested -= ViewModel_FocusFindRequested;
        ViewModel.FocusFindRequested += ViewModel_FocusFindRequested;

        Bind(nameof(ViewModel.IsFindVisible), vm => vm.IsFindVisible, SetFindBarVisible);
        Bind(nameof(ViewModel.FindQuery), vm => vm.FindQuery, query =>
        {
            if (_findBar is not { } bar || bar.Query == query) return;
            _findBarSyncing = true;
            try { bar.SetQuery(query); }
            finally { _findBarSyncing = false; }
        });
        Bind(nameof(ViewModel.FindStatusText), vm => vm.FindStatusText, status =>
        {
            UpdateFindStatus();
            if (ViewModel.IsFindVisible && !string.IsNullOrWhiteSpace(status))
                UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(status));
        });
        Bind(nameof(ViewModel.HasNoFindMatches), vm => vm.HasNoFindMatches, _ => UpdateFindStatus());
        Bind(nameof(ViewModel.FindMatchCount), vm => vm.FindMatchCount, _ => UpdateFindStatus());
    }

    private void FindDispose()
    {
        ViewModel.FocusFindRequested -= ViewModel_FocusFindRequested;
        ViewModel.MessageFinder = null;
    }

    private void UpdateFindStatus()
        => _findBar?.SetStatus(ViewModel.FindStatusText, ViewModel.HasNoFindMatches, ViewModel.FindMatchCount > 0);

    private void SetFindBarVisible(bool visible)
    {
        if (_findBar is not { } bar || bar.Hidden != visible) return;
        var hadFocus = bar.IsEditing;
        if (_columnBottom is { } bottom && _columnKeyboardBottom is { } keyboardBottom)
        {
            bottom.Active = !visible;
            keyboardBottom.Active = visible;
        }
        UIView.Animate(UIAccessibility.IsReduceMotionEnabled ? 0 : 0.15, () =>
        {
            bar.Hidden = !visible;
            View.LayoutIfNeeded();
        });

        // The bar also closes when another message is selected; its field would otherwise keep the keyboard up.
        if (!visible && hadFocus) FocusMessage();
    }

    private void ViewModel_FocusFindRequested(object? sender, EventArgs e)
        => _ = Dispatcher.ExecuteOnUIThread(() =>
        {
            if (Bindings.IsDisposed || !ViewModel.IsFindVisible || _findBar is not { } bar) return;
            SetFindBarVisible(true);
            bar.FocusSearch();
        });

    private void CloseFindAndFocusMessage()
    {
        ViewModel.CloseFindCommand.Execute(null);
        FocusMessage();
    }

    private void FocusMessage()
    {
        if (_disposedReader || ViewIfLoaded?.Window is null) return;
        _findBar?.EndEditing(true);
        BecomeFirstResponder();
    }

    private void RefreshFind()
    {
        if (!_disposedReader) ViewModel.RefreshFind();
    }

    // ---- Hardware keyboard ----

    // The reader takes key focus so its commands reach UIKit without a tap into the message; only with a hardware
    // keyboard attached and while no text input in the window is editing, so touch use and typing elsewhere are untouched.
    public override bool CanBecomeFirstResponder => true;

    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        TakeKeyFocusForHardwareKeyboard();
    }

    private void TakeKeyFocusForHardwareKeyboard()
    {
        if (_disposedReader || GCKeyboard.CoalescedKeyboard is null || ViewIfLoaded?.Window is not { } window || View.Hidden) return;
        if (IsFirstResponder || HasFirstResponder(window)) return;
        BecomeFirstResponder();
    }

    private static bool HasFirstResponder(UIView view)
    {
        if (view.IsFirstResponder) return true;
        foreach (var subview in view.Subviews)
            if (HasFirstResponder(subview)) return true;
        return false;
    }

    private void InstallFindKeyCommands()
    {
        if (_findKeyCommandsInstalled) return;
        _findKeyCommandsInstalled = true;
        AddKeyCommand(FindKeyCommand("f", UIKeyModifierFlags.Command, "readerFind:", Translator.MailOperation_Find));
        AddKeyCommand(FindKeyCommand("g", UIKeyModifierFlags.Command, "readerFindNext:", Translator.Composer_FindNext));
        AddKeyCommand(FindKeyCommand("g", UIKeyModifierFlags.Command | UIKeyModifierFlags.Shift, "readerFindPrevious:", Translator.Composer_FindPrevious));
        AddKeyCommand(FindKeyCommand(UIKeyCommand.Escape.ToString(), 0, "readerFindClose:", null));
    }

    private static UIKeyCommand FindKeyCommand(string input, UIKeyModifierFlags modifiers, string selector, string? title)
    {
        var command = UIKeyCommand.Create(new NSString(input), modifiers, new Selector(selector));
        if (title is not null) command.DiscoverabilityTitle = new NSString(title);
        command.WantsPriorityOverSystemBehavior = true;
        return command;
    }

    // A command that does not apply returns false here, so UIKit passes the key on up the responder chain.
    public override bool CanPerform(Selector action, NSObject? withSender)
    {
        switch (action.Name)
        {
            case "readerFind:":
                return !_disposedReader && ViewModel.CanOpenFind;
            case "readerFindNext:":
            case "readerFindPrevious:":
                return ViewModel.IsFindVisible && ViewModel.FindMatchCount > 0;
            case "readerFindClose:":
                return ViewModel.IsFindVisible;
            default:
                return base.CanPerform(action, withSender);
        }
    }

    [Export("readerFind:")]
    private void ReaderFindKey(UIKeyCommand command) => ViewModel.OpenFind();

    [Export("readerFindNext:")]
    private void ReaderFindNextKey(UIKeyCommand command) => ViewModel.FindNextCommand.Execute(null);

    [Export("readerFindPrevious:")]
    private void ReaderFindPreviousKey(UIKeyCommand command) => ViewModel.FindPreviousCommand.Execute(null);

    [Export("readerFindClose:")]
    private void ReaderFindCloseKey(UIKeyCommand command) => CloseFindAndFocusMessage();
}

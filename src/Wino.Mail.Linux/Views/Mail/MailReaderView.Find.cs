using Wino.Core.Domain;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// Find in the open message (Windows <c>MailRenderingPage</c> Find): the Find command and Ctrl+F (through
/// <see cref="FindInPageTargets"/>, since Ctrl+F is the application's search accelerator, and only while the focus is in
/// this reader and no Mail shortcut took the key) open the box over the body. Enter is Next, Shift+Enter Previous, Escape
/// closes it and returns to the message. The shared ViewModel owns the state; the engine's reader counts the matches at
/// once.
/// </summary>
internal sealed partial class MailReaderView : IFindInPageTarget
{
    private ReaderFindBar? _findBar;

    partial void BuildFind()
    {
        var bar = _findBar = new ReaderFindBar();
        _bodyOverlay.AddOverlay(bar.Root);
        Bindings.Own(bar);
    }

    partial void InitializeFind()
    {
        if (_reader is not { } finder || _findBar is not { } bar) return;
        var viewModel = ViewModel;
        viewModel.MessageFinder = finder;
        Bindings.Own(new ActionDisposable(() =>
        {
            if (ReferenceEquals(viewModel.MessageFinder, finder)) viewModel.MessageFinder = null;
        }));

        EventHandler focusRequested = (_, _) => RunOnUI(FocusFind);
        viewModel.FocusFindRequested += focusRequested;
        Bindings.Own(new ActionDisposable(() => viewModel.FocusFindRequested -= focusRequested));

        bar.QueryChanged += query =>
        {
            if (!IsReleased) ViewModel.FindQuery = query;
        };
        bar.NextRequested += () => MoveFind(true);
        bar.PreviousRequested += () => MoveFind(false);
        bar.CloseRequested += CloseFindAndFocusMessage;

        Bind.Bind(nameof(MailRenderingPageViewModel.IsFindVisible), static vm => vm.IsFindVisible, visible =>
        {
            var hadFocus = Root.GetRoot() is Gtk.Window window && bar.ContainsFocus(window.GetFocus());
            bar.SetOpen(visible);
            if (!visible && hadFocus) FocusPrimary();
        });
        Bind.Bind(nameof(MailRenderingPageViewModel.FindQuery), static vm => vm.FindQuery, bar.SetQuery);
        Bind.BindAny(static vm => (vm.FindStatusText, vm.HasNoFindMatches), value => ShowFindStatus(value.FindStatusText, value.HasNoFindMatches));
        Bind.Bind(nameof(MailRenderingPageViewModel.FindMatchCount), static vm => vm.FindMatchCount, count => bar.SetCanMove(count > 0));
        Bindings.Own(FindInPageTargets.Register(this));

        // The main window's router turns Escape into PaneBack, which reaches TryHandleKeyAction; pop-out and file
        // windows pass it on to the reader.
        var keys = Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
        Bindings.Own(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h,
            (_, args) => args.Keyval == Gdk.Constants.KEY_Escape && (args.State & Gtk.Functions.AcceleratorGetDefaultModMask()) == 0 && TryCloseFindFromMessage(), false));
        _root.AddController(keys);
        Bindings.Own(new ActionDisposable(() => _root.RemoveController(keys)));
        WhenContentShown(ViewModel.RefreshFind);
#if DEBUG
        WhenDescribing(() => $"find open={bar.IsOpen} query=\"{bar.Query}\" status=\"{bar.StatusText}\" none={bar.ShowsNoMatches} canMove={bar.CanMove}");
#endif
    }

    bool IFindInPageTarget.OwnsFocus(Gtk.Window window)
        => !IsReleased && window.GetFocus() is { } focus && (ReferenceEquals(focus, _root) || focus.IsAncestor(_root))
           && ViewModel.CanOpenFind && !ViewModel.IsFindShortcutTakenByUser();

    void IFindInPageTarget.OpenFind() => ViewModel.OpenFind();

    /// <summary>Escape with the focus in this reader while the box is open.</summary>
    internal bool TryCloseFindFromMessage()
    {
        if (IsReleased || !ViewModel.IsFindVisible || Root.GetRoot() is not Gtk.Window window) return false;
        if (window.GetFocus() is not { } focus || !(ReferenceEquals(focus, _root) || focus.IsAncestor(_root))) return false;
        CloseFindAndFocusMessage();
        return true;
    }

    internal void CloseFindAndFocusMessage()
    {
        if (IsReleased) return;
        FocusPrimary();
        ViewModel.CloseFindCommand.Execute(null);
        _findBar?.SetOpen(false);
    }

    internal void MoveFind(bool next)
    {
        if (IsReleased || _findBar is not { } bar) return;
        // The entry reports its text after a short delay; Enter right after typing searches the typed text first.
        if (!string.Equals(ViewModel.FindQuery, bar.Query, StringComparison.Ordinal))
        {
            ViewModel.FindQuery = bar.Query;
            return;
        }
        var command = next ? ViewModel.FindNextCommand : ViewModel.FindPreviousCommand;
        if (command.CanExecute(null)) command.Execute(null);
    }

    private void FocusFind()
    {
        if (_findBar is not { } bar || !ViewModel.IsFindVisible) return;
        bar.SetOpen(true);
        bar.FocusQuery();
    }

    private void ShowFindStatus(string text, bool noMatches) => _findBar?.SetStatus(text, noMatches);

#if DEBUG
    internal ReaderFindBar? DebugFindBar => _findBar;
#endif
}

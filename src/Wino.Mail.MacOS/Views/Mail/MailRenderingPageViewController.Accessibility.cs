using AppKit;
using Microsoft.Extensions.DependencyInjection;
using Wino.Core.Domain.Models.Accessibility;
using Wino.Mail.MacOS.Infrastructure;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The reader's parts of Accessibility mode (Windows MailRenderingPage.Accessibility): the message text as a pane stop
/// with the caret at the top, the header and the text as the two stops of a pop-out window, and "Fewer Tab stops in
/// the reading pane".
/// </summary>
public sealed partial class MailRenderingPageViewController : IAccessibilityPaneHost
{
    private static readonly TimeSpan MessageTextLoadTimeout = TimeSpan.FromSeconds(10);

    private AccessibilityBehavior? _accessibilityBehavior;
    private readonly List<(NSControl Control, bool Refused)> _originalTabStops = [];
    private readonly List<List<NSControl>> _tabGroups = [];

    private AccessibilityBehavior Accessibility => _accessibilityBehavior ??= _services.GetRequiredService<AccessibilityBehavior>();

    /// <summary>In a pop-out window the pane keys alternate between the header and the message text.</summary>
    IReadOnlyList<AccessibilityPane> IAccessibilityPaneHost.GetAccessibilityPanes() =>
    [
        new AccessibilityPane(AccessibilityPaneKind.Header, View, FocusReaderHeader),
        new AccessibilityPane(AccessibilityPaneKind.Body, _mailView, FocusMessageText)
    ];

    // Without Full Keyboard Access the buttons take no focus; the subject is selectable text and always can.
    private bool FocusReaderHeader()
        => AccessibilityPanes.FocusFirst(_commandBar) || AccessibilityPanes.FocusFirst(_header) || AccessibilityPanes.FocusView(_subject);

    internal bool FocusMessageText() => !_disposedReader && AccessibilityPanes.FocusView(_mailView);

    internal bool IsMessageTextFocused() => !_disposedReader && View.Window?.FirstResponder == _mailView;

    /// <summary>Whether Escape belongs to the find bar rather than to "back to the list".</summary>
    internal bool IsFindBarShown => !_findBar.Hidden;

    /// <summary>
    /// Focuses the text of a message that <paramref name="matches"/> once its render finished, with the caret at the top
    /// when <paramref name="caretAtTop"/> is set. Gives up when another message is opened meanwhile.
    /// </summary>
    internal async Task<bool> FocusMessageTextWhenLoadedAsync(Func<Guid, bool> matches, bool caretAtTop)
    {
        bool IsCurrent() => _currentItem?.MailCopy is { } mail && matches(mail.UniqueId);
        await AccessibilityPanes.WaitAsync(
            () => IsCurrent() && ViewModel.IsMailContentReady && !_mailView.Controller.IsLoading,
            MessageTextLoadTimeout, () => _disposedReader);
        if (_disposedReader || !IsCurrent()) return false;

        await _mailView.Controller.WhenIdleAsync();
        if (_disposedReader || !IsCurrent()) return false;

        if (caretAtTop)
        {
            _mailView.Reader?.SelectText(0, 0);
            _mailView.Controller.ScrollTo(0, 0);
        }

        // The view is reused for the next message, so focus already in it would post no focus change and VoiceOver would
        // stay silent; leaving the text for a moment makes it read the new message from the top.
        if (IsMessageTextFocused()) View.Window?.MakeFirstResponder(null);
        return FocusMessageText();
    }

    /// <summary>
    /// Keys the reader uses for "Fewer Tab stops in the reading pane" (AppDelegate.Shortcuts routes them here before the
    /// window does). Returns true when the key was used.
    /// </summary>
    internal bool HandleAccessibilityKey(NSEvent theEvent)
    {
        if (_disposedReader) return false;
        if (!Accessibility.FewerReaderTabStops)
        {
            RestoreReaderTabStops();
            return false;
        }

        const NSEventModifierMask modifiers = NSEventModifierMask.CommandKeyMask | NSEventModifierMask.ControlKeyMask | NSEventModifierMask.AlternateKeyMask;
        if ((theEvent.ModifierFlags & modifiers) != 0) return false;

        // Tab: the groups are rebuilt with the message (commands, recipients), so they are grouped just before Tab moves.
        if (theEvent.KeyCode == 48)
        {
            ApplyReaderTabStops();
            return false;
        }

        if (theEvent.KeyCode is not (123 or 124 or 125 or 126) || AccessibilityPanes.FocusedView(View.Window) is not NSControl focused) return false;
        foreach (var group in _tabGroups)
        {
            var index = group.IndexOf(focused);
            if (index < 0) continue;
            var next = index + (theEvent.KeyCode is 123 or 126 ? -1 : 1);
            if (next < 0 || next >= group.Count) return true;
            var target = group[next];
            target.RefusesFirstResponder = false;
            if (View.Window?.MakeFirstResponder(target) != true) return true;
            focused.RefusesFirstResponder = true;
            return true;
        }
        return false;
    }

    /// <summary>
    /// "Fewer Tab stops in the reading pane": the commands and the recipients each take one Tab stop, the control that
    /// had focus in the group or its first, and the arrow keys walk the group. Tab reaches buttons only while Full
    /// Keyboard Access (System Settings › Keyboard › Keyboard navigation) is on; without it nothing changes. Turning the
    /// option off restores what each control had.
    /// </summary>
    private void ApplyReaderTabStops()
    {
        RestoreReaderTabStops();
        var focused = AccessibilityPanes.FocusedView(View.Window);
        foreach (var container in new NSView?[] { _commandBar, _recipientRows })
        {
            if (container is null || !AccessibilityPanes.IsShown(container)) continue;
            var members = new List<NSControl>();
            Collect(container, members);
            if (members.Count < 2) continue;
            var keep = members.FirstOrDefault(member => member == focused) ?? members[0];
            foreach (var member in members)
            {
                if (member == keep) continue;
                _originalTabStops.Add((member, member.RefusesFirstResponder));
                member.RefusesFirstResponder = true;
            }
            _tabGroups.Add(members);
        }

        static void Collect(NSView view, List<NSControl> members)
        {
            if (view.Hidden) return;
            if (view is NSControl { Enabled: true } control && control.CanBecomeKeyView)
            {
                members.Add(control);
                return;
            }
            foreach (var child in view.Subviews) Collect(child, members);
        }
    }

    private void RestoreReaderTabStops()
    {
        foreach (var (control, refused) in _originalTabStops) control.RefusesFirstResponder = refused;
        _originalTabStops.Clear();
        _tabGroups.Clear();
    }
}

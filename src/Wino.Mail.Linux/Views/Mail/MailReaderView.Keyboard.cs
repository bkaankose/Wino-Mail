using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Menus;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Rendering;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The reader's fixed keys: F6 and Enter land in the body, Ctrl+P prints, Ctrl+plus, Ctrl+minus and Ctrl+0 zoom the body
/// (for this reader's lifetime only), Ctrl+O pops the reader out, Ctrl+J marks the message as junk and Escape closes the find box. The body is marked
/// read-only so the router lets letters and Delete reach the shortcuts while copy gestures stay with the mail view.
/// </summary>
internal sealed partial class MailReaderView : IPaneFocus, IKeyActionTarget
{
    private const float ZoomStep = 0.1f;
    private const float ZoomMinimum = 0.5f;
    private const float ZoomMaximum = 3.0f;

    partial void InitializeKeyboard()
    {
        EngineViewClasses.Mark(_mailView.FocusWidget, readOnly: true);
#if DEBUG
        WhenDescribing(() => $"zoom={_mailView.PageZoom:0.0#}");
#endif
    }

    public bool FocusPrimary()
    {
        if (IsReleased || _reader is null || !_mailView.Widget.GetMapped()) return false;
        _subject.SelectRegion(0, 0);
        return _mailView.FocusWidget.GrabFocus();
    }

    public bool TryHandleKeyAction(string action)
    {
        if (IsReleased) return false;
        switch (action)
        {
            case LinuxKeymap.Print:
                if (_currentItem is null || _reader?.HasMessage != true) return false;
                RunOperation(MailOperationMenuItem.Create(MailOperation.Print));
                return true;
            case LinuxKeymap.PaneBack: return TryCloseFindFromMessage();
            case LinuxKeymap.ZoomIn: return Zoom(ZoomStep);
            case LinuxKeymap.ZoomOut: return Zoom(-ZoomStep);
            case LinuxKeymap.ZoomReset: return Zoom(0);
            case LinuxKeymap.OpenInWindow: return PopOut();
            case LinuxKeymap.Junk:
                if (_currentItem is not { } item) return false;
                RunOperation(MailOperationMenuItem.Create(item.MailCopy.AssignedFolder?.SpecialFolderType == SpecialFolderType.Junk ? MailOperation.MarkAsNotJunk : MailOperation.MoveToJunk));
                return true;
            default:
                return false;
        }
    }

    /// <summary>The keys a popped-out reader runs itself: print and zoom.</summary>
    internal bool TryHandlePopOutKey(string action)
        => action is LinuxKeymap.Print or LinuxKeymap.ZoomIn or LinuxKeymap.ZoomOut or LinuxKeymap.ZoomReset && TryHandleKeyAction(action);

    private bool Zoom(float step)
    {
        if (_reader is null) return false;
        _mailView.PageZoom = step == 0 ? 1 : Math.Clamp(MathF.Round(_mailView.PageZoom + step, 1), ZoomMinimum, ZoomMaximum);
        return true;
    }
}

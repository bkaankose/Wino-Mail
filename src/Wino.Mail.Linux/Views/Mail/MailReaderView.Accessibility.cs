namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The accessibility options in the reader: "Enter opens the message text" and the message keys put the focus in the text of
/// the message that was opened, with the caret at the top, once it has rendered.
/// </summary>
internal sealed partial class MailReaderView
{
    private static readonly TimeSpan MessageTextLoadTimeout = TimeSpan.FromSeconds(8);

    internal bool IsMessageTextFocused => !IsReleased && _mailView.FocusWidget.HasFocus;

    /// <summary>Focuses the text of <paramref name="mailUniqueId"/> once it has rendered; false when another message opened meanwhile.</summary>
    internal async Task<bool> FocusMessageTextWhenLoadedAsync(Guid mailUniqueId)
    {
        var deadline = DateTime.UtcNow + MessageTextLoadTimeout;
        while (!IsShowing(mailUniqueId))
        {
            if (IsReleased || DateTime.UtcNow > deadline) return false;
            await Task.Delay(50);
        }

        _mailView.Reader?.SelectText(0, 0);
        // The view is reused for the next message, so focus that is already in it raises no focus event, and selecting
        // the new row makes Orca follow the list; leaving the text for a main-loop turn makes it read the new message.
        if (_mailView.FocusWidget.HasFocus && _mailView.FocusWidget.GetRoot() is Gtk.Window window)
        {
            window.SetFocus(null);
            await Task.Delay(120);
            if (IsReleased || _currentItem?.MailCopy.UniqueId != mailUniqueId) return false;
        }
        return FocusPrimary();
    }

    private bool IsShowing(Guid mailUniqueId)
        => !IsReleased
           && _currentItem?.MailCopy.UniqueId == mailUniqueId
           && ViewModel.CurrentMailUniqueId == mailUniqueId
           && ViewModel.IsMailContentReady
           && !ViewModel.IsLoadingMailContent
           && !_mailView.Controller.IsLoading
           && _reader?.HasMessage == true
           && _mailView.Widget.GetMapped();
}

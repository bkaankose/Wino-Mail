using Wino.Core.Domain;
using Wino.Mail.Controls.Linux.MailList;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The Back from snooze group: the shared projection puts it first, and its header offers Hide, which runs the shared
/// command so the conversations return to their date position.
/// </summary>
internal sealed partial class MailListView
{
    partial void GroupHeaderCreated(WinoMailGroupHeader header)
    {
        var self = _self;
        Bindings.Own(GtkSignals.OnClicked(header.ActionButton, () => self.Value?.HideBackFromSnooze()));
    }

    partial void GroupHeaderBound(WinoMailGroupHeader header, MailListEntry entry)
        => header.ActionText = entry.IsBackFromSnoozeGroup ? Translator.MailListGroup_BackFromSnoozeHide : null;

    internal void HideBackFromSnooze()
    {
        if (IsReleased) return;
        Observe(ViewModel.HideBackFromSnoozeCommand.ExecuteAsync(null));
    }

#if DEBUG
    /// <summary>The shown groups in order as <c>title(rows)</c>, and whether a bound header offers Hide.</summary>
    internal string DebugSnoozeGroups()
    {
        var groups = new List<string>();
        string? title = null;
        var count = 0;
        foreach (var entry in _shown)
        {
            if (!string.Equals(entry.GroupTitle, title, StringComparison.Ordinal))
            {
                if (title is not null) groups.Add($"{title}({count})");
                title = entry.GroupTitle;
                count = 0;
            }
            count++;
        }
        if (title is not null) groups.Add($"{title}({count})");
        var hideShown = false;
        foreach (var (_, slot) in _headerSlots)
        {
            if (slot.Header.ActionButton.GetVisible() && slot.Header.ActionButton.GetMapped()) hideShown = true;
        }
        return $"groups=[{string.Join(", ", groups)}] hide_button={hideShown}";
    }

    /// <summary>Clicks a mapped Hide button, as the pointer does; false when none is shown.</summary>
    internal bool DebugClickHide()
    {
        foreach (var (_, slot) in _headerSlots)
        {
            var button = slot.Header.ActionButton;
            if (!button.GetVisible() || !button.GetMapped()) continue;
            button.Activate();
            return true;
        }
        return false;
    }
#endif
}

using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>The name of an imported calendar file and whether its events can be changed (Windows ImportCalendarDialog).</summary>
internal static class ImportCalendarDialog
{
    private const int MaximumNameLength = 200;

    /// <summary>Main thread only. Null when the user cancels.</summary>
    public static async Task<CalendarFileImportChoice?> PresentAsync(Gtk.Widget owner, string suggestedName)
    {
        var form = new FormDialog(Translator.AdditionalCalendars_ImportTitle, null, Translator.Buttons_Import);
        var name = WinoSettingsRows.Entry(Translator.AdditionalCalendars_CalendarName);
        name.SetMaxLength(MaximumNameLength);
        name.SetActivatesDefault(true);
        name.SetText(suggestedName ?? string.Empty);
        var allowChanges = WinoSettingsRows.Switch(Translator.AdditionalCalendars_AllowChanges, Translator.AdditionalCalendars_AllowChangesDescription);
        var group = form.AddGroup();
        group.Add(name);
        group.Add(allowChanges);
        form.CanConfirm = () => !string.IsNullOrWhiteSpace(name.GetText());
        form.Own(GtkSignals.OnChanged(name, form.Refresh));
        form.SetInitialFocus(name);

        return await form.PresentAsync(owner) ? new CalendarFileImportChoice(name.GetText().Trim(), allowChanges.GetActive()) : null;
    }
}

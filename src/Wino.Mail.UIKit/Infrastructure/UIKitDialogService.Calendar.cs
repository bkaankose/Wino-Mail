using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>The import of a calendar file (Windows ImportCalendarDialog).</summary>
public sealed partial class UIKitDialogService
{
    /// <summary>A form sheet with the calendar name and the Allow changes switch; Import stays off while the name is empty.</summary>
    public Task<CalendarFileImportChoice?> ShowImportCalendarDialogAsync(string suggestedName)
        => PresentAsync<CalendarFileImportChoice?>(async presenter =>
        {
            var form = new FormSheet(Translator.AdditionalCalendars_ImportTitle, null, Translator.Buttons_Import);
            var name = form.AddTextField(Translator.AdditionalCalendars_CalendarName, suggestedName);
            name.AutocapitalizationType = UITextAutocapitalizationType.Words;
            name.ClearButtonMode = UITextFieldViewMode.WhileEditing;
            name.ShouldChangeCharacters = (field, range, replacement) => (field.Text?.Length ?? 0) - (int)range.Length + replacement.Length <= 200;
            name.EditingChanged += (_, _) => form.Refresh();
            form.CanConfirm = () => !string.IsNullOrWhiteSpace(name.Text);
            var allowChanges = form.AddSwitch(Translator.AdditionalCalendars_AllowChanges, false);
            allowChanges.AccessibilityHint = Translator.AdditionalCalendars_AllowChangesDescription;
            form.AddRow(null, WinoStyle.Label(Translator.AdditionalCalendars_AllowChangesDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0));
            form.Refresh();
            return await form.PresentAsync(presenter) ? new CalendarFileImportChoice((name.Text ?? string.Empty).Trim(), allowChanges.On) : null;
        }, null);
}

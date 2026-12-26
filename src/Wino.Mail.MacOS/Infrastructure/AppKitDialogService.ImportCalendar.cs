using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Mail.MacOS.Views.Dialogs;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Infrastructure;

/// <summary>The import of a calendar file (Windows ImportCalendarDialog).</summary>
public sealed partial class AppKitDialogService
{
    private const int CalendarNameMaxLength = 200;

    /// <summary>A sheet with the calendar name and Allow changes; Import stays off while the name is empty.</summary>
    public Task<CalendarFileImportChoice?> ShowImportCalendarDialogAsync(string suggestedName) => PresentAsync<CalendarFileImportChoice?>(async window =>
    {
        var form = new FormSheet(Translator.AdditionalCalendars_ImportTitle, null, Translator.Buttons_Import);
        var name = form.AddTextField(Translator.AdditionalCalendars_CalendarName, Limit(suggestedName));
        name.Changed += (_, _) =>
        {
            if (name.StringValue.Length > CalendarNameMaxLength) name.StringValue = Limit(name.StringValue);
        };
        form.CanConfirm = () => !string.IsNullOrWhiteSpace(name.StringValue);

        var allowChanges = WinoCheckbox.Create(Translator.AdditionalCalendars_AllowChanges);
        WinoAccessibility.Help(allowChanges, Translator.AdditionalCalendars_AllowChangesDescription);
        form.AddRow(null, allowChanges);
        var description = WinoStyle.Label(Translator.AdditionalCalendars_AllowChangesDescription, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        description.PreferredMaxLayoutWidth = 240;
        form.AddRow(null, description);

        return await form.PresentAsync(window)
            ? new CalendarFileImportChoice(name.StringValue.Trim(), allowChanges.State == AppKit.NSCellStateValue.On)
            : null;
    });

    private static string Limit(string? name) => name is { Length: > CalendarNameMaxLength } ? name[..CalendarNameMaxLength] : name ?? string.Empty;
}

using Android.Views;
using Android.Widget;
using Google.Android.Material.MaterialSwitch;
using Google.Android.Material.TextField;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Calendar;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

/// <summary>The import dialog of an additional calendar file (Windows ImportCalendarDialog).</summary>
public sealed partial class AndroidDialogService
{
    /// <summary>The calendar's name and Allow changes; Import is off while the name is empty.</summary>
    public async Task<CalendarFileImportChoice?> ShowImportCalendarDialogAsync(string suggestedName)
    {
        TextInputEditText? name = null;
        MaterialSwitch? allowChanges = null;
        CalendarFileImportChoice? result = null;
        var choice = await AlertAsync(Translator.AdditionalCalendars_ImportTitle, null, Translator.Buttons_Import, Translator.Buttons_Cancel,
            content: context =>
            {
                var body = Body(context);
                var layout = new TextInputLayout(context) { Hint = Translator.AdditionalCalendars_CalendarName };
                WinoMaterialAccent.Tint(layout);
                name = new TextInputEditText(context) { Text = suggestedName };
                name.SetSingleLine(true);
                name.SetFilters([new global::Android.Text.InputFilterLengthFilter(200)]);
                layout.AddView(name);
                body.AddView(layout, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

                allowChanges = new MaterialSwitch(context) { Text = Translator.AdditionalCalendars_AllowChanges };
                allowChanges.SetTextColor(WinoColors.PrimaryText(context));
                WinoMaterialAccent.Tint(allowChanges);
                body.AddView(allowChanges, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_l)
                });
                var description = WinoTokens.Style(new TextView(context) { Text = Translator.AdditionalCalendars_AllowChangesDescription }, WinoTextStyle.Caption);
                description.SetTextColor(WinoColors.SecondaryText(context));
                body.AddView(description);
                return body;
            },
            chosen: _ => result = new CalendarFileImportChoice(name?.Text?.Trim() ?? string.Empty, allowChanges?.Checked == true),
            shown: dialog =>
            {
                if (name is null || dialog.GetButton((int)global::Android.Content.DialogButtonType.Positive) is not { } import) return;
                void Refresh() => import.Enabled = !string.IsNullOrWhiteSpace(name.Text);
                name.TextChanged += (_, _) => Refresh();
                Refresh();
            });
        return choice == 0 && result is { Name.Length: > 0 } ? result : null;
    }
}

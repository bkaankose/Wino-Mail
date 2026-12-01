using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Calendar;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Calendar rendering (design/pages.js "calendar-rendering"): the week start, the working hours with their rows under the
/// switch, the hour height, the clock and the day header, whose formats are a detail page (design/pages.js "day-header").
/// </summary>
public sealed class CalendarRenderingSettingsPageViewController(CalendarRenderingSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<CalendarRenderingSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;
        var days = vm.DayNames.ToList();

        AddSection(null, null, Bind.ChoiceRow(vm, Translator.Mobile_CalendarRendering_WeekStarts, days, nameof(vm.SelectedFirstDayOfWeekIndex),
            s => s.SelectedFirstDayOfWeekIndex, (s, v) => s.SelectedFirstDayOfWeekIndex = v));

        var highlight = Bind.SwitchRow(vm, Translator.Mobile_CalendarRendering_HighlightWorkingHours, nameof(vm.IsWorkingHoursEnabled),
            s => s.IsWorkingHoursEnabled, (s, v) => s.IsWorkingHoursEnabled = v);
        var firstDay = Bind.ChoiceRow(vm, Translator.Mobile_CalendarRendering_FirstDay, days, nameof(vm.WorkingDayStartIndex),
            s => s.WorkingDayStartIndex, (s, v) => s.WorkingDayStartIndex = v);
        var start = Bind.TimeRow(vm, Translator.Mobile_CalendarRendering_Start, nameof(vm.WorkingHourStart), s => s.WorkingHourStart, (s, v) => s.WorkingHourStart = v);
        var lastDay = Bind.ChoiceRow(vm, Translator.Mobile_CalendarRendering_LastDay, days, nameof(vm.WorkingDayEndIndex),
            s => s.WorkingDayEndIndex, (s, v) => s.WorkingDayEndIndex = v);
        var end = Bind.TimeRow(vm, Translator.Mobile_CalendarRendering_End, nameof(vm.WorkingHourEnd), s => s.WorkingHourEnd, (s, v) => s.WorkingHourEnd = v);
        foreach (var row in new[] { firstDay, start, lastDay, end })
            Bind.Visible(row, vm, nameof(vm.IsWorkingHoursEnabled), s => s.IsWorkingHoursEnabled);
        AddSection(Translator.Mobile_CalendarRendering_WorkingHours, Translator.Mobile_CalendarRendering_WorkingFooter, highlight, firstDay, start, lastDay, end);

        var slider = new UISlider { MinValue = 40, MaxValue = 120, Continuous = true, TranslatesAutoresizingMaskIntoConstraints = false };
        slider.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        WinoAccessibility.Label(slider, Translator.Mobile_CalendarRendering_HourHeight);
        var hourHeight = new WinoSettingsRow(Translator.Mobile_CalendarRendering_HourHeight) { Detail = slider };
        Bind.Bind(vm, nameof(vm.CellHourHeight), s => s.CellHourHeight, value =>
        {
            slider.Value = (float)value;
            hourHeight.Value = Math.Round(value).ToString(System.Globalization.CultureInfo.CurrentCulture);
        });
        Bind.OnActivated(slider, () => vm.CellHourHeight = Math.Round(slider.Value / 5) * 5, UIControlEvent.ValueChanged);

        var dayHeader = SubPageRow(Translator.Mobile_CalendarRendering_DayHeader, vm.TimedDayHeaderDateFormat, BuildDayHeader);
        Bind.Bind(vm, nameof(vm.TimedDayHeaderDateFormat), s => s.TimedDayHeaderDateFormat, format => dayHeader.Value = format);
        AddSection(Translator.Mobile_CalendarRendering_Grid, null, hourHeight,
            Bind.ChoiceRow(vm, Translator.Mobile_CalendarRendering_Clock, vm.TimeFormatPreferenceOptions, nameof(vm.SelectedTimeFormatPreferenceIndex),
                s => s.SelectedTimeFormatPreferenceIndex, (s, v) => s.SelectedTimeFormatPreferenceIndex = v),
            dayHeader);
    }

    /// <summary>The day header formats: one checkmark row per preset, and a custom format that uses date tokens.</summary>
    private void BuildDayHeader()
    {
        var vm = ViewModel;
        var presets = vm.TimedDayHeaderFormatPresets.ToList();
        var rows = new List<WinoSettingsRow>();
        for (int index = 0; index < presets.Count; index++)
        {
            int captured = index;
            var row = OptionRow(presets[index], null, index == vm.SelectedTimedDayHeaderFormatPresetIndex,
                () => vm.SelectedTimedDayHeaderFormatPresetIndex = captured);
            Bind.Bind(vm, nameof(vm.SelectedTimedDayHeaderFormatPresetIndex), s => s.SelectedTimedDayHeaderFormatPresetIndex, selected => row.IsChecked = selected == captured);
            rows.Add(row);
        }
        AddSection(null, null, rows.ToArray());

        AddSection(Translator.Mobile_CalendarRendering_DayHeaderCustom, Translator.Mobile_CalendarRendering_TokensFooter,
            Bind.TextRow(vm, Translator.Mobile_CalendarRendering_DayHeaderPresets, nameof(vm.TimedDayHeaderDateFormat), s => s.TimedDayHeaderDateFormat,
                (s, v) => s.TimedDayHeaderDateFormat = v, Translator.CalendarSettings_TimedDayHeaderFormat_Placeholder));
    }
}

using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Settings;
using Wino.Presentation.Android;
using Wino.Mail.ViewModels.Calendar;
using View = Android.Views.View;

namespace Wino.Mail.Android.Views.Settings.CalendarContactsToDo;

/// <summary>
/// Calendar rendering: first day of the week, working days and hours, hour height, time format and the day header
/// date format with live previews (Windows CalendarRenderingSettingsPage, iOS
/// CalendarRenderingSettingsPageViewController). On phone width every pop-up, picker and field sits under its card text.
/// </summary>
public sealed class CalendarRenderingSettingsPageFragment : SettingsPageFragment<CalendarRenderingSettingsPageViewModel>
{
    protected override void BuildPage()
    {
        var vm = VM;
        var context = Ctx;
        var days = vm.DayNames.ToList();

        var firstDay = Card(Translator.Mobile_CalendarRendering_WeekStarts, null, WinoIconGlyph.Calendar,
            Bind.PopUp(vm, days, nameof(vm.SelectedFirstDayOfWeekIndex), s => s.SelectedFirstDayOfWeekIndex, (s, v) => s.SelectedFirstDayOfWeekIndex = v));
        AddGroup(null, firstDay);

        // Working hours: a switch with four dependents, so its page holds a main switch (design sub-page rule).
        var working = Expander(Translator.Mobile_CalendarRendering_HighlightWorkingHours, null, WinoIconGlyph.CalendarWorkWeek,
            Bind.Switch(vm, nameof(vm.IsWorkingHoursEnabled), s => s.IsWorkingHoursEnabled, (s, v) => s.IsWorkingHoursEnabled = v, Translator.Mobile_CalendarRendering_HighlightWorkingHours),
            Card(Translator.Mobile_CalendarRendering_FirstDay, null, WinoIconGlyph.None,
                Bind.PopUp(vm, days, nameof(vm.WorkingDayStartIndex), s => s.WorkingDayStartIndex, (s, v) => s.WorkingDayStartIndex = v)),
            Card(Translator.Mobile_CalendarRendering_Start, null, WinoIconGlyph.None,
                Bind.TimePicker(vm, nameof(vm.WorkingHourStart), s => s.WorkingHourStart, (s, v) => s.WorkingHourStart = v, Translator.Mobile_CalendarRendering_Start)),
            Card(Translator.Mobile_CalendarRendering_LastDay, null, WinoIconGlyph.None,
                Bind.PopUp(vm, days, nameof(vm.WorkingDayEndIndex), s => s.WorkingDayEndIndex, (s, v) => s.WorkingDayEndIndex = v)),
            Card(Translator.Mobile_CalendarRendering_End, null, WinoIconGlyph.None,
                Bind.TimePicker(vm, nameof(vm.WorkingHourEnd), s => s.WorkingHourEnd, (s, v) => s.WorkingHourEnd = v, Translator.Mobile_CalendarRendering_End)));
        working.Footer = Translator.Mobile_CalendarRendering_WorkingFooter;
        AddGroup(Translator.Mobile_CalendarRendering_WorkingHours, working);

        // Hour height: a slider in steps of 5 plus the Windows sample cell that grows with the value.
        var slider = Bind.Slider(vm, nameof(vm.CellHourHeight), s => s.CellHourHeight, (s, v) => s.CellHourHeight = Math.Round(v / 5) * 5, 40, 120, 5,
            Translator.Mobile_CalendarRendering_HourHeight);
        var sample = new FrameLayout(Ctx);
        var outline = new GradientDrawable();
        outline.SetColor(global::Android.Graphics.Color.Transparent);
        outline.SetStroke(WinoTokens.Px(Ctx, Resource.Dimension.wino_space_hairline), WinoColors.SecondaryText(Ctx));
        outline.SetCornerRadius(WinoTokens.PxF(Ctx, Resource.Dimension.wino_calendar_hour_sample_radius));
        sample.Background = outline;
        var half = new View(Ctx);
        half.SetBackgroundColor(WinoColors.SecondaryText(Ctx));
        sample.AddView(half, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, WinoTokens.Px(Ctx, Resource.Dimension.wino_space_hairline), GravityFlags.CenterVertical));
        var sampleLayout = new LinearLayout.LayoutParams(WinoTokens.Px(Ctx, Resource.Dimension.wino_calendar_hour_sample_width), ViewGroup.LayoutParams.WrapContent)
        {
            MarginStart = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s)
        };
        var sampleRow = new LinearLayout(Ctx) { Orientation = Orientation.Horizontal };
        sampleRow.SetGravity(GravityFlags.Bottom);
        sampleRow.AddView(Caption("00:00"));
        sampleRow.AddView(sample, sampleLayout);
        Bind.Bind(vm, nameof(vm.CellHourHeight), s => s.CellHourHeight, value =>
        {
            sampleLayout.Height = (int)Math.Round(Math.Clamp(value, 40, 120) * WinoUnits.Density(context));
            sample.LayoutParameters = sampleLayout;
        });
        var hourHeight = Card(Translator.Mobile_CalendarRendering_HourHeight, null, WinoIconGlyph.None, Stack(Resource.Dimension.wino_space_m, slider, sampleRow));
        var clock = StackedCard(Translator.Mobile_CalendarRendering_Clock, null, WinoIconGlyph.Clock,
            Bind.PopUp(vm, vm.TimeFormatPreferenceOptions, nameof(vm.SelectedTimeFormatPreferenceIndex), s => s.SelectedTimeFormatPreferenceIndex, (s, v) => s.SelectedTimeFormatPreferenceIndex = v));

        // Day header: a page with the format, its presets and the preview; the row shows the preview.
        var format = Bind.TextField(vm, nameof(vm.TimedDayHeaderDateFormat), s => s.TimedDayHeaderDateFormat, (s, v) => s.TimedDayHeaderDateFormat = v,
            Translator.CalendarSettings_TimedDayHeaderFormat_Placeholder);
        format.ContentDescription = Translator.Mobile_CalendarRendering_DayHeader;
        if (format.EditText is { } field) field.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
        var presets = Bind.PopUp(vm, vm.TimedDayHeaderFormatPresets.ToList(), nameof(vm.SelectedTimedDayHeaderFormatPresetIndex),
            s => s.SelectedTimedDayHeaderFormatPresetIndex, (s, v) => s.SelectedTimedDayHeaderFormatPresetIndex = v);
        var dayHeader = Expander(Translator.Mobile_CalendarRendering_DayHeader, null, WinoIconGlyph.None, null,
            StackedCard(Translator.Mobile_CalendarRendering_DayHeaderPresets, null, WinoIconGlyph.None, presets),
            StackedCard(Translator.Mobile_CalendarRendering_DayHeaderCustom, null, WinoIconGlyph.None, format),
            StackedCard(Translator.SettingsFontPreview_Title, null, WinoIconGlyph.None,
                Bind.Label(vm, nameof(vm.TimedDayHeaderFormatPreview), s => s.TimedDayHeaderFormatPreview, maximumLines: 0)));
        dayHeader.OpensPage = true;
        Bind.Bind(vm, nameof(vm.TimedDayHeaderFormatPreview), s => s.TimedDayHeaderFormatPreview, text => dayHeader.HeaderCard.Description = text);
        dayHeader.HeaderCard.Description = vm.TimedDayHeaderFormatPreview;

        AddGroup(Translator.Mobile_CalendarRendering_Grid, hourHeight, clock, dayHeader);
    }
}

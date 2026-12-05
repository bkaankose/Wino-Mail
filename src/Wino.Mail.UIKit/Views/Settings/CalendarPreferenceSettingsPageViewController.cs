using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Presentation.UIKit;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Calendar preferences (Windows CalendarPreferenceSettingsPage): the overlap behaviour as one value row with its live
/// preview under it on the page, the sync interval, account grouping with the startup account as the next row, and the
/// New event behaviour with the specific calendar as the next row. "Week number" is a switch of its own after the overlap
/// card. Every choice is one push deep (18 Oct 2026).
/// </summary>
public sealed class CalendarPreferenceSettingsPageViewController(CalendarPreferenceSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<CalendarPreferenceSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    protected override void BuildPage()
    {
        var vm = ViewModel;

        var preview = new OverlapPreviewView();
        Bind.Bind(vm, nameof(vm.OverlapPreviewItems), s => s.OverlapPreviewItems, items => preview.Items = items);
        var overlap = AddSection(Translator.Mobile_CalendarPrefs_Overlapping, Translator.Mobile_CalendarPrefs_OverlapFooter,
            Bind.ChoiceRow<CalendarPreferenceSettingsPageViewModel, CalendarEventDisplayModeOption>(vm, Translator.Mobile_CalendarPrefs_Layout,
                s => s.EventDisplayModeOptions, option => option.DisplayName,
                nameof(vm.SelectedEventDisplayModeOption), s => s.SelectedEventDisplayModeOption, (s, v) => s.SelectedEventDisplayModeOption = v,
                itemsProperty: nameof(vm.EventDisplayModeOptions)));
        overlap.AddAttached(SettingsCardLayout.Leading(preview));

        AddSection(null, Translator.CalendarSettings_WeekNumber_Description,
            Bind.SwitchRow(vm, Translator.CalendarSettings_WeekNumber_Header, nameof(vm.IsWeekNumberEnabled),
                s => s.IsWeekNumberEnabled, (s, v) => s.IsWeekNumberEnabled = v));

        var grouping = Bind.SwitchRow(vm, Translator.Mobile_CalendarPrefs_GroupByAccount, nameof(vm.IsCalendarAccountsGrouped),
            s => s.IsCalendarAccountsGrouped, (s, v) => s.IsCalendarAccountsGrouped = v);
        var startup = Bind.ChoiceRow<CalendarPreferenceSettingsPageViewModel, MailAccount>(vm, Translator.Mobile_CalendarPrefs_StartupAccount,
            s => s.CalendarStartupAccounts.ToList(),
            account => string.IsNullOrWhiteSpace(account.Name) ? account.DisplayAddress ?? string.Empty : $"{account.Name} — {account.DisplayAddress}",
            nameof(vm.SelectedCalendarStartupAccount), s => s.SelectedCalendarStartupAccount, (s, v) => s.SelectedCalendarStartupAccount = v,
            itemsProperty: nameof(vm.CalendarStartupAccounts));
        Bind.Visible(startup, vm, nameof(vm.ShouldShowCalendarStartupAccount), s => s.ShouldShowCalendarStartupAccount);
        AddSection(Translator.Mobile_CalendarPrefs_Calendars, Translator.Mobile_CalendarPrefs_StartupFooter, grouping, startup);

        var behavior = Bind.ChoiceRow<CalendarPreferenceSettingsPageViewModel, CalendarNewEventBehaviorOption>(vm, Translator.Mobile_CalendarPrefs_NewEventButton,
            s => s.NewEventBehaviorOptions.ToList(), option => option.DisplayText,
            nameof(vm.SelectedNewEventBehaviorOption), s => s.SelectedNewEventBehaviorOption, (s, v) => s.SelectedNewEventBehaviorOption = v,
            itemsProperty: nameof(vm.NewEventBehaviorOptions));
        var calendar = Bind.ChoiceRow<CalendarPreferenceSettingsPageViewModel, AccountCalendarViewModel>(vm, Translator.Mobile_CalendarPrefs_Calendar,
            s => s.AvailableNewEventCalendars.ToList(), item => $"{item.Name} — {item.Account?.DisplayAddress}",
            nameof(vm.SelectedNewEventCalendar), s => s.SelectedNewEventCalendar, (s, v) => s.SelectedNewEventCalendar = v,
            itemsProperty: nameof(vm.AvailableNewEventCalendars));
        Bind.Visible(calendar, vm, nameof(vm.ShouldShowSpecificNewEventCalendar), s => s.ShouldShowSpecificNewEventCalendar);
        AddSection(Translator.Mobile_CalendarPrefs_NewEvents, null, behavior, calendar);
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        try { await ViewModel.InitializationTask; }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>The Windows 410x196 overlap sample, scaled to the card width: an hour gutter, hour lines and the placed sample events.</summary>
    private sealed class OverlapPreviewView : UIView
    {
        private const double SampleWidth = 410, SampleHeight = 196, Gutter = 44;
        private IReadOnlyList<CalendarOverlapPreviewItem> _items = Array.Empty<CalendarOverlapPreviewItem>();

        public OverlapPreviewView()
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            BackgroundColor = UIColor.Clear;
            ContentMode = UIViewContentMode.Redraw;
            IsAccessibilityElement = false;
            var preferred = WidthAnchor.ConstraintEqualTo((nfloat)SampleWidth);
            preferred.Priority = 700;
            NSLayoutConstraint.ActivateConstraints(
            [
                WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)SampleWidth),
                preferred,
                HeightAnchor.ConstraintEqualTo(WidthAnchor, (nfloat)(SampleHeight / SampleWidth))
            ]);
            WinoTraits.OnAppearanceChanged(this, static view => view.SetNeedsDisplay());
        }

        public IReadOnlyList<CalendarOverlapPreviewItem>? Items
        {
            set { _items = value ?? Array.Empty<CalendarOverlapPreviewItem>(); SetNeedsDisplay(); }
        }

        public override void Draw(CGRect rect)
        {
            if (UIGraphics.GetCurrentContext() is not { } context) return;
            var scale = Bounds.Width / SampleWidth;
            context.SaveState();
            context.ScaleCTM((nfloat)scale, (nfloat)scale);

            WinoSettingsStyle.SubtleFill.SetFill();
            UIGraphics.RectFill(new CGRect(0, 0, SampleWidth, SampleHeight));
            var caption = new UIStringAttributes { Font = WinoStyle.Fixed(11), ForegroundColor = WinoStyle.SecondaryText };
            foreach (var (label, top) in new[] { ("09:00", 4.0), ("10:00", 64.0), ("11:00", 124.0) })
                new Foundation.NSAttributedString(label, caption).DrawString(new CGPoint(0, top - 2));
            WinoSettingsStyle.CardStroke.SetFill();
            foreach (var top in new[] { 4.0, 64.0, 124.0, 184.0 })
                UIGraphics.RectFill(new CGRect(Gutter, top, 360, 1));

            var title = new UIStringAttributes { Font = WinoStyle.Fixed(11), ForegroundColor = UIColor.White };
            foreach (var item in _items)
            {
                var box = new CGRect(Gutter + item.Left, 4 + item.Top, item.Width, item.Height);
                var path = UIBezierPath.FromRoundedRect(box, 4);
                WinoStyle.Accent.SetFill();
                path.Fill();
                UIColor.White.ColorWithAlpha(0.7f).SetStroke();
                path.LineWidth = 1;
                path.Stroke();
                new Foundation.NSAttributedString(item.Title, title)
                    .DrawString(new CGRect(box.X + 6, box.Y + 4, Math.Max(0, box.Width - 12), 16));
            }
            context.RestoreState();
        }
    }
}

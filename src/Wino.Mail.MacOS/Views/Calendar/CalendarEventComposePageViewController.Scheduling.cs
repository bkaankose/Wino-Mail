using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.Calendar.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Calendar;

/// <summary>The scheduling assistant (#1349): the "Find a time" button, its status and the shared calendars in the side pane.</summary>
public sealed partial class CalendarEventComposePageViewController
{
    private NSButton _findTime = null!;
    private NSTextField _schedulingStatus = null!;
    private SchedulingAssistantView _schedulingView = null!;
    private NSStackView _sharedSection = null!;
    private NSStackView _sharedList = null!;
    private BindingScope? _sharedBindings;

    private NSStackView BuildSchedulingRow()
    {
        _findTime = new NSButton { Title = Translator.SchedulingAssistant_FindTime, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _findTime.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
        _findTime.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        _findTime.Activated += (_, _) => ViewModel.Scheduling.ToggleCommand.Execute(null);
        _schedulingStatus = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _schedulingStatus.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        return WinoLayout.HStack(10, _findTime, _schedulingStatus);
    }

    private NSStackView BuildSharedCalendars()
    {
        var header = WinoLayout.HStack(8, new WinoIconView(WinoIconGlyph.Calendar, 16, WinoStyle.SecondaryText),
            WinoStyle.Label(Translator.SchedulingAssistant_SharedWithYou, WinoStyle.BodyStrong));
        _sharedList = WinoLayout.VStack(8);
        _sharedSection = WinoLayout.VStack(12, Spacer(0), header, _sharedList);
        _sharedSection.Hidden = true;
        _sharedList.WidthAnchor.ConstraintEqualTo(_sharedSection.WidthAnchor).Active = true;
        return _sharedSection;
    }

    private void BindScheduling()
    {
        BindScheduling(nameof(ViewModel.Scheduling.ToggleText), vm => vm.ToggleText, text => _findTime.Title = text);
        BindScheduling(nameof(ViewModel.Scheduling.IsOpen), vm => vm.IsOpen, value => _schedulingView.Hidden = !value);
        BindScheduling(nameof(ViewModel.Scheduling.StatusText), vm => vm.StatusText, text => { _schedulingStatus.StringValue = text; _schedulingStatus.Hidden = text.Length == 0; });
        BindScheduling(nameof(ViewModel.Scheduling.HasConflict), vm => vm.HasConflict, value => _schedulingStatus.TextColor = value ? WinoStyle.Critical : WinoStyle.SecondaryText);
        BindScheduling(nameof(ViewModel.Scheduling.SharedCalendars), vm => vm.SharedCalendars, ShowSharedCalendars);
        ViewModel.ActivateScheduling();
    }

    private void BindScheduling<TValue>(string property, Func<SchedulingAssistantViewModel, TValue> read, Action<TValue> apply)
        => Bindings.Own(new PropertyBinding<SchedulingAssistantViewModel, TValue>(ViewModel.Scheduling, property, read, apply, Dispatcher, ReportError));

    private void ShowSharedCalendars(List<SchedulingSharedCalendarViewModel> calendars)
    {
        _sharedBindings?.Dispose();
        _sharedBindings = Bindings.Own(new BindingScope());
        Clear(_sharedList);
        _sharedSection.Hidden = calendars.Count == 0;

        foreach (var calendar in calendars)
        {
            var box = WinoCheckbox.Create(calendar.Name);
            box.LineBreakMode = NSLineBreakMode.TruncatingTail;
            box.ToolTip = calendar.Name;
            box.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
            box.Activated += (_, _) => calendar.IsShown = box.State == NSCellStateValue.On;
            _sharedBindings.Own(new PropertyBinding<SchedulingSharedCalendarViewModel, bool>(calendar, nameof(calendar.IsShown), item => item.IsShown,
                value => box.State = value ? NSCellStateValue.On : NSCellStateValue.Off, Dispatcher, ReportError));

            var dot = WinoLayout.Size(new WinoSurfaceView { Fill = WinoStyle.FromHexString(calendar.ColorHex) ?? WinoStyle.Accent, CornerRadius = 5 }, 10, 10);
            var row = WinoLayout.HStack(8, dot, box);
            if (calendar.HasOwner)
            {
                var owner = WinoStyle.Label(calendar.OwnerAddress, WinoStyle.Caption, WinoStyle.SecondaryText);
                owner.SetContentCompressionResistancePriority(200, NSLayoutConstraintOrientation.Horizontal);
                row.AddArrangedSubview(owner);
                WinoAccessibility.Label(box, $"{calendar.Name}, {calendar.OwnerAddress}");
            }
            _sharedList.AddArrangedSubview(row);
            row.WidthAnchor.ConstraintLessThanOrEqualTo(_sharedList.WidthAnchor).Active = true;
        }
    }
}

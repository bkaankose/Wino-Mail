using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels.Calendar;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Calendar;

/// <summary>
/// The scheduling assistant (#1349): a "Find a time" row in the When card with who is busy at the chosen time under it,
/// which pushes <see cref="SchedulingAssistantPageViewController"/> inside the composer's sheet.
/// </summary>
public sealed partial class CalendarEventComposePageViewController
{
    private readonly UIButton _findTime = FindTimeButton();
    private UIView? _findTimeRow;
    private SchedulingAssistantPageViewController? _schedulingPage;

    private void BuildSchedulingRow()
    {
        _findTime.PrimaryActionTriggered += (_, _) => OpenScheduling();
        _findTimeRow = _whenCard.AddRow(_findTime, insets: 0);
    }

    private void BindScheduling()
    {
        BindScheduling(nameof(ViewModel.Scheduling.StatusText), vm => vm.StatusText, _ => ApplySchedulingStatus());
        BindScheduling(nameof(ViewModel.Scheduling.HasConflict), vm => vm.HasConflict, _ => ApplySchedulingStatus());
        ViewModel.ActivateScheduling();
    }

    private void BindScheduling<TValue>(string property, Func<SchedulingAssistantViewModel, TValue> read, Action<TValue> apply)
        => Bindings.Own(new PropertyBinding<SchedulingAssistantViewModel, TValue>(ViewModel.Scheduling, property, read, apply, Dispatcher, ReportError));

    private void ApplySchedulingStatus()
    {
        var status = ViewModel.Scheduling.StatusText;
        var configuration = _findTime.Configuration ?? UIButtonConfiguration.PlainButtonConfiguration;
        configuration.AttributedSubtitle = status.Length == 0 ? null : new NSAttributedString(status, new UIStringAttributes
        {
            Font = WinoStyle.Description,
            ForegroundColor = ViewModel.Scheduling.HasConflict ? WinoStyle.Critical : WinoStyle.SecondaryText
        });
        _findTime.Configuration = configuration;
        _findTime.AccessibilityValue = status;
    }

    private void OpenScheduling()
    {
        if (_released || NavigationController is not { } navigation || _schedulingPage is { ParentViewController: not null }) return;
        View?.EndEditing(true);
        _schedulingPage?.Release();
        _schedulingPage = new SchedulingAssistantPageViewController(ViewModel.Scheduling, Dispatcher, ReportError);
        navigation.PushViewController(_schedulingPage, !UIAccessibility.IsReduceMotionEnabled);
    }

    private void ReleaseScheduling()
    {
        _schedulingPage?.Release();
        _schedulingPage = null;
    }

    /// <summary>An accent row with the status as its second line and a disclosure chevron at the trailing edge.</summary>
    private static UIButton FindTimeButton()
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Title = Translator.SchedulingAssistant_FindTime;
        configuration.Image = WinoIcons.TemplateImage(WinoIconGlyph.CalendarAttendees, 18);
        configuration.ImagePadding = 12;
        configuration.TitlePadding = 2;
        configuration.BaseForegroundColor = WinoStyle.Accent;
        configuration.TitleAlignment = UIButtonConfigurationTitleAlignment.Leading;
        configuration.SubtitleLineBreakMode = UILineBreakMode.WordWrap;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(12, 16, 12, 16);
        var button = new UIButton { Configuration = configuration, HorizontalAlignment = UIControlContentHorizontalAlignment.Leading, TranslatesAutoresizingMaskIntoConstraints = false };
        var chevron = new WinoIconView(WinoIconGlyph.ChevronRight, 12, WinoStyle.TertiaryText) { TranslatesAutoresizingMaskIntoConstraints = false, UserInteractionEnabled = false, IsAccessibilityElement = false };
        button.AddSubview(chevron);
        NSLayoutConstraint.ActivateConstraints(
        [
            chevron.WidthAnchor.ConstraintEqualTo(14),
            chevron.HeightAnchor.ConstraintEqualTo(14),
            chevron.TrailingAnchor.ConstraintEqualTo(button.TrailingAnchor, -16),
            chevron.CenterYAnchor.ConstraintEqualTo(button.CenterYAnchor)
        ]);
        configuration.ContentInsets = new NSDirectionalEdgeInsets(12, 16, 12, 40);
        button.Configuration = configuration;
        button.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        return button;
    }
}

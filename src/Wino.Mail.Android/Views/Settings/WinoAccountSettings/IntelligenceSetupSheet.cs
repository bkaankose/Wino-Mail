using System.ComponentModel;
using Android.Content;
using Android.OS;
using Android.Views;
using Android.Widget;
using AndroidX.AppCompat.App;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Button;
using Google.Android.Material.CheckBox;
using Google.Android.Material.DatePicker;
using Google.Android.Material.ProgressIndicator;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels.Intelligence;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.WinoAccountSettings;

/// <summary>
/// The Wino Intelligence setup (Windows IntelligenceSetupDialog, Mac IntelligenceSetupSheet) as a Material bottom sheet over
/// the shared <see cref="IntelligenceSetupWizard"/>: step 1 lists the folders with a Smart labels and a Briefing box each,
/// step 2 chooses where to start and shows the estimate. Change folders shows step 1 with Save. Back, a swipe down and
/// Cancel close it without a result.
/// </summary>
internal sealed class IntelligenceSetupSheet
{
    private readonly AppCompatActivity _activity;
    private readonly IntelligenceSetupWizard _wizard;
    private readonly BottomSheetDialog _sheet;
    private readonly TaskCompletionSource<IntelligenceSetupDialogResult?> _completion;
    private readonly View _foldersStep;
    private readonly View _startStep;
    private readonly WinoInfoBar _missingInboxSent;
    private readonly MaterialButton _start;
    private readonly View _customDateRow;
    private readonly MaterialButton _customDate;
    private readonly CircularProgressIndicator _estimating;
    private readonly TextView _estimateHeadline;
    private readonly TextView _estimateDetail;
    private readonly LinearProgressIndicator _quota;
    private readonly MaterialButton _back;
    private readonly MaterialButton _cancel;
    private readonly MaterialButton _primary;
    private readonly List<(IntelligenceSetupFolderItem Item, MaterialCheckBox SmartLabels, MaterialCheckBox Briefing)> _rows = [];
    private bool _confirming;
    private bool _applying;

    public IntelligenceSetupSheet(AppCompatActivity activity, IntelligenceSetupWizard wizard, TaskCompletionSource<IntelligenceSetupDialogResult?> completion)
    {
        _activity = activity;
        _wizard = wizard;
        _completion = completion;
        Context context = activity;
        _sheet = new BottomSheetDialog(context);

        var title = IntelligenceViews.Label(context, wizard.Title, WinoTextStyle.Title);
        if (OperatingSystem.IsAndroidVersionAtLeast(28)) title.AccessibilityHeading = true;

        _missingInboxSent = new WinoInfoBar(context) { Severity = WinoInfoBarSeverity.Warning, Message = Translator.IntelligenceSetup_MissingInboxSent, IsClosable = false };
        _foldersStep = BuildFoldersStep(context);

        _start = SettingsBinder.CreateDropdown(context, 0);
        _start.ContentDescription = Translator.IntelligenceSetup_StartTitle;
        _start.Click += (_, _) => WinoChoiceSheet.Show(context, Translator.IntelligenceSetup_StartTitle, wizard.StartOptions, wizard.SelectedStartIndex,
            index => wizard.SelectedStartIndex = index);

        _customDate = SettingsBinder.CreateDropdown(context, 0);
        _customDate.ContentDescription = Translator.IntelligenceSetup_CustomDateName;
        _customDate.Click += (_, _) => PickCustomDate();
        _customDateRow = IntelligenceViews.VStack(context, Resource.Dimension.wino_space_2xs,
            IntelligenceViews.Label(context, Translator.IntelligenceSetup_CustomDateName, WinoTextStyle.Caption), _customDate);

        _estimating = IntelligenceViews.Spinner(context);
        _estimateHeadline = IntelligenceViews.Label(context, string.Empty, WinoTextStyle.BodyStrong);
        _estimateHeadline.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        _estimateDetail = IntelligenceViews.Label(context, string.Empty, WinoTextStyle.Description);
        _quota = IntelligenceViews.Meter(context);
        _startStep = BuildStartStep(context);

        _back = SettingsBinder.CreateButton(context, Translator.Buttons_Back);
        _back.Click += (_, _) => wizard.GoToFoldersStep();
        _cancel = SettingsBinder.CreateButton(context, Translator.Buttons_Cancel);
        _cancel.Click += (_, _) => Finish(null);
        _primary = SettingsBinder.CreateButton(context, wizard.PrimaryActionText, outlined: false);
        _primary.Click += async (_, _) => await PrimaryAsync();
        var gap = IntelligenceViews.Spacer(context);
        var buttons = IntelligenceViews.HStack(context, Resource.Dimension.wino_space_s, gap, _back, gap, _cancel, _primary);
        gap.LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1);

        var column = IntelligenceViews.VStack(context, Resource.Dimension.wino_space_l, title, _foldersStep, _startStep);
        int padding = WinoTokens.Px(context, Resource.Dimension.wino_space_xl);
        column.SetPadding(padding, padding, padding, padding);
        var scroll = new AndroidX.Core.Widget.NestedScrollView(context);
        scroll.AddView(column, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // The buttons stay under the scrolling steps, so a long folder list never hides them.
        var root = new LinearLayout(context) { Orientation = Orientation.Vertical };
        root.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        root.AddView(IntelligenceViews.Separator(context), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, WinoTokens.Px(context, Resource.Dimension.wino_space_hairline))));
        buttons.SetPadding(padding, WinoTokens.Px(context, Resource.Dimension.wino_space_m), padding, WinoTokens.Px(context, Resource.Dimension.wino_space_m));
        root.AddView(buttons, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _sheet.SetContentView(root, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        _sheet.Behavior.State = BottomSheetBehavior.StateExpanded;
        _sheet.Behavior.SkipCollapsed = true;
        _sheet.DismissEvent += (_, _) =>
        {
            _wizard.PropertyChanged -= WizardChanged;
            _completion.TrySetResult(null);
        };
        _wizard.PropertyChanged += WizardChanged;
        Apply();
    }

    public BottomSheetDialog Dialog => _sheet;

    private View BuildFoldersStep(Context context)
    {
        var title = IntelligenceViews.Label(context, Translator.IntelligenceSetup_FoldersTitle, WinoTextStyle.BodyStrong);
        var description = IntelligenceViews.Label(context, Translator.IntelligenceSetup_FoldersDescription, WinoTextStyle.Description);

        var table = new LinearLayout(context) { Orientation = Orientation.Vertical };
        int column = WinoUnits.Dp(context, 88);
        TextView Header(string text)
        {
            var label = IntelligenceViews.Label(context, text, WinoTextStyle.CaptionStrong);
            label.Gravity = GravityFlags.Center;
            return label;
        }
        var folderHeader = IntelligenceViews.Label(context, Translator.IntelligenceSetup_FolderColumn, WinoTextStyle.CaptionStrong);
        var smartHeader = Header(Translator.IntelligenceSetup_SmartLabelsColumn);
        var briefingHeader = Header(Translator.IntelligenceSetup_BriefingColumn);
        // Large text: a header wraps between words, never inside one.
        column = Math.Max(column, Math.Max(WidestWord(smartHeader), WidestWord(briefingHeader)) + WinoUnits.Dp(context, 8));
        table.AddView(TableRow(context, folderHeader, smartHeader, briefingHeader, column));
        foreach (var item in _wizard.Folders)
        {
            var name = IntelligenceViews.Label(context, item.DisplayName, WinoTextStyle.Body, 1);
            name.TextAlignment = TextAlignment.ViewStart;
            var smart = Box(context, item.SmartLabelsName, on => item.SmartLabels = on);
            var briefing = Box(context, item.BriefingName, on => item.Briefing = on);
            table.AddView(TableRow(context, name, Centered(context, smart), Centered(context, briefing), column));
            _rows.Add((item, smart, briefing));
        }

        var empty = IntelligenceViews.Label(context, Translator.IntelligenceSetup_NoFolders, WinoTextStyle.BodySecondary);
        empty.Visibility = _wizard.HasFolders ? ViewStates.Gone : ViewStates.Visible;
        table.Visibility = _wizard.HasFolders ? ViewStates.Visible : ViewStates.Gone;

        var note = IntelligenceViews.Label(context, Translator.IntelligenceSetup_ChangeFoldersNote, WinoTextStyle.Description);
        note.Visibility = _wizard.IsFoldersOnly ? ViewStates.Visible : ViewStates.Gone;

        return IntelligenceViews.VStack(context, Resource.Dimension.wino_space_s, title, description, table, empty, _missingInboxSent, note);
    }

    private static int WidestWord(TextView label)
    {
        var paint = label.Paint;
        if (paint is null) return 0;
        var words = (label.Text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? 0 : (int)Math.Ceiling(words.Max(word => paint.MeasureText(word)));
    }

    private static LinearLayout TableRow(Context context, View name, View first, View second, int column)
    {
        var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.AddView(name, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        row.AddView(first, new LinearLayout.LayoutParams(column, ViewGroup.LayoutParams.WrapContent));
        row.AddView(second, new LinearLayout.LayoutParams(column, ViewGroup.LayoutParams.WrapContent));
        return row;
    }

    private MaterialCheckBox Box(Context context, string accessibleName, Action<bool> changed)
    {
        var box = new MaterialCheckBox(context) { ContentDescription = accessibleName };
        WinoMaterialAccent.Tint(box);
        box.CheckedChange += (_, args) =>
        {
            if (!_applying) changed(args.IsChecked);
        };
        return box;
    }

    /// <summary>A check box without text sits at its start; the frame centres it under the column header.</summary>
    private static FrameLayout Centered(Context context, View view)
    {
        var frame = new FrameLayout(context);
        frame.AddView(view, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center));
        return frame;
    }

    private View BuildStartStep(Context context)
    {
        var title = IntelligenceViews.Label(context, Translator.IntelligenceSetup_StartTitle, WinoTextStyle.BodyStrong);
        var description = IntelligenceViews.Label(context, Translator.IntelligenceSetup_StartDescription, WinoTextStyle.Description);
        var headline = IntelligenceViews.HStack(context, Resource.Dimension.wino_space_s, _estimateHeadline, _estimateHeadline, _estimating);
        return IntelligenceViews.VStack(context, Resource.Dimension.wino_space_s, title, description, _start, _customDateRow, headline, _quota, _estimateDetail);
    }

    private void PickCustomDate()
    {
        if (_activity.SupportFragmentManager is not { IsStateSaved: false } manager) return;
        static long Midnight(DateTime day) => new DateTimeOffset(day.Year, day.Month, day.Day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var current = _wizard.CustomDate?.Date ?? DateTime.Today.AddMonths(-6);
        var constraints = new CalendarConstraints.Builder()
            .SetValidator(DateValidatorPointBackward.Before(Midnight(DateTime.Today) + 1))
            .SetEnd(Midnight(DateTime.Today))
            .Build();
        var picker = MaterialDatePicker.Builder.DatePicker()
            .SetTitleText(Translator.IntelligenceSetup_CustomDateName)
            .SetSelection(Java.Lang.Long.ValueOf(Midnight(current)))
            .SetCalendarConstraints(constraints)
            .Build();
        picker.AddOnPositiveButtonClickListener(new DateListener(milliseconds =>
        {
            var utc = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
            _wizard.CustomDate = new DateTimeOffset(new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Local));
        }));
        picker.Show(manager, "wino.intelligence.start");
    }

    private void WizardChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (Looper.MainLooper?.IsCurrentThread == true) Apply();
        else _activity.RunOnUiThread(Apply);
    }

    private void Apply()
    {
        var wizard = _wizard;
        _applying = true;
        try
        {
            _foldersStep.Visibility = wizard.IsFoldersStep ? ViewStates.Visible : ViewStates.Gone;
            _startStep.Visibility = wizard.IsFoldersStep ? ViewStates.Gone : ViewStates.Visible;
            _missingInboxSent.Visibility = wizard.HasFolders && wizard.IsMissingInboxOrSent ? ViewStates.Visible : ViewStates.Gone;
            foreach (var (item, smart, briefing) in _rows)
            {
                if (smart.Checked != item.SmartLabels) smart.Checked = item.SmartLabels;
                if (briefing.Checked != item.Briefing) briefing.Checked = item.Briefing;
            }

            var index = wizard.SelectedStartIndex;
            _start.Text = index >= 0 && index < wizard.StartOptions.Count ? wizard.StartOptions[index] : string.Empty;
            _customDateRow.Visibility = wizard.IsCustomDateVisible ? ViewStates.Visible : ViewStates.Gone;
            _customDate.Text = wizard.CustomDate is { } date ? date.Date.ToString("D", System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

            _estimating.Visibility = wizard.IsEstimating ? ViewStates.Visible : ViewStates.Gone;
            _estimateHeadline.Text = wizard.EstimateHeadline;
            _estimateHeadline.Visibility = string.IsNullOrWhiteSpace(wizard.EstimateHeadline) ? ViewStates.Gone : ViewStates.Visible;
            _estimateDetail.Text = wizard.EstimateDetail;
            _estimateDetail.SetTextColor(wizard.IsOverQuota ? WinoColors.Critical(_activity) : WinoColors.SecondaryText(_activity));
            _estimateDetail.Visibility = string.IsNullOrWhiteSpace(wizard.EstimateDetail) ? ViewStates.Gone : ViewStates.Visible;
            _quota.Visibility = wizard.IsQuotaBarVisible ? ViewStates.Visible : ViewStates.Gone;
            IntelligenceViews.SetMeter(_quota, wizard.ProjectedQuotaPercentage, wizard.IsOverQuota);
            _quota.ContentDescription = wizard.EstimateDetail;

            _back.Visibility = string.IsNullOrEmpty(wizard.SecondaryActionText) ? ViewStates.Gone : ViewStates.Visible;
            _cancel.Visibility = string.IsNullOrEmpty(wizard.CloseActionText) && !wizard.IsFoldersOnly ? ViewStates.Gone : ViewStates.Visible;
            _primary.Text = wizard.PrimaryActionText;
            _primary.Enabled = wizard.IsPrimaryActionEnabled && !_confirming;
        }
        finally { _applying = false; }
    }

    private async Task PrimaryAsync()
    {
        var wizard = _wizard;
        if (wizard.IsFoldersOnly)
        {
            if (wizard.HasAnyChoice) Finish(wizard.BuildResult());
            return;
        }

        if (wizard.IsFoldersStep)
        {
            wizard.GoToStartStep();
            return;
        }

        _confirming = true;
        Apply();
        try
        {
            if (await wizard.ConfirmStartAsync()) Finish(wizard.BuildResult());
        }
        finally
        {
            _confirming = false;
            if (!_completion.Task.IsCompleted) Apply();
        }
    }

    private void Finish(IntelligenceSetupDialogResult? result)
    {
        if (!_completion.TrySetResult(result)) return;
        _sheet.Dismiss();
    }

    private sealed class DateListener(Action<long> picked) : Java.Lang.Object, IMaterialPickerOnPositiveButtonClickListener
    {
        public void OnPositiveButtonClick(Java.Lang.Object? selection)
        {
            if (selection is Java.Lang.Long value) picked(value.LongValue());
        }
    }
}

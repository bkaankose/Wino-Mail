using System.Globalization;
using Android.Views;
using Android.Widget;
using Google.Android.Material.DatePicker;
using Google.Android.Material.ProgressIndicator;
using Google.Android.Material.TimePicker;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.Android;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.Accounts;

/// <summary>
/// Automatic replies of one account (Windows AutomaticRepliesPage). The status bars come first (permission needed,
/// permission expired, load error with Try again, save error, managed in Gmail, not supported), then the form once the
/// server answered: the Send automatic replies and time period switches, the four date and time rows of the period
/// (each opens its Material picker), the time zone and validation lines, the message sections (the audience is a
/// picker, the messages are text rows that open the field), and Save and Discard as action rows. Loading and the
/// permission sign-in show a centred progress indicator. Navigation parameter: the account id.
/// </summary>
public sealed class AutomaticRepliesPageFragment : SettingsPageFragment<AutomaticRepliesPageViewModel>, ISettingsPageTitleSource, ISettingsPageBarSource
{
    public string? PageTitle => Translator.AutomaticReplies_Title;

    private bool _formVisible;

    /// <summary>Save exists only while the form does (the account is loaded and supports automatic replies).</summary>
    public string? BarActionTitle => _formVisible ? Translator.Buttons_Save : null;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.None;

    public void InvokeBarAction() => Run(VM.SaveCommand);

    public static async Task InitializeAsync(AutomaticRepliesPageViewModel viewModel, Wino.Core.Domain.Models.Navigation.NavigationMode mode, object? parameter)
    {
        viewModel.OnNavigatedTo(mode, parameter);
        await viewModel.LoadAsync(parameter);
    }

    protected override void BuildPage()
    {
        var vm = VM;
        BuildStatusBars();
        BuildBusyIndicator();

        var form = Add(Stack(0));
        Bind.Visible(form, vm, nameof(vm.IsFormVisible), s => s.IsFormVisible);
        Bind.Bind(vm, nameof(vm.IsFormVisible), s => s.IsFormVisible, visible =>
        {
            _formVisible = visible;
            UpdateTitle();
        });
        BuildEnabledAndSchedule(form);
        BuildMessages(form);
        BuildFooter(form);
    }

    private void BuildStatusBars()
    {
        var vm = VM;

        var needsPermission = new WinoSettingsBanner(Ctx, Translator.Mobile_AutoReplies_PermissionBanner, warning: false,
            Translator.Mobile_AutoReplies_GrantAccess, () => Run(vm.GrantPermissionCommand));
        Add(needsPermission);
        Bind.Visible(needsPermission, vm, nameof(vm.Availability), s => s.IsNeedsPermissionVisible);
        Bind.Visible(needsPermission, vm, nameof(vm.IsLoading), s => s.IsNeedsPermissionVisible);

        var expired = StatusBar(WinoInfoBarSeverity.Warning, Translator.AutomaticReplies_PermissionExpiredTitle,
            Translator.AutomaticReplies_PermissionExpiredMessage, Translator.Buttons_SignIn, () => Run(vm.GrantPermissionCommand));
        Bind.Visible(expired, vm, nameof(vm.Availability), s => s.IsPermissionExpiredVisible);
        Bind.Visible(expired, vm, nameof(vm.IsLoading), s => s.IsPermissionExpiredVisible);

        var loadError = StatusBar(WinoInfoBarSeverity.Error, Translator.AutomaticReplies_LoadErrorTitle, vm.LoadError,
            Translator.Buttons_TryAgain, () => Run(vm.RetryCommand));
        Bind.Bind(vm, nameof(vm.LoadError), s => s.LoadError, text => loadError.Message = text);
        Bind.Visible(loadError, vm, nameof(vm.IsLoadErrorVisible), s => s.IsLoadErrorVisible);

        var saveError = StatusBar(WinoInfoBarSeverity.Error, Translator.AutomaticReplies_SaveErrorTitle, vm.SaveError, null, null);
        Bind.Bind(vm, nameof(vm.SaveError), s => s.SaveError, text => saveError.Message = text);
        Bind.Visible(saveError, vm, nameof(vm.IsSaveErrorVisible), s => s.IsSaveErrorVisible);

        var managedOnWeb = StatusBar(WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_GmailTitle,
            Translator.AutomaticReplies_GmailMessage, Translator.AutomaticReplies_OpenGmailSettings,
            () => Run(vm.OpenWebSettingsCommand));
        Bind.Visible(managedOnWeb, vm, nameof(vm.IsManagedOnWebVisible), s => s.IsManagedOnWebVisible);

        var notSupported = StatusBar(WinoInfoBarSeverity.Informational, null, Translator.AutomaticReplies_NotSupported, null, null);
        Bind.Visible(notSupported, vm, nameof(vm.IsNotSupportedVisible), s => s.IsNotSupportedVisible);

        foreach (var bar in new View[] { needsPermission, expired, loadError, saveError })
            bar.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
    }

    private WinoInfoBar StatusBar(WinoInfoBarSeverity severity, string? title, string? message, string? actionTitle, Action? action)
    {
        var bar = InfoBar(severity, title, message);
        if (actionTitle is not null && action is not null)
        {
            bar.ActionTitle = actionTitle;
            EventHandler handler = (_, _) => action();
            bar.ActionInvoked += handler;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        }
        return Add(bar);
    }

    private void BuildBusyIndicator()
    {
        var vm = VM;
        var spinner = new CircularProgressIndicator(Ctx) { Indeterminate = true, IndicatorSize = WinoTokens.Px(Ctx, Resource.Dimension.wino_glyph_hero) };
        var text = Text(vm.LoadingText, WinoTextStyle.Description);
        text.Gravity = GravityFlags.Center;
        text.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        Bind.Bind(vm, nameof(vm.LoadingText), s => s.LoadingText, value => text.Text = value);
        Bind.Visible(text, vm, nameof(vm.IsLoadingTextVisible), s => s.IsLoadingTextVisible);

        var stack = new LinearLayout(Ctx) { Orientation = Orientation.Vertical };
        stack.SetGravity(GravityFlags.CenterHorizontal);
        stack.AddView(spinner, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        stack.AddView(text, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_m)
        });
        WinoTokens.Pad(stack, 0, Resource.Dimension.wino_space_5xl, 0, Resource.Dimension.wino_space_5xl);
        Bind.Visible(Add(stack), vm, nameof(vm.IsBusyIndicatorVisible), s => s.IsBusyIndicatorVisible);
    }

    private void BuildEnabledAndSchedule(LinearLayout form)
    {
        var vm = VM;
        var enabled = Bind.Switch(vm, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v, Translator.AutomaticReplies_EnabledHeader);
        Bind.Enabled(enabled, vm, nameof(vm.IsFormEditable), s => s.IsFormEditable);
        AddTo(form, MainSwitchBar(Translator.AutomaticReplies_EnabledHeader, enabled), 0);

        var schedule = Bind.Switch(vm, nameof(vm.IsScheduled), s => s.IsScheduled, (s, v) => s.IsScheduled = v, Translator.Mobile_AutoReplies_OnlyPeriod);
        var scheduleCard = Card(Translator.Mobile_AutoReplies_OnlyPeriod, null, WinoIconGlyph.Clock, schedule);
        Bind.Enabled(scheduleCard, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);

        var starts = DateTimeRow(Translator.AutomaticReplies_Starts, nameof(vm.StartDate), s => s.StartDate, (s, v) => s.StartDate = v,
            nameof(vm.StartTime), s => s.StartTime, (s, v) => s.StartTime = v);
        var ends = DateTimeRow(Translator.AutomaticReplies_Ends, nameof(vm.EndDate), s => s.EndDate, (s, v) => s.EndDate = v,
            nameof(vm.EndTime), s => s.EndTime, (s, v) => s.EndTime = v);
        Bind.Enabled(starts, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);
        Bind.Enabled(ends, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);
        Bind.Visible(starts, vm, nameof(vm.IsScheduled), s => s.IsScheduled);
        Bind.Visible(ends, vm, nameof(vm.IsScheduled), s => s.IsScheduled);

        var schedules = Group(null, scheduleCard, starts, ends);
        Bind.Visible(schedules, vm, nameof(vm.IsEnabled), s => s.IsEnabled);
        AddTo(form, schedules, 0);

        var timeZone = Note(vm.TimeZoneCaption, WinoColors.SecondaryText(Ctx));
        Bind.Visible(timeZone, vm, nameof(vm.IsScheduled), s => s.IsScheduled);
        AddNote(form, timeZone);

        var validation = Note(vm.ScheduleValidationMessage, WinoColors.Critical(Ctx));
        validation.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        Bind.Bind(vm, nameof(vm.ScheduleValidationMessage), s => s.ScheduleValidationMessage, text => validation.Text = text);
        Bind.Visible(validation, vm, nameof(vm.IsScheduleValidationVisible), s => s.IsScheduleValidationVisible);
        AddNote(form, validation);
    }

    /// <summary>The page's main switch bar (design MainSwitch), inset like the section headers.</summary>
    private LinearLayout MainSwitchBar(string title, View control)
    {
        var host = new LinearLayout(Ctx) { Orientation = Orientation.Vertical };
        int inset = WinoTokens.Px(Ctx, Resource.Dimension.wino_m3_settings_content_padding);
        host.SetPadding(inset, 0, inset, 0);
        host.AddView(new WinoSettingsMainSwitch(Ctx, title, control), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return host;
    }

    /// <summary>"Starts" or "Ends": one row with the date and time. Tapping opens the date picker, then the time picker.</summary>
    private WinoSettingsCard DateTimeRow(string title, string dateProperty, Func<AutomaticRepliesPageViewModel, DateTimeOffset?> readDate, Action<AutomaticRepliesPageViewModel, DateTimeOffset?> writeDate,
        string timeProperty, Func<AutomaticRepliesPageViewModel, TimeSpan> readTime, Action<AutomaticRepliesPageViewModel, TimeSpan> writeTime)
    {
        var vm = VM;
        var value = Text(null, WinoTextStyle.Description);
        void Render()
        {
            value.Text = readDate(vm) is { } day
                ? $"{day.Date.ToString("d", CultureInfo.CurrentCulture)}, {DateTime.Today.Add(readTime(vm)).ToString("t", CultureInfo.CurrentCulture)}"
                : string.Empty;
        }
        Bind.Bind(vm, dateProperty, readDate, _ => Render());
        Bind.Bind(vm, timeProperty, readTime, _ => Render());
        return NavigationCard(title, null, WinoIconGlyph.Calendar, () => PickDate(title, readDate(vm), date =>
        {
            writeDate(vm, date);
            PickTime(title, readTime(vm), time => writeTime(vm, time));
        }), value);
    }

    private void BuildMessages(LinearLayout form)
    {
        var vm = VM;
        var internalField = Bind.TextField(vm, nameof(vm.InternalMessage), s => s.InternalMessage, (s, v) => s.InternalMessage = v,
            Translator.AutomaticReplies_MessagePlaceholder, multiline: true);
        var internalCard = StackedCard(vm.InternalMessageLabel, null, WinoIconGlyph.None, internalField);
        Bind.Bind(vm, nameof(vm.InternalMessageLabel), s => s.InternalMessageLabel, label =>
        {
            internalCard.Header = label;
            internalField.ContentDescription = label;
        });
        Bind.Bind(vm, nameof(vm.InternalMessageHadFormatting), s => s.InternalMessageHadFormatting,
            formatted => internalCard.Description = formatted ? Translator.AutomaticReplies_FormattingCaption : null);
        Bind.Enabled(internalCard, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);

        var firstSection = Group(vm.FirstSectionHeader, internalCard);
        Bind.Bind(vm, nameof(vm.FirstSectionHeader), s => s.FirstSectionHeader, header => firstSection.Title = header);
        AddTo(form, firstSection, 0);

        var internalFormatting = Note(Translator.AutomaticReplies_FormattingCaption, WinoColors.SecondaryText(Ctx));
        Bind.Visible(internalFormatting, vm, nameof(vm.InternalMessageHadFormatting), s => s.InternalMessageHadFormatting);
        AddNote(form, internalFormatting);

        var caution = Note(Translator.AutomaticReplies_EmptyMessageCaution, WinoColors.Caution(Ctx));
        caution.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        caution.SetCompoundDrawablesRelativeWithIntrinsicBounds(
            WinoIcons.Drawable(Ctx, WinoIconGlyph.Warning, WinoTokens.Dp(Ctx, Resource.Dimension.wino_glyph_s), WinoColors.Caution(Ctx)), null, null, null);
        caution.CompoundDrawablePadding = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s);
        Bind.Visible(caution, vm, nameof(vm.IsEmptyMessageCautionVisible), s => s.IsEmptyMessageCautionVisible);
        AddNote(form, caution);

        string[] audiences = [Translator.AutomaticReplies_AudienceNone, Translator.AutomaticReplies_AudienceContactsOnly, Translator.AutomaticReplies_AudienceAll];
        var audience = Card(Translator.AutomaticReplies_AudienceHeader, null, WinoIconGlyph.None,
            Bind.PopUp(vm, audiences, nameof(vm.ExternalAudienceIndex), s => s.ExternalAudienceIndex, (s, v) => s.ExternalAudienceIndex = v));
        Bind.Enabled(audience, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);

        var externalField = Bind.TextField(vm, nameof(vm.ExternalMessage), s => s.ExternalMessage, (s, v) => s.ExternalMessage = v,
            Translator.AutomaticReplies_MessagePlaceholder, multiline: true);
        externalField.ContentDescription = Translator.AutomaticReplies_ExternalMessageLabel;
        var externalCard = StackedCard(Translator.AutomaticReplies_ExternalMessageLabel, null, WinoIconGlyph.None, externalField);
        Bind.Bind(vm, nameof(vm.ExternalMessageHadFormatting), s => s.ExternalMessageHadFormatting,
            formatted => externalCard.Description = formatted ? Translator.AutomaticReplies_FormattingCaption : null);
        Bind.Enabled(externalCard, vm, nameof(vm.IsExternalMessageEnabled), s => s.IsExternalMessageEnabled);
        Bind.Visible(externalCard, vm, nameof(vm.SupportsSeparateExternalMessage), s => s.SupportsSeparateExternalMessage);

        var outside = Stack(0, Group(Translator.AutomaticReplies_OutsideHeader, audience, externalCard));
        var externalFormatting = Note(Translator.AutomaticReplies_FormattingCaption, WinoColors.SecondaryText(Ctx));
        Bind.Visible(externalFormatting, vm, nameof(vm.ExternalMessageHadFormatting), s => s.ExternalMessageHadFormatting && s.SupportsSeparateExternalMessage);
        Bind.Visible(externalFormatting, vm, nameof(vm.SupportsSeparateExternalMessage), s => s.ExternalMessageHadFormatting && s.SupportsSeparateExternalMessage);
        AddNote(outside, externalFormatting);
        Bind.Visible(outside, vm, nameof(vm.SupportsExternalAudience), s => s.SupportsExternalAudience);
        AddTo(form, outside, 0);
    }

    private void BuildFooter(LinearLayout form)
    {
        var vm = VM;
        AddTo(form, Group(null,
            ActionCard(Translator.Buttons_Discard, vm.DiscardCommand)), 0);

        var spinner = new CircularProgressIndicator(Ctx) { Indeterminate = true, IndicatorSize = WinoTokens.Px(Ctx, Resource.Dimension.wino_glyph_l) };
        var saving = Row(spinner, Text(Translator.AutomaticReplies_Saving, WinoTextStyle.Description));
        saving.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        Bind.Visible(saving, vm, nameof(vm.IsSaving), s => s.IsSaving);
        AddNote(form, saving);
    }

        private void PickDate(string title, DateTimeOffset? current, Action<DateTimeOffset> picked)
    {
        if (WinoMaterialAccent.FragmentManager(Ctx) is not { IsStateSaved: false } manager) return;
        var day = (current ?? DateTimeOffset.Now).Date;
        // The picker works in UTC midnights.
        long selection = new DateTimeOffset(day.Year, day.Month, day.Day, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var picker = MaterialDatePicker.Builder.DatePicker()
            .SetTitleText(title)
            .SetSelection(Java.Lang.Long.ValueOf(selection))
            .Build();
        picker.AddOnPositiveButtonClickListener(new DateListener(milliseconds =>
        {
            var utc = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime;
            picked(new DateTimeOffset(new DateTime(utc.Year, utc.Month, utc.Day, 0, 0, 0, DateTimeKind.Local)));
        }));
        picker.Show(manager, "wino.automatic_replies.date");
    }

    private void PickTime(string title, TimeSpan current, Action<TimeSpan> picked)
    {
        if (WinoMaterialAccent.FragmentManager(Ctx) is not { IsStateSaved: false } manager) return;
        var picker = new MaterialTimePicker.Builder()
            .SetTimeFormat(global::Android.Text.Format.DateFormat.Is24HourFormat(Ctx) ? TimeFormat.Clock24h : TimeFormat.Clock12h)
            .SetHour(current.Hours)
            .SetMinute(current.Minutes)
            .SetTitleText(title)
            .Build();
        picker.AddOnPositiveButtonClickListener(new ClickListener(() => picked(new TimeSpan(picker.Hour, picker.Minute, 0))));
        picker.Show(manager, "wino.automatic_replies.time");
    }

    private TextView Note(string? text, global::Android.Graphics.Color color)
    {
        var note = Text(text, WinoTextStyle.Description);
        note.SetTextColor(color);
        return note;
    }

    /// <summary>A line under a section, with the section header's inset.</summary>
    private void AddNote(LinearLayout stack, View note)
    {
        int inset = WinoTokens.Px(Ctx, Resource.Dimension.wino_m3_settings_header_start);
        var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = WinoTokens.Px(Ctx, Resource.Dimension.wino_space_s),
            MarginStart = inset,
            MarginEnd = inset
        };
        stack.AddView(note, layout);
    }

    private void Run(CommunityToolkit.Mvvm.Input.IAsyncRelayCommand command)
    {
        if (command.CanExecute(null)) AccountSettingsParts.Run(command.ExecuteAsync(null), ReportError);
    }

    private sealed class DateListener(Action<long> picked) : Java.Lang.Object, IMaterialPickerOnPositiveButtonClickListener
    {
        public void OnPositiveButtonClick(Java.Lang.Object? selection)
        {
            if (selection is Java.Lang.Long value) picked(value.LongValue());
        }
    }

    private sealed class ClickListener(Action action) : Java.Lang.Object, View.IOnClickListener
    {
        public void OnClick(View? v) => action();
    }
}

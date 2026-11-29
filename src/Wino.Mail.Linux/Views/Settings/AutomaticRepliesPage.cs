using System.Globalization;
using System.Windows.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Calendar;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// An account's automatic replies (Windows AutomaticRepliesPage): the permission, load, save, Gmail and unsupported
/// notices, then the form (on or off, the optional period with start and end, the message inside the organization, the
/// audience and message outside it) with Discard and Save in a bottom bar. The navigation parameter is the account id.
/// </summary>
internal sealed class AutomaticRepliesPage(AutomaticRepliesPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<AutomaticRepliesPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private readonly List<WinoSettingsGroup> _formGroups = [];
    private WinoSettingsGroup? _outside;
    private Adw.PreferencesRow? _externalMessageRow;
    private Gtk.ActionBar? _commands;
    private Adw.SwitchRow? _enabledRow;
    private Gtk.Switch? _scheduleSwitch;
    private Adw.ComboRow? _audienceRow;
    private MessageField? _internalMessage;
    private MessageField? _externalMessage;
    private DateField? _startDate;
    private DateField? _endDate;
    private WinoTimePicker? _startTime;
    private WinoTimePicker? _endTime;
    private readonly Dictionary<string, WinoInfoBar> _bars = [];

#if DEBUG
    internal static AutomaticRepliesPage? DebugCurrent { get; private set; }
#endif

    public string? PageTitle => Translator.AutomaticReplies_Title;

    public string? PageDescription => Translator.AutomaticReplies_Description;

    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        Bar("permission", WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_NeedsPermissionTitle, Translator.AutomaticReplies_NeedsPermissionMessage,
            Translator.Buttons_Continue, vm.GrantPermissionCommand, nameof(vm.IsNeedsPermissionVisible), static s => s.IsNeedsPermissionVisible);
        Bar("expired", WinoInfoBarSeverity.Warning, Translator.AutomaticReplies_PermissionExpiredTitle, Translator.AutomaticReplies_PermissionExpiredMessage,
            Translator.Buttons_SignIn, vm.GrantPermissionCommand, nameof(vm.IsPermissionExpiredVisible), static s => s.IsPermissionExpiredVisible);
        var loadError = Bar("load-error", WinoInfoBarSeverity.Error, Translator.AutomaticReplies_LoadErrorTitle, null,
            Translator.Buttons_TryAgain, vm.RetryCommand, nameof(vm.IsLoadErrorVisible), static s => s.IsLoadErrorVisible);
        Settings.Bind(vm, nameof(vm.LoadError), static s => s.LoadError, text => loadError.Message = text);
        var saveError = Bar("save-error", WinoInfoBarSeverity.Error, Translator.AutomaticReplies_SaveErrorTitle, null,
            null, null, nameof(vm.IsSaveErrorVisible), static s => s.IsSaveErrorVisible);
        Settings.Bind(vm, nameof(vm.SaveError), static s => s.SaveError, text => saveError.Message = text);
        Bar("web", WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_GmailTitle, Translator.AutomaticReplies_GmailMessage,
            Translator.AutomaticReplies_OpenGmailSettings, vm.OpenWebSettingsCommand, nameof(vm.IsManagedOnWebVisible), static s => s.IsManagedOnWebVisible);
        Bar("unsupported", WinoInfoBarSeverity.Informational, null, Translator.AutomaticReplies_NotSupported,
            null, null, nameof(vm.IsNotSupportedVisible), static s => s.IsNotSupportedVisible);

        BuildBusy();
        BuildSwitchAndPeriod();
        BuildMessages();
        BuildCommands();

        Settings.Bind(vm, nameof(vm.IsFormVisible), static s => s.IsFormVisible, _ => RefreshForm());
        Settings.Bind(vm, nameof(vm.SupportsExternalAudience), static s => s.SupportsExternalAudience, _ => RefreshForm());
        Settings.Bind(vm, nameof(vm.SupportsSeparateExternalMessage), static s => s.SupportsSeparateExternalMessage, _ => RefreshForm());
#if DEBUG
        DebugCurrent = this;
#endif
    }

    protected override async Task NavigateAsync(NavigationMode mode, object? parameter)
    {
        await base.NavigateAsync(mode, parameter);
        await ViewModel.LoadAsync(parameter);
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        return base.DeactivateAsync();
    }

    private WinoInfoBar Bar(string key, WinoInfoBarSeverity severity, string? title, string? message, string? action, ICommand? command,
        string property, Func<AutomaticRepliesPageViewModel, bool> visible)
    {
        var bar = new WinoInfoBar(severity, title, message) { IsClosable = false, ActionTitle = action, IsOpen = false };
        Settings.Own(bar);
        if (command is not null) bar.ActionInvoked += _ => Run(command);
        var group = NonRowGroup(bar.Root);
        group.Root.SetVisible(false);
        Settings.Bind(ViewModel, property, visible, shown =>
        {
            bar.IsOpen = shown;
            group.Root.SetVisible(shown);
        });
        _bars[key] = bar;
        return bar;
    }

    private void BuildBusy()
    {
        var vm = ViewModel;
        var spinner = Adw.Spinner.New();
        spinner.SetSizeRequest(32, 32);
        spinner.SetHalign(Gtk.Align.Center);
        WinoA11y.Label(spinner, vm.LoadingText);
        var label = Gtk.Label.New(string.Empty);
        label.AddCssClass("dim-label");
        label.SetWrap(true);
        label.SetJustify(Gtk.Justification.Center);
        Settings.Bind(vm, nameof(vm.LoadingText), static s => s.LoadingText, text =>
        {
            label.SetText(text);
            WinoA11y.Label(spinner, text);
        });
        Settings.Visible(label, vm, nameof(vm.IsLoadingTextVisible), static s => s.IsLoadingTextVisible);
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        box.SetHalign(Gtk.Align.Center);
        box.SetMarginTop(24);
        box.Append(spinner);
        box.Append(label);
        var group = NonRowGroup(box);
        Settings.Visible(group.Root, vm, nameof(vm.IsBusyIndicatorVisible), static s => s.IsBusyIndicatorVisible);
    }

    private void BuildSwitchAndPeriod()
    {
        var vm = ViewModel;
        var enabled = _enabledRow = Settings.Switch(vm, Translator.AutomaticReplies_EnabledHeader, Translator.AutomaticReplies_EnabledDescription, WinoIconGlyph.Reply,
            nameof(vm.IsEnabled), static s => s.IsEnabled, static (s, v) => s.IsEnabled = v);
        Settings.Enabled(enabled, vm, nameof(vm.IsFormEditable), static s => s.IsFormEditable);

        var startDate = _startDate = Settings.Scope.Own(new DateField(Translator.AutomaticReplies_StartDate));
        var startTime = _startTime = Settings.Scope.Own(new WinoTimePicker(Translator.AutomaticReplies_StartTime) { Formatter = FormatTime });
        var endDate = _endDate = Settings.Scope.Own(new DateField(Translator.AutomaticReplies_EndDate));
        var endTime = _endTime = Settings.Scope.Own(new WinoTimePicker(Translator.AutomaticReplies_EndTime) { Formatter = FormatTime });
        startTime.RefreshLabel();
        endTime.RefreshLabel();

        var starts = WinoSettingsRows.Action(Translator.AutomaticReplies_Starts);
        WinoSettingsRows.Suffix(starts, startDate.Root);
        WinoSettingsRows.Suffix(starts, startTime.Root);
        Settings.Enabled(starts, vm, nameof(vm.IsScheduled), static s => s.IsScheduled);
        var ends = WinoSettingsRows.Action(Translator.AutomaticReplies_Ends);
        WinoSettingsRows.Suffix(ends, endDate.Root);
        WinoSettingsRows.Suffix(ends, endTime.Root);
        Settings.Enabled(ends, vm, nameof(vm.IsScheduled), static s => s.IsScheduled);

        Settings.Bind(vm, nameof(vm.StartDate), static s => s.StartDate, date => startDate.Date = date is { } value ? DateOnly.FromDateTime(value.Date) : null);
        Settings.Bind(vm, nameof(vm.EndDate), static s => s.EndDate, date => endDate.Date = date is { } value ? DateOnly.FromDateTime(value.Date) : null);
        Settings.Bind(vm, nameof(vm.StartTime), static s => s.StartTime, time => startTime.Time = time);
        Settings.Bind(vm, nameof(vm.EndTime), static s => s.EndTime, time => endTime.Time = time);
        startDate.Changed += date => ViewModel.StartDate = LocalDate(date);
        endDate.Changed += date => ViewModel.EndDate = LocalDate(date);
        startTime.TimeChanged += (_, time) => ViewModel.StartTime = time;
        endTime.TimeChanged += (_, time) => ViewModel.EndTime = time;

        var zone = WinoSettingsRows.Caption(vm.TimeZoneCaption);
        var validationGlyph = WinoIcons.Label(WinoIconGlyph.AlertCircle, 14);
        validationGlyph.AddCssClass("error");
        validationGlyph.SetValign(Gtk.Align.Start);
        var validationText = WinoSettingsRows.Caption(null);
        validationText.RemoveCssClass("dim-label");
        validationText.AddCssClass("error");
        validationText.SetHexpand(true);
        var validation = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        validation.Append(validationGlyph);
        validation.Append(validationText);
        Settings.Bind(vm, nameof(vm.ScheduleValidationMessage), static s => s.ScheduleValidationMessage, text =>
        {
            validationText.SetText(text);
            WinoA11y.Label(validation, text);
        });
        Settings.Visible(validation, vm, nameof(vm.IsScheduleValidationVisible), static s => s.IsScheduleValidationVisible);
        var notes = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        notes.Append(zone);
        notes.Append(validation);

        var period = WinoSettingsRows.Expander(Translator.AutomaticReplies_ScheduleHeader, Translator.AutomaticReplies_ScheduleDescription, WinoIconGlyph.Clock, false,
            starts, ends, WinoSettingsRows.Custom(notes, vm.TimeZoneCaption));
        _scheduleSwitch = WinoSettingsRows.Suffix(period, Settings.SwitchSuffix(vm, Translator.AutomaticReplies_ScheduleHeader,
            nameof(vm.IsScheduled), static s => s.IsScheduled, static (s, v) => s.IsScheduled = v));
        Settings.Bind(vm, nameof(vm.IsScheduled), static s => s.IsScheduled, period.SetExpanded);
        Settings.Enabled(period, vm, nameof(vm.AreDetailsEnabled), static s => s.AreDetailsEnabled);

        _formGroups.Add(Page.AddGroup(null, null, enabled, period));
    }

    private void BuildMessages()
    {
        var vm = ViewModel;
        var inside = Page.AddGroup();
        Settings.Bind(vm, nameof(vm.FirstSectionHeader), static s => s.FirstSectionHeader, title => inside.Title = title);
        var internalMessage = _internalMessage = MessageField.Create(this, nameof(vm.InternalMessage), static s => s.InternalMessage, static (s, v) => s.InternalMessage = v,
            nameof(vm.InternalMessageHadFormatting), static s => s.InternalMessageHadFormatting);
        Settings.Bind(vm, nameof(vm.InternalMessageLabel), static s => s.InternalMessageLabel, internalMessage.SetLabel);
        Settings.Enabled(internalMessage.Text, vm, nameof(vm.AreDetailsEnabled), static s => s.AreDetailsEnabled);

        var cautionGlyph = WinoIcons.Label(WinoIconGlyph.Warning, 14);
        cautionGlyph.AddCssClass("warning");
        cautionGlyph.SetValign(Gtk.Align.Start);
        var cautionText = WinoSettingsRows.Caption(Translator.AutomaticReplies_EmptyMessageCaution);
        cautionText.RemoveCssClass("dim-label");
        cautionText.SetHexpand(true);
        var caution = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        caution.Append(cautionGlyph);
        caution.Append(cautionText);
        WinoA11y.Label(caution, Translator.AutomaticReplies_EmptyMessageCaution);
        Settings.Visible(caution, vm, nameof(vm.IsEmptyMessageCautionVisible), static s => s.IsEmptyMessageCautionVisible);
        internalMessage.Box.Append(caution);
        inside.Add(WinoSettingsRows.Custom(internalMessage.Box, Translator.AutomaticReplies_InternalMessageLabel));
        _formGroups.Add(inside);

        var outside = _outside = Page.AddGroup(Translator.AutomaticReplies_OutsideHeader);
        var audience = _audienceRow = Settings.Choice(vm, Translator.AutomaticReplies_AudienceHeader, null, WinoIconGlyph.None,
            [Translator.AutomaticReplies_AudienceNone, Translator.AutomaticReplies_AudienceContactsOnly, Translator.AutomaticReplies_AudienceAll],
            nameof(vm.ExternalAudienceIndex), static s => s.ExternalAudienceIndex, static (s, v) => s.ExternalAudienceIndex = v);
        Settings.Enabled(audience, vm, nameof(vm.AreDetailsEnabled), static s => s.AreDetailsEnabled);
        var externalMessage = _externalMessage = MessageField.Create(this, nameof(vm.ExternalMessage), static s => s.ExternalMessage, static (s, v) => s.ExternalMessage = v,
            nameof(vm.ExternalMessageHadFormatting), static s => s.ExternalMessageHadFormatting);
        externalMessage.SetLabel(Translator.AutomaticReplies_ExternalMessageLabel);
        Settings.Enabled(externalMessage.Text, vm, nameof(vm.IsExternalMessageEnabled), static s => s.IsExternalMessageEnabled);
        _externalMessageRow = WinoSettingsRows.Custom(externalMessage.Box, Translator.AutomaticReplies_ExternalMessageLabel);
        outside.AddRange(audience, _externalMessageRow);
    }

    private void BuildCommands()
    {
        var vm = ViewModel;
        var bar = _commands = Gtk.ActionBar.New();
        var saving = Adw.Spinner.New();
        WinoA11y.Label(saving, Translator.AutomaticReplies_Saving);
        saving.SetTooltipText(Translator.AutomaticReplies_Saving);
        Settings.Visible(saving, vm, nameof(vm.IsSaving), static s => s.IsSaving);
        var discard = WinoA11y.Rename(Settings.Button(Translator.Buttons_Discard, vm.DiscardCommand), Translator.Buttons_Discard);
        var save = WinoA11y.Rename(Settings.Button(Translator.Buttons_Save, vm.SaveCommand, suggested: true, icon: WinoIconGlyph.Save), Translator.Buttons_Save);
        bar.PackEnd(save);
        bar.PackEnd(discard);
        bar.PackEnd(saving);
        Page.SetBottomBar(bar);
    }

    private void RefreshForm()
    {
        if (IsReleased) return;
        var vm = ViewModel;
        var form = vm.IsFormVisible;
        foreach (var group in _formGroups) group.Root.SetVisible(form);
        _outside?.Root.SetVisible(form && vm.SupportsExternalAudience);
        _externalMessageRow?.SetVisible(vm.SupportsSeparateExternalMessage);
        _commands?.SetVisible(form);
    }

    private WinoSettingsGroup NonRowGroup(Gtk.Widget content)
    {
        var group = Page.AddGroup();
        group.HidesWhenEmpty = false;
        group.Root.Add(content);
        return group;
    }

    private string FormatTime(TimeSpan time)
        => DateTime.Today.Add(time).ToString(ViewModel.TimePickerClockIdentifier == "24HourClock" ? "HH:mm" : "h:mm tt", CultureInfo.CurrentCulture);

    private static DateTimeOffset LocalDate(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    private static void Run(ICommand command)
    {
        if (command.CanExecute(null)) command.Execute(null);
    }

    /// <summary>A labelled multi-line plain-text field with a placeholder and the "formatted in another app" caption.</summary>
    private sealed class MessageField
    {
        private MessageField(Gtk.Box box, Gtk.Label label, Gtk.TextView text)
        {
            Box = box;
            Label = label;
            Text = text;
        }

        public Gtk.Box Box { get; }

        public Gtk.Label Label { get; }

        public Gtk.TextView Text { get; }

        public void SetLabel(string text)
        {
            Label.SetText(text);
            WinoA11y.Label(Text, text);
        }

        public static MessageField Create(AutomaticRepliesPage page, string property, Func<AutomaticRepliesPageViewModel, string> read,
            Action<AutomaticRepliesPageViewModel, string> write, string formattedProperty, Func<AutomaticRepliesPageViewModel, bool> formatted)
        {
            var label = Gtk.Label.New(string.Empty);
            label.SetXalign(0);
            label.SetWrap(true);
            label.AddCssClass("heading");

            var text = Gtk.TextView.New();
            text.SetWrapMode(Gtk.WrapMode.WordChar);
            text.SetAcceptsTab(false);
            text.SetTopMargin(8);
            text.SetBottomMargin(8);
            text.SetLeftMargin(8);
            text.SetRightMargin(8);
            WinoA11y.Description(text, Translator.AutomaticReplies_MessagePlaceholder);

            var placeholder = Gtk.Label.New(Translator.AutomaticReplies_MessagePlaceholder);
            placeholder.AddCssClass("dim-label");
            placeholder.SetXalign(0);
            placeholder.SetYalign(0);
            placeholder.SetHalign(Gtk.Align.Start);
            placeholder.SetValign(Gtk.Align.Start);
            placeholder.SetMarginTop(8);
            placeholder.SetMarginStart(10);
            placeholder.SetCanTarget(false);
            placeholder.SetCanFocus(false);
            placeholder.AccessibleRole = Gtk.AccessibleRole.Presentation;

            var scroller = Gtk.ScrolledWindow.New();
            scroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
            scroller.SetMinContentHeight(120);
            scroller.SetMaxContentHeight(320);
            scroller.SetPropagateNaturalHeight(true);
            scroller.SetChild(text);
            var overlay = Gtk.Overlay.New();
            overlay.AddCssClass("card");
            overlay.SetChild(scroller);
            overlay.AddOverlay(placeholder);

            var caption = WinoSettingsRows.Caption(Translator.AutomaticReplies_FormattingCaption);
            page.Settings.Visible(caption, page.ViewModel, formattedProperty, formatted);

            var box = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
            box.Append(label);
            box.Append(overlay);
            box.Append(caption);

            var buffer = text.GetBuffer();
            var binding = page.Settings.Scope.Own(new PropertyBinding<AutomaticRepliesPageViewModel, string>(page.ViewModel, property, read, value =>
            {
                value ??= string.Empty;
                if (!string.Equals(BufferText(buffer), value, StringComparison.Ordinal)) buffer.SetText(value, -1);
                placeholder.SetVisible(value.Length == 0);
            }, page.Dispatcher, page.ReportError, write));
            page.Settings.Own(GtkSignals.Connect<Gtk.TextBuffer>(h => buffer.OnChanged += h, h => buffer.OnChanged -= h, (_, _) =>
            {
                var current = BufferText(buffer);
                placeholder.SetVisible(current.Length == 0);
                binding.UpdateSource(current);
            }));
            return new MessageField(box, label, text);
        }

        private static string BufferText(Gtk.TextBuffer buffer)
        {
            buffer.GetBounds(out var start, out var end);
            return buffer.GetText(start, end, false);
        }
    }

    /// <summary>A button showing a date; a click opens the date picker popover.</summary>
    private sealed class DateField : IDisposable
    {
        private readonly WinoDatePickerPopover _popover;
        private readonly IDisposable _clicked;
        private readonly string _accessibleLabel;
        private DateOnly? _date;

        public DateField(string accessibleLabel)
        {
            _accessibleLabel = accessibleLabel;
            Root = Gtk.Button.NewWithLabel(accessibleLabel);
            WinoA11y.Rename(Root, accessibleLabel);
            WinoA11y.HasPopup(Root);
            _popover = new WinoDatePickerPopover(Root) { FirstDayOfWeek = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek };
            _popover.DateSelected += (_, date) => Pick(date);
            _clicked = GtkSignals.OnClicked(Root, () =>
            {
                _popover.SelectedDate = _date;
                _popover.Popup();
            });
        }

        public Gtk.Button Root { get; }

        public DateOnly? Date
        {
            get => _date;
            set
            {
                _date = value;
                Root.SetLabel(value is { } date ? date.ToDateTime(TimeOnly.MinValue).ToString("D", CultureInfo.CurrentCulture) : _accessibleLabel);
            }
        }

        public event Action<DateOnly>? Changed;

        /// <summary>A pick as the popover makes it, for checks without a pointer.</summary>
        public void Pick(DateOnly date)
        {
            Date = date;
            Changed?.Invoke(date);
        }

        public void Dispose()
        {
            _clicked.Dispose();
            Changed = null;
            _popover.Dispose();
        }
    }

#if DEBUG
    internal string DebugDescribe()
    {
        var vm = ViewModel;
        var text = new System.Text.StringBuilder();
        text.AppendLine($"account={vm.Account?.Address} availability={vm.Availability} loading={vm.IsLoading} requesting={vm.IsRequestingPermission} loaded={vm.HasLoaded} busyVisible={vm.IsBusyIndicatorVisible}");
        text.AppendLine("bars=" + string.Join(" ", _bars.Select(static pair => $"{pair.Key}:{pair.Value.IsOpen}")));
        text.AppendLine($"loadError='{vm.LoadError}' saveError='{vm.SaveError}'");
        text.AppendLine($"form={vm.IsFormVisible} formGroups={string.Join(",", _formGroups.Select(static g => g.Root.GetVisible()))} outside={_outside?.Root.GetVisible()} externalRow={_externalMessageRow?.GetVisible()} commands={_commands?.GetVisible()}");
        text.AppendLine($"enabled={vm.IsEnabled} switch={_enabledRow?.GetActive()} editable={vm.IsFormEditable} scheduled={vm.IsScheduled} scheduleSwitch={_scheduleSwitch?.GetActive()} details={vm.AreDetailsEnabled}");
        text.AppendLine($"start={vm.StartDate:yyyy-MM-dd} {vm.StartTime} ({_startDate?.Root.GetLabel()} {_startTime?.Time}) end={vm.EndDate:yyyy-MM-dd} {vm.EndTime} ({_endDate?.Root.GetLabel()} {_endTime?.Time})");
        text.AppendLine($"validation='{vm.ScheduleValidationMessage}' tz='{vm.TimeZoneCaption}' clock={vm.TimePickerClockIdentifier}");
        text.AppendLine($"header='{vm.FirstSectionHeader}' internalLabel='{_internalMessage?.Label.GetText()}' internal='{vm.InternalMessage}' internalFormatted={vm.InternalMessageHadFormatting} caution={vm.IsEmptyMessageCautionVisible}");
        text.AppendLine($"supportsExternal={vm.SupportsExternalAudience} separate={vm.SupportsSeparateExternalMessage} audience={vm.ExternalAudienceIndex} combo={_audienceRow?.GetSelected()} externalEnabled={vm.IsExternalMessageEnabled} external='{vm.ExternalMessage}' externalFormatted={vm.ExternalMessageHadFormatting}");
        text.AppendLine($"saving={vm.IsSaving} dirty={vm.IsDirty} canSave={vm.SaveCommand.CanExecute(null)} canDiscard={vm.DiscardCommand.CanExecute(null)} canRetry={vm.RetryCommand.CanExecute(null)} canGrant={vm.GrantPermissionCommand.CanExecute(null)} canOpenWeb={vm.OpenWebSettingsCommand.CanExecute(null)}");
        return text.ToString();
    }

    /// <summary>Changes a field through its widget, as the user does.</summary>
    internal void DebugSet(string field, string value)
    {
        switch (field)
        {
            case "enabled": _enabledRow?.SetActive(value == "on"); break;
            case "scheduled": _scheduleSwitch?.SetActive(value == "on"); break;
            case "internal": _internalMessage?.Text.GetBuffer().SetText(value, -1); break;
            case "external": _externalMessage?.Text.GetBuffer().SetText(value, -1); break;
            case "audience": _audienceRow?.SetSelected(uint.Parse(value, CultureInfo.InvariantCulture)); break;
            case "start": DebugSetMoment(_startDate, _startTime, value); break;
            case "end": DebugSetMoment(_endDate, _endTime, value); break;
            default: throw new ArgumentException($"Unknown field '{field}'.");
        }
    }

    /// <summary>Presses a button of the page: save, discard, retry, grant, web.</summary>
    internal void DebugPress(string button)
    {
        switch (button)
        {
            case "save": Run(ViewModel.SaveCommand); break;
            case "discard": Run(ViewModel.DiscardCommand); break;
            case "retry": Run(ViewModel.RetryCommand); break;
            case "grant": Run(ViewModel.GrantPermissionCommand); break;
            case "web": Run(ViewModel.OpenWebSettingsCommand); break;
            default: throw new ArgumentException($"Unknown button '{button}'.");
        }
    }

    private static void DebugSetMoment(DateField? date, WinoTimePicker? time, string value)
    {
        var moment = DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.None);
        date?.Pick(DateOnly.FromDateTime(moment));
        time?.SetFromUser(moment.TimeOfDay);
    }
#endif
}

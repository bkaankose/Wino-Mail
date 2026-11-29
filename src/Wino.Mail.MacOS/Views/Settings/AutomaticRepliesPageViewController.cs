using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Automatic replies of one account (Manage accounts › account › Mail › Automatic replies, Windows
/// AutomaticRepliesPage): the status bars (permission, expired permission, load and save errors, Gmail, not
/// supported), then the form read from the server: the master switch, the time period, the message for people
/// inside the organization and the audience and message for people outside it, with Discard and Save.
/// Navigation parameter: the account id.
/// </summary>
public sealed class AutomaticRepliesPageViewController(AutomaticRepliesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AutomaticRepliesPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double MessageHeight = 132;

    public string? PageTitle => Translator.AutomaticReplies_Title;
    public string? PageDescription => Translator.AutomaticReplies_Description;
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        Add(LoadingView());
        AddStatusBars();
        BuildForm();
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        await ViewModel.LoadAsync(parameter);
    }

    private NSView LoadingView()
    {
        var vm = ViewModel;
        var spinner = new NSProgressIndicator
        {
            Style = NSProgressIndicatorStyle.Spinning,
            Indeterminate = true,
            ControlSize = NSControlSize.Regular,
            IsDisplayedWhenStopped = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        var text = Bind.Label(vm, nameof(vm.LoadingText), s => s.LoadingText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);
        text.Alignment = NSTextAlignment.Center;
        Bind.Visible(text, vm, nameof(vm.IsLoadingTextVisible), s => s.IsLoadingTextVisible);
        var stack = WinoLayout.VStack(12, spinner, text);
        stack.Alignment = NSLayoutAttribute.CenterX;
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(stack, host, 48, 0, 48, 0);
        Bind.Bind(vm, nameof(vm.IsBusyIndicatorVisible), s => s.IsBusyIndicatorVisible, busy =>
        {
            host.Hidden = !busy;
            if (busy) spinner.StartAnimation(null); else spinner.StopAnimation(null);
            if (busy && vm.IsLoadingTextVisible) Announce(text, vm.LoadingText);
        });
        return host;
    }

    private void AddStatusBars()
    {
        var vm = ViewModel;

        var needsPermission = StatusBar(WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_NeedsPermissionTitle, Translator.AutomaticReplies_NeedsPermissionMessage,
            Translator.Buttons_Continue, vm.GrantPermissionCommand);
        Bind.Visible(needsPermission, vm, nameof(vm.IsNeedsPermissionVisible), s => s.IsNeedsPermissionVisible);

        var permissionExpired = StatusBar(WinoInfoBarSeverity.Warning, Translator.AutomaticReplies_PermissionExpiredTitle, Translator.AutomaticReplies_PermissionExpiredMessage,
            Translator.Buttons_SignIn, vm.GrantPermissionCommand);
        Bind.Visible(permissionExpired, vm, nameof(vm.IsPermissionExpiredVisible), s => s.IsPermissionExpiredVisible);

        var loadError = StatusBar(WinoInfoBarSeverity.Error, Translator.AutomaticReplies_LoadErrorTitle, null, Translator.Buttons_TryAgain, vm.RetryCommand);
        Bind.Bind(vm, nameof(vm.LoadError), s => s.LoadError, message => loadError.Message = message);
        Bind.Visible(loadError, vm, nameof(vm.IsLoadErrorVisible), s => s.IsLoadErrorVisible);

        var saveError = StatusBar(WinoInfoBarSeverity.Error, Translator.AutomaticReplies_SaveErrorTitle, null, null, null);
        Bind.Bind(vm, nameof(vm.SaveError), s => s.SaveError, message => saveError.Message = message);
        Bind.Visible(saveError, vm, nameof(vm.IsSaveErrorVisible), s => s.IsSaveErrorVisible);

        var managedOnWeb = StatusBar(WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_GmailTitle, Translator.AutomaticReplies_GmailMessage,
            Translator.AutomaticReplies_OpenGmailSettings, vm.OpenWebSettingsCommand);
        Bind.Visible(managedOnWeb, vm, nameof(vm.IsManagedOnWebVisible), s => s.IsManagedOnWebVisible);

        var notSupported = StatusBar(WinoInfoBarSeverity.Informational, null, Translator.AutomaticReplies_NotSupported, null, null);
        Bind.Visible(notSupported, vm, nameof(vm.IsNotSupportedVisible), s => s.IsNotSupportedVisible);
    }

    /// <summary>A page banner that is never closable; its action follows the command's CanExecute.</summary>
    private WinoInfoBar StatusBar(WinoInfoBarSeverity severity, string? title, string? message, string? action, System.Windows.Input.ICommand? command)
    {
        var bar = InfoBar(severity, title, message);
        bar.IsClosable = false;
        bar.Hidden = true;
        if (action is not null && command is not null)
        {
            bar.ActionTitle = action;
            var binding = Bindings.Own(new CommandBinding(command, () => null, enabled => bar.IsActionEnabled = enabled, Dispatcher, ReportError));
            EventHandler handler = (_, _) => binding.Execute();
            bar.ActionInvoked += handler;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= handler));
        }
        return Add(bar);
    }

    private void BuildForm()
    {
        var vm = ViewModel;

        // Master switch and the time period.
        var enabledSwitch = Bind.Switch(vm, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v, Translator.AutomaticReplies_EnabledHeader);
        Bind.Enabled(enabledSwitch, vm, nameof(vm.IsFormEditable), s => s.IsFormEditable);
        var enabledCard = Card(Translator.AutomaticReplies_EnabledHeader, Translator.AutomaticReplies_EnabledDescription, WinoIconGlyph.Reply, enabledSwitch);

        var scheduleSwitch = Bind.Switch(vm, nameof(vm.IsScheduled), s => s.IsScheduled, (s, v) => s.IsScheduled = v, Translator.AutomaticReplies_ScheduleHeader);
        var starts = Card(Translator.AutomaticReplies_Starts, null, WinoIconGlyph.None, Row(
            DatePicker(nameof(vm.StartDate), s => s.StartDate, (s, v) => s.StartDate = v, Translator.AutomaticReplies_StartDate),
            Bind.TimePicker(vm, nameof(vm.StartTime), s => s.StartTime, (s, v) => s.StartTime = v, Translator.AutomaticReplies_StartTime)));
        var ends = Card(Translator.AutomaticReplies_Ends, null, WinoIconGlyph.None, Row(
            DatePicker(nameof(vm.EndDate), s => s.EndDate, (s, v) => s.EndDate = v, Translator.AutomaticReplies_EndDate),
            Bind.TimePicker(vm, nameof(vm.EndTime), s => s.EndTime, (s, v) => s.EndTime = v, Translator.AutomaticReplies_EndTime)));

        var timeZone = WinoStyle.Label(vm.TimeZoneCaption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        var validationText = Bind.Label(vm, nameof(vm.ScheduleValidationMessage), s => s.ScheduleValidationMessage, WinoSettingsStyle.CardDescription, WinoStyle.Critical, 0);
        var validation = IconCaption(WinoIconGlyph.AlertCircle, WinoStyle.Critical, validationText);
        Bind.Bind(vm, nameof(vm.ScheduleValidationMessage), s => s.ScheduleValidationMessage, message =>
        {
            validation.Hidden = string.IsNullOrEmpty(message);
            if (!validation.Hidden) Announce(validationText, message);
        });
        var scheduleNotes = WinoLayout.VStack(4, timeZone, validation);
        scheduleNotes.Alignment = NSLayoutAttribute.Leading;
        timeZone.WidthAnchor.ConstraintLessThanOrEqualTo(scheduleNotes.WidthAnchor).Active = true;

        var schedule = Expander(Translator.AutomaticReplies_ScheduleHeader, Translator.AutomaticReplies_ScheduleDescription, WinoIconGlyph.Clock, scheduleSwitch,
            starts, ends, scheduleNotes);

        void UpdateSchedule()
        {
            schedule.IsEnabled = vm.AreDetailsEnabled;
            var rowsEnabled = vm.AreDetailsEnabled && vm.IsScheduled;
            starts.IsEnabled = rowsEnabled;
            ends.IsEnabled = rowsEnabled;
        }
        Bind.Bind(vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled, _ => UpdateSchedule());
        Bind.Bind(vm, nameof(vm.IsScheduled), s => s.IsScheduled, scheduled =>
        {
            if (schedule.IsExpanded != scheduled) schedule.IsExpanded = scheduled;
            UpdateSchedule();
        });

        var statusGroup = Group(null, enabledCard, schedule);

        // First message.
        var internalEditor = new MessageEditor(Translator.AutomaticReplies_MessagePlaceholder);
        BindMessage(internalEditor, nameof(vm.InternalMessage), s => s.InternalMessage, (s, v) => s.InternalMessage = v);
        Bind.Bind(vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled, enabled => internalEditor.IsEnabled = enabled);
        var internalFormatting = WinoStyle.Label(Translator.AutomaticReplies_FormattingCaption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        Bind.Visible(internalFormatting, vm, nameof(vm.InternalMessageHadFormatting), s => s.InternalMessageHadFormatting);
        var emptyCautionText = WinoStyle.Label(Translator.AutomaticReplies_EmptyMessageCaution, WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText, 0);
        var emptyCaution = IconCaption(WinoIconGlyph.Warning, WinoStyle.Caution, emptyCautionText);
        Bind.Visible(emptyCaution, vm, nameof(vm.IsEmptyMessageCautionVisible), s => s.IsEmptyMessageCautionVisible);
        var internalCard = MessageCard(vm.InternalMessageLabel, internalEditor, internalFormatting, emptyCaution);
        Bind.Bind(vm, nameof(vm.InternalMessageLabel), s => s.InternalMessageLabel, label =>
        {
            internalCard.Header = label;
            internalEditor.Label = label;
        });

        var internalGroup = Group(vm.FirstSectionHeader, internalCard);
        Bind.Bind(vm, nameof(vm.FirstSectionHeader), s => s.FirstSectionHeader, header => internalGroup.Title = header);

        // Second message.
        var audience = Bind.PopUp(vm,
            new string[] { Translator.AutomaticReplies_AudienceNone, Translator.AutomaticReplies_AudienceContactsOnly, Translator.AutomaticReplies_AudienceAll },
            nameof(vm.ExternalAudienceIndex), s => s.ExternalAudienceIndex, (s, v) => s.ExternalAudienceIndex = v);
        WinoAccessibility.Label(audience, Translator.AutomaticReplies_AudienceHeader);
        var audienceCard = Card(Translator.AutomaticReplies_AudienceHeader, null, WinoIconGlyph.None, audience);
        Bind.Enabled(audienceCard, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);

        var externalEditor = new MessageEditor(Translator.AutomaticReplies_MessagePlaceholder) { Label = Translator.AutomaticReplies_ExternalMessageLabel };
        BindMessage(externalEditor, nameof(vm.ExternalMessage), s => s.ExternalMessage, (s, v) => s.ExternalMessage = v);
        Bind.Bind(vm, nameof(vm.IsExternalMessageEnabled), s => s.IsExternalMessageEnabled, enabled => externalEditor.IsEnabled = enabled);
        var externalFormatting = WinoStyle.Label(Translator.AutomaticReplies_FormattingCaption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        Bind.Visible(externalFormatting, vm, nameof(vm.ExternalMessageHadFormatting), s => s.ExternalMessageHadFormatting);
        var externalCard = MessageCard(Translator.AutomaticReplies_ExternalMessageLabel, externalEditor, externalFormatting);
        Bind.Visible(externalCard, vm, nameof(vm.SupportsSeparateExternalMessage), s => s.SupportsSeparateExternalMessage);

        var externalGroup = Group(Translator.AutomaticReplies_OutsideHeader, audienceCard, externalCard);

        // Footer.
        var savingSpinner = new NSProgressIndicator
        {
            Style = NSProgressIndicatorStyle.Spinning,
            Indeterminate = true,
            ControlSize = NSControlSize.Small,
            IsDisplayedWhenStopped = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(savingSpinner, Translator.AutomaticReplies_Saving);
        Bind.Bind(vm, nameof(vm.IsSaving), s => s.IsSaving, saving =>
        {
            if (saving)
            {
                savingSpinner.StartAnimation(null);
                Announce(savingSpinner, Translator.AutomaticReplies_Saving);
            }
            else savingSpinner.StopAnimation(null);
        });
        var discard = Bind.Button(Translator.Buttons_Discard, vm.DiscardCommand);
        var save = Bind.Button(Translator.Buttons_Save, vm.SaveCommand, primary: true, icon: WinoIconGlyph.Save);
        var footer = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), savingSpinner, discard, save);
        footer.Alignment = NSLayoutAttribute.CenterY;
        footer.EdgeInsets = new NSEdgeInsets(8, 0, 0, 0);

        Add(statusGroup);
        Add(internalGroup);
        Add(externalGroup);
        Add(footer);
        void UpdateFormVisibility()
        {
            var visible = vm.IsFormVisible;
            statusGroup.Hidden = !visible;
            internalGroup.Hidden = !visible;
            externalGroup.Hidden = !visible || !vm.SupportsExternalAudience;
            footer.Hidden = !visible;
        }
        Bind.Bind(vm, nameof(vm.SupportsExternalAudience), s => s.SupportsExternalAudience, _ => UpdateFormVisibility());
        Bind.Bind(vm, nameof(vm.IsFormVisible), s => s.IsFormVisible, visible =>
        {
            UpdateFormVisibility();
            if (visible) FocusMasterSwitch(enabledSwitch);
        });
    }

    /// <summary>After a load the focus starts on the master switch, as on Windows.</summary>
    private void FocusMasterSwitch(WinoLabeledSwitch control)
        => BeginInvokeOnMainThread(() =>
        {
            if (View.Window is { } window && window.FirstResponder is not NSText) window.MakeFirstResponder(control.Switch);
        });

    /// <summary>A date-only picker over a nullable date property; an empty value shows today until the period is set.</summary>
    private NSDatePicker DatePicker(string property, Func<AutomaticRepliesPageViewModel, DateTimeOffset?> read, Action<AutomaticRepliesPageViewModel, DateTimeOffset?> write, string accessibilityLabel)
    {
        var picker = new NSDatePicker
        {
            DatePickerStyle = NSDatePickerStyle.TextFieldAndStepper,
            DatePickerElements = NSDatePickerElementFlags.YearMonthDateDay,
            Bezeled = true,
            DrawsBackground = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        picker.WidthAnchor.ConstraintGreaterThanOrEqualTo(120).Active = true;
        WinoAccessibility.Label(picker, accessibilityLabel);
        var binding = Bindings.Own(new PropertyBinding<AutomaticRepliesPageViewModel, DateTimeOffset?>(ViewModel, property, read, value =>
        {
            var date = value?.Date ?? DateTime.Today;
            picker.DateValue = (NSDate)DateTime.SpecifyKind(date.Date.AddHours(12), DateTimeKind.Local).ToUniversalTime();
        }, Dispatcher, ReportError, write));
        Bind.OnActivated(picker, () =>
        {
            var local = ((DateTime)picker.DateValue).ToLocalTime().Date;
            binding.UpdateSource(new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local)));
            binding.Refresh();
        });
        return picker;
    }

    private void BindMessage(MessageEditor editor, string property, Func<AutomaticRepliesPageViewModel, string> read, Action<AutomaticRepliesPageViewModel, string> write)
    {
        var binding = Bindings.Own(new PropertyBinding<AutomaticRepliesPageViewModel, string>(ViewModel, property, read,
            value => editor.Text = value ?? string.Empty, Dispatcher, ReportError, write));
        EventHandler changed = (_, _) =>
        {
            try { binding.UpdateSource(editor.Text); }
            catch (Exception exception) { ReportError(exception); }
        };
        editor.TextChanged += changed;
        Bindings.Own(new ActionDisposable(() => editor.TextChanged -= changed));
    }

    /// <summary>Windows SettingsCard with ContentAlignment="Vertical": the label as header, the editor and its captions below it.</summary>
    private WinoSettingsCard MessageCard(string header, MessageEditor editor, params NSView[] captions)
    {
        var content = WinoLayout.VStack(WinoStyle.Space2, [editor, .. captions]);
        content.Alignment = NSLayoutAttribute.Leading;
        editor.WidthAnchor.ConstraintEqualTo(content.WidthAnchor).Active = true;
        foreach (var caption in captions) caption.WidthAnchor.ConstraintLessThanOrEqualTo(content.WidthAnchor).Active = true;
        var card = Card(header, null);
        card.BottomContent = content;
        return card;
    }

    private static NSStackView IconCaption(WinoIconGlyph glyph, NSColor tint, NSTextField text)
    {
        var icon = new WinoIconView(glyph, 14, tint) { Colorful = false };
        WinoLayout.Size(icon, 14, 14);
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var row = WinoLayout.HStack(WinoStyle.Space2, icon, text);
        row.Alignment = NSLayoutAttribute.FirstBaseline;
        return row;
    }

    private void Announce(NSView view, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        NSAccessibility.PostNotification(View.Window ?? (NSObject)view, new NSString("AXAnnouncementRequested"),
            NSDictionary.FromObjectAndKey(new NSString(message), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    }

    /// <summary>
    /// A plain-text, multi-line, spell-checked box (Windows TextBox with AcceptsReturn) inside a bezeled scroll view,
    /// with the example text drawn while it is empty.
    /// </summary>
    private sealed class MessageEditor : NSView
    {
        private readonly NSTextView _text;
        private readonly NSTextField _placeholder;
        private bool _isEnabled = true;

        public MessageEditor(string placeholder)
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            _text = new NSTextView
            {
                Font = WinoStyle.Body,
                TextColor = WinoStyle.PrimaryText,
                RichText = false,
                AllowsUndo = true,
                ContinuousSpellCheckingEnabled = true,
                DrawsBackground = false,
                TextContainerInset = new CGSize(4, 6),
                MinSize = new CGSize(0, MessageHeight),
                MaxSize = new CGSize(nfloat.MaxValue, nfloat.MaxValue),
                VerticallyResizable = true,
                HorizontallyResizable = false,
                AutoresizingMask = NSViewResizingMask.WidthSizable
            };
            _text.TextContainer!.WidthTracksTextView = true;
            _text.TextDidChange += (_, _) =>
            {
                UpdatePlaceholder();
                TextChanged?.Invoke(this, EventArgs.Empty);
            };

            var scroll = new NSScrollView
            {
                DocumentView = _text,
                HasVerticalScroller = true,
                AutohidesScrollers = true,
                BorderType = NSBorderType.BezelBorder,
                DrawsBackground = true,
                BackgroundColor = NSColor.TextBackground,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            WinoLayout.Fill(scroll, this);
            HeightAnchor.ConstraintEqualTo((nfloat)MessageHeight).Active = true;

            _placeholder = WinoStyle.Label(placeholder, WinoStyle.Body, WinoStyle.TertiaryText);
            _placeholder.AccessibilityElement = false;
            AddSubview(_placeholder);
            NSLayoutConstraint.ActivateConstraints(
            [
                _placeholder.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 10),
                _placeholder.TopAnchor.ConstraintEqualTo(TopAnchor, 7),
                _placeholder.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor, -10)
            ]);
            _text.AccessibilityPlaceholderValue = placeholder;
        }

        public event EventHandler? TextChanged;

        public string Text
        {
            get => _text.Value ?? string.Empty;
            set
            {
                if ((_text.Value ?? string.Empty) == value) return;
                _text.Value = value;
                UpdatePlaceholder();
            }
        }

        public string? Label
        {
            get => _text.AccessibilityLabel;
            set => WinoAccessibility.Label(_text, value ?? string.Empty);
        }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                _isEnabled = value;
                _text.Editable = value;
                _text.Selectable = true;
                _text.TextColor = value ? WinoStyle.PrimaryText : WinoStyle.SecondaryText;
                if (!value && Window is { } window && window.FirstResponder == _text) window.MakeFirstResponder(null);
            }
        }

        private void UpdatePlaceholder() => _placeholder.Hidden = (_text.Value ?? string.Empty).Length > 0;
    }
}

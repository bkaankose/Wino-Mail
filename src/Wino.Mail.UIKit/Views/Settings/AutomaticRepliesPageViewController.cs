using System.Windows.Input;
using CoreGraphics;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Automatic replies of one account (Manage accounts › account › Mail › Automatic replies; Windows AutomaticRepliesPage,
/// Mac AutomaticRepliesPageViewController): the status bars (permission, expired permission, load and save errors, Gmail,
/// not supported), then the form read from the server. The period is two switch rows and the Starts and Ends rows with
/// compact date and time pickers, shown while the period is on (nothing expands in place). Each message is a text box on
/// its own surface in its section. Save sits in the navigation bar (a spinner while saving) and Discard is an action row.
/// Navigation parameter: the account id.
/// </summary>
public sealed class AutomaticRepliesPageViewController(AutomaticRepliesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AutomaticRepliesPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double MessageHeight = 132;

    private readonly List<MessageEditor> _editors = [];
    private UIBarButtonItem? _saveItem;
    private UIBarButtonItem? _savingItem;
    private NSObject? _keyboardFrameObserver;
    private NSObject? _keyboardHideObserver;

    public string? PageTitle => Translator.AutomaticReplies_Title;
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        Add(LoadingView());
        AddStatusBars();
        BuildForm();
        ObserveKeyboard();
    }

    protected override async Task InitializeAsync(NavigationMode mode, object? parameter)
    {
        await base.InitializeAsync(mode, parameter);
        await ViewModel.LoadAsync(parameter);
    }

    private UIView LoadingView()
    {
        var vm = ViewModel;
        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium) { HidesWhenStopped = true, TranslatesAutoresizingMaskIntoConstraints = false };
        var text = Bind.Label(vm, nameof(vm.LoadingText), s => s.LoadingText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        text.TextAlignment = UITextAlignment.Center;
        Bind.Visible(text, vm, nameof(vm.IsLoadingTextVisible), s => s.IsLoadingTextVisible);
        var stack = WinoLayout.VStack(12, spinner, text);
        stack.Alignment = UIStackViewAlignment.Center;
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(stack, host, 48, 0, 48, 0);
        Bind.Bind(vm, nameof(vm.IsBusyIndicatorVisible), s => s.IsBusyIndicatorVisible, busy =>
        {
            host.Hidden = !busy;
            if (busy) spinner.StartAnimating(); else spinner.StopAnimating();
            if (busy && vm.IsLoadingTextVisible) Announce(vm.LoadingText);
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
        Bind.Bind(vm, nameof(vm.SaveError), s => s.SaveError, message =>
        {
            saveError.Message = message;
            if (!string.IsNullOrEmpty(message)) Announce(message);
        });
        Bind.Visible(saveError, vm, nameof(vm.IsSaveErrorVisible), s => s.IsSaveErrorVisible);

        var managedOnWeb = StatusBar(WinoInfoBarSeverity.Informational, Translator.AutomaticReplies_GmailTitle, Translator.AutomaticReplies_GmailMessage,
            Translator.AutomaticReplies_OpenGmailSettings, vm.OpenWebSettingsCommand);
        Bind.Visible(managedOnWeb, vm, nameof(vm.IsManagedOnWebVisible), s => s.IsManagedOnWebVisible);

        var notSupported = StatusBar(WinoInfoBarSeverity.Informational, null, Translator.AutomaticReplies_NotSupported, null, null);
        Bind.Visible(notSupported, vm, nameof(vm.IsNotSupportedVisible), s => s.IsNotSupportedVisible);
    }

    /// <summary>A page banner that is never closable; its action follows the command's CanExecute.</summary>
    private WinoInfoBar StatusBar(WinoInfoBarSeverity severity, string? title, string? message, string? action, ICommand? command)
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
        var enabledCard = Card(Translator.AutomaticReplies_EnabledHeader, Translator.AutomaticReplies_EnabledDescription, WinoIconGlyph.None,
            Bind.Switch(vm, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v, Translator.AutomaticReplies_EnabledHeader));
        Bind.Enabled(enabledCard, vm, nameof(vm.IsFormEditable), s => s.IsFormEditable);

        var scheduleCard = Card(Translator.AutomaticReplies_ScheduleHeader, Translator.AutomaticReplies_ScheduleDescription, WinoIconGlyph.None,
            Bind.Switch(vm, nameof(vm.IsScheduled), s => s.IsScheduled, (s, v) => s.IsScheduled = v, Translator.AutomaticReplies_ScheduleHeader));
        Bind.Enabled(scheduleCard, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);

        var starts = Card(Translator.AutomaticReplies_Starts, null, WinoIconGlyph.None,
            MomentPicker(nameof(vm.StartDate), nameof(vm.StartTime), s => s.StartDate, s => s.StartTime, (s, date, time) => { s.StartDate = date; s.StartTime = time; },
                Translator.AutomaticReplies_Starts));
        var ends = Card(Translator.AutomaticReplies_Ends, null, WinoIconGlyph.None,
            MomentPicker(nameof(vm.EndDate), nameof(vm.EndTime), s => s.EndDate, s => s.EndTime, (s, date, time) => { s.EndDate = date; s.EndTime = time; },
                Translator.AutomaticReplies_Ends));

        var timeZone = Note(WinoStyle.Label(vm.TimeZoneCaption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0));
        var validationText = Bind.Label(vm, nameof(vm.ScheduleValidationMessage), s => s.ScheduleValidationMessage, WinoSettingsStyle.CardDescription, WinoStyle.Critical, 0);
        var validation = Note(IconCaption(WinoIconGlyph.AlertCircle, WinoStyle.Critical, validationText));

        void UpdateSchedule()
        {
            var scheduled = vm.IsScheduled;
            starts.Hidden = !scheduled;
            ends.Hidden = !scheduled;
            timeZone.Hidden = !scheduled;
            var rowsEnabled = vm.AreDetailsEnabled && scheduled;
            starts.IsEnabled = rowsEnabled;
            ends.IsEnabled = rowsEnabled;
        }
        Bind.Bind(vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled, _ => UpdateSchedule());
        Bind.Bind(vm, nameof(vm.IsScheduled), s => s.IsScheduled, _ => UpdateSchedule());
        Bind.Bind(vm, nameof(vm.ScheduleValidationMessage), s => s.ScheduleValidationMessage, message =>
        {
            validation.Hidden = string.IsNullOrEmpty(message);
            if (!validation.Hidden) Announce(message);
        });

        var statusGroup = Group(null, enabledCard, scheduleCard, starts, ends, timeZone, validation);

        // First message.
        var internalEditor = new MessageEditor(Translator.AutomaticReplies_MessagePlaceholder);
        BindMessage(internalEditor, nameof(vm.InternalMessage), s => s.InternalMessage, (s, v) => s.InternalMessage = v);
        Bind.Bind(vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled, enabled => internalEditor.IsEnabled = enabled);
        Bind.Bind(vm, nameof(vm.InternalMessageLabel), s => s.InternalMessageLabel, label => internalEditor.Label = label);
        var internalFormatting = Note(WinoStyle.Label(Translator.AutomaticReplies_FormattingCaption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0));
        Bind.Visible(internalFormatting, vm, nameof(vm.InternalMessageHadFormatting), s => s.InternalMessageHadFormatting);
        var emptyCaution = Note(IconCaption(WinoIconGlyph.Warning, WinoStyle.Caution,
            WinoStyle.Label(Translator.AutomaticReplies_EmptyMessageCaution, WinoSettingsStyle.CardDescription, WinoStyle.PrimaryText, 0)));
        Bind.Visible(emptyCaution, vm, nameof(vm.IsEmptyMessageCautionVisible), s => s.IsEmptyMessageCautionVisible);

        var internalGroup = Group(vm.FirstSectionHeader, MessageSurface(internalEditor), internalFormatting, emptyCaution);
        Bind.Bind(vm, nameof(vm.FirstSectionHeader), s => s.FirstSectionHeader, header => internalGroup.Title = header);

        // Second message: the audience is a value row whose page is the option list.
        var audience = Bind.PopUp(vm,
            new string[] { Translator.AutomaticReplies_AudienceNone, Translator.AutomaticReplies_AudienceContactsOnly, Translator.AutomaticReplies_AudienceAll },
            nameof(vm.ExternalAudienceIndex), s => s.ExternalAudienceIndex, (s, v) => s.ExternalAudienceIndex = v);
        WinoAccessibility.Label(audience, Translator.AutomaticReplies_AudienceHeader);
        var audienceCard = Card(Translator.AutomaticReplies_AudienceHeader, null, WinoIconGlyph.None, audience);
        Bind.Enabled(audienceCard, vm, nameof(vm.AreDetailsEnabled), s => s.AreDetailsEnabled);

        var externalEditor = new MessageEditor(Translator.AutomaticReplies_MessagePlaceholder) { Label = Translator.AutomaticReplies_ExternalMessageLabel };
        BindMessage(externalEditor, nameof(vm.ExternalMessage), s => s.ExternalMessage, (s, v) => s.ExternalMessage = v);
        Bind.Bind(vm, nameof(vm.IsExternalMessageEnabled), s => s.IsExternalMessageEnabled, enabled => externalEditor.IsEnabled = enabled);
        var externalSurface = MessageSurface(externalEditor);
        Bind.Visible(externalSurface, vm, nameof(vm.SupportsSeparateExternalMessage), s => s.SupportsSeparateExternalMessage);
        var externalFormatting = Note(WinoStyle.Label(Translator.AutomaticReplies_FormattingCaption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0));
        Bind.Bind(vm, nameof(vm.ExternalMessageHadFormatting), s => s.ExternalMessageHadFormatting, _ => UpdateExternalFormatting());
        Bind.Bind(vm, nameof(vm.SupportsSeparateExternalMessage), s => s.SupportsSeparateExternalMessage, _ => UpdateExternalFormatting());
        void UpdateExternalFormatting() => externalFormatting.Hidden = !(vm.ExternalMessageHadFormatting && vm.SupportsSeparateExternalMessage);

        var externalGroup = Group(Translator.AutomaticReplies_OutsideHeader, audienceCard, externalSurface, externalFormatting);

        // Discard is an action row (like Reset); Save is the navigation bar's trailing button.
        var discardGroup = Group(null, ActionRow(Bind.Button(Translator.Buttons_Discard, vm.DiscardCommand)));
        BuildSaveItem();

        Add(statusGroup);
        Add(internalGroup);
        Add(externalGroup);
        Add(discardGroup);

        void UpdateFormVisibility()
        {
            var visible = vm.IsFormVisible;
            statusGroup.Hidden = !visible;
            internalGroup.Hidden = !visible;
            externalGroup.Hidden = !visible || !vm.SupportsExternalAudience;
            discardGroup.Hidden = !visible;
            NavigationItem.RightBarButtonItem = !visible ? null : vm.IsSaving ? _savingItem : _saveItem;
        }
        Bind.Bind(vm, nameof(vm.SupportsExternalAudience), s => s.SupportsExternalAudience, _ => UpdateFormVisibility());
        Bind.Bind(vm, nameof(vm.IsSaving), s => s.IsSaving, saving =>
        {
            UpdateFormVisibility();
            if (saving)
            {
                View.Window?.EndEditing(true);
                Announce(Translator.AutomaticReplies_Saving);
            }
        });
        Bind.Bind(vm, nameof(vm.IsFormVisible), s => s.IsFormVisible, visible =>
        {
            UpdateFormVisibility();
            if (visible) UIAccessibility.PostNotification(UIAccessibilityPostNotification.LayoutChanged, enabledCard);
        });
    }

    private void BuildSaveItem()
    {
        var vm = ViewModel;
        CommandBinding? binding = null;
        var save = new UIBarButtonItem(Translator.Buttons_Save, UIBarButtonItemStyle.Done, (_, _) =>
        {
            View.Window?.EndEditing(true);
            binding?.Execute();
        });
        binding = Bindings.Own(new CommandBinding(vm.SaveCommand, () => null, enabled => save.Enabled = enabled, Dispatcher, ReportError));
        _saveItem = save;

        var spinner = new UIActivityIndicatorView(UIActivityIndicatorViewStyle.Medium);
        spinner.StartAnimating();
        _savingItem = new UIBarButtonItem(spinner) { AccessibilityLabel = Translator.AutomaticReplies_Saving };
    }

    /// <summary>
    /// One compact date-and-time picker over the ViewModel's date and time-of-day pair (Windows has a DatePicker and a
    /// TimePicker); an empty date shows the current day until the period is set.
    /// </summary>
    private UIDatePicker MomentPicker(string dateProperty, string timeProperty,
        Func<AutomaticRepliesPageViewModel, DateTimeOffset?> readDate, Func<AutomaticRepliesPageViewModel, TimeSpan> readTime,
        Action<AutomaticRepliesPageViewModel, DateTimeOffset, TimeSpan> write, string accessibilityLabel)
    {
        var vm = ViewModel;
        var picker = new UIDatePicker
        {
            Mode = UIDatePickerMode.DateAndTime,
            PreferredDatePickerStyle = UIDatePickerStyle.Compact,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(picker, accessibilityLabel);
        var applying = false;
        void Apply()
        {
            applying = true;
            try
            {
                var date = readDate(vm)?.Date ?? DateTime.Today;
                picker.Date = (NSDate)DateTime.SpecifyKind(date.Date + readTime(vm), DateTimeKind.Local).ToUniversalTime();
                WinoSettingsCard.NotifyValueChanged(picker);
            }
            finally { applying = false; }
        }
        Bind.Bind(vm, dateProperty, readDate, _ => Apply());
        Bind.Bind(vm, timeProperty, readTime, _ => Apply());
        Bind.OnActivated(picker, () =>
        {
            if (applying) return;
            var local = ((DateTime)picker.Date).ToLocalTime();
            write(vm, new DateTimeOffset(DateTime.SpecifyKind(local.Date, DateTimeKind.Local)), new TimeSpan(local.Hour, local.Minute, 0));
        }, UIControlEvent.ValueChanged);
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
        EventHandler began = (_, _) => RevealEditor(editor);
        editor.TextChanged += changed;
        editor.EditingBegan += began;
        _editors.Add(editor);
        Bindings.Own(new ActionDisposable(() =>
        {
            editor.TextChanged -= changed;
            editor.EditingBegan -= began;
        }));
    }

    /// <summary>The message box on its own inset-grouped surface, like a settings row group.</summary>
    private static UIView MessageSurface(MessageEditor editor)
    {
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.GroupFill,
            Stroke = WinoSettingsStyle.GroupStroke,
            CornerRadius = WinoSettingsStyle.CardRadius,
            ClipsToBounds = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Fill(editor, surface, 6, 10, 6, 10);
        return surface;
    }

    /// <summary>A secondary line under a section's rows, aligned with the row text.</summary>
    private static UIView Note(UIView content)
    {
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(content, host, 0, WinoSettingsStyle.CardPadding, 0, WinoSettingsStyle.CardPadding);
        return host;
    }

    private static UIStackView IconCaption(WinoIconGlyph glyph, UIColor tint, UILabel text)
    {
        var icon = new WinoIconView(glyph, 14, tint) { Colorful = false };
        WinoLayout.Size(icon, 14, 14);
        text.SetContentCompressionResistancePriority(250, UILayoutConstraintAxis.Horizontal);
        var row = WinoLayout.HStack(WinoStyle.Space2, icon, text);
        row.Alignment = UIStackViewAlignment.FirstBaseline;
        return row;
    }

    private static void Announce(string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new NSString(message));
    }

    // The settings scroll view does not move for the keyboard, so the message boxes would sit under it.
    private void ObserveKeyboard()
    {
        _keyboardFrameObserver = UIKeyboard.Notifications.ObserveWillChangeFrame((_, args) => ApplyKeyboard(args.FrameEnd));
        _keyboardHideObserver = UIKeyboard.Notifications.ObserveWillHide((_, _) => ApplyKeyboard(CGRect.Empty));
        Bindings.Own(new ActionDisposable(() =>
        {
            _keyboardFrameObserver?.Dispose();
            _keyboardHideObserver?.Dispose();
            _keyboardFrameObserver = null;
            _keyboardHideObserver = null;
        }));
    }

    private void ApplyKeyboard(CGRect screenFrame)
    {
        if (!IsViewLoaded || View.Window is null) return;
        nfloat inset = 0;
        if (!screenFrame.IsEmpty)
        {
            var frame = View.ConvertRectFromView(screenFrame, null);
            inset = (nfloat)Math.Max(0, View.Bounds.GetMaxY() - frame.GetMinY() - View.SafeAreaInsets.Bottom);
        }
        var scroll = ScrollView;
        scroll.ContentInset = new UIEdgeInsets(scroll.ContentInset.Top, 0, inset, 0);
        scroll.VerticalScrollIndicatorInsets = new UIEdgeInsets(scroll.VerticalScrollIndicatorInsets.Top, 0, inset, 0);
        if (inset > 0 && _editors.FirstOrDefault(editor => editor.IsEditing) is { } active) RevealEditor(active);
    }

    private void RevealEditor(UIView editor)
    {
        if (!IsViewLoaded || editor.Superview is null) return;
        var rect = ScrollView.ConvertRectFromView(editor.Bounds, editor);
        ScrollView.ScrollRectToVisible(rect.Inset(0, -12), true);
    }

    /// <summary>A plain-text, multi-line box (Windows TextBox with AcceptsReturn) with the example text while it is empty.</summary>
    private sealed class MessageEditor : UIView
    {
        private readonly UITextView _text;
        private readonly UILabel _placeholder;
        private bool _isEnabled = true;

        public MessageEditor(string placeholder)
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            _text = new UITextView
            {
                Font = WinoStyle.Body,
                AdjustsFontForContentSizeCategory = true,
                TextColor = WinoStyle.PrimaryText,
                BackgroundColor = UIColor.Clear,
                AutocapitalizationType = UITextAutocapitalizationType.Sentences,
                SpellCheckingType = UITextSpellCheckingType.Yes,
                TextContainerInset = new UIEdgeInsets(8, 2, 8, 2),
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            _text.Changed += (_, _) =>
            {
                UpdatePlaceholder();
                TextChanged?.Invoke(this, EventArgs.Empty);
            };
            _text.Started += (_, _) => EditingBegan?.Invoke(this, EventArgs.Empty);
            WinoLayout.Fill(_text, this);
            HeightAnchor.ConstraintEqualTo((nfloat)MessageHeight).Active = true;

            _placeholder = WinoStyle.Label(placeholder, WinoStyle.Body, WinoStyle.TertiaryText, 0);
            _placeholder.IsAccessibilityElement = false;
            AddSubview(_placeholder);
            NSLayoutConstraint.ActivateConstraints(
            [
                _placeholder.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 7),
                _placeholder.TopAnchor.ConstraintEqualTo(TopAnchor, 8),
                _placeholder.TrailingAnchor.ConstraintLessThanOrEqualTo(TrailingAnchor, -7)
            ]);
            _text.AccessibilityHint = placeholder;
        }

        public event EventHandler? TextChanged;
        public event EventHandler? EditingBegan;

        public bool IsEditing => _text.IsFirstResponder;

        public string Text
        {
            get => _text.Text ?? string.Empty;
            set
            {
                if ((_text.Text ?? string.Empty) == value) return;
                _text.Text = value;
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
                _text.TextColor = value ? WinoStyle.PrimaryText : WinoStyle.SecondaryText;
                if (!value && _text.IsFirstResponder) _text.ResignFirstResponder();
            }
        }

        private void UpdatePlaceholder() => _placeholder.Hidden = (_text.Text ?? string.Empty).Length > 0;
    }
}

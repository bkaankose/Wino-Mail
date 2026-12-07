using System.Globalization;
using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › General › MCP / CLI (Windows AgentServerSettingsPage): the server switch with its status, the start
/// error, what agents can do, how to connect one and the recent tool calls.
/// </summary>
public sealed class AgentServerSettingsPageViewController(AgentServerSettingsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AgentServerSettingsPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly NSStackView _activity = WinoLayout.VStack(6);
    private readonly List<WinoSettingsExpander> _enabledSections = [];
    private WinoSettingsCard? _sending;

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var status = Bind.Label(vm, nameof(vm.StatusText), s => s.StatusText, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);
        status.Identifier = "AgentServerStatusText";
        var toggle = Bind.Switch(vm, nameof(vm.IsEnabled), s => s.IsEnabled, (s, v) => s.IsEnabled = v, Translator.AgentServerSettings_EnableHeader);
        toggle.Switch.Identifier = "AgentServerEnableToggle";
        var enable = Card(Translator.AgentServerSettings_EnableHeader, Translator.AgentServerSettings_EnableDescription, WinoIconGlyph.Link, Row(status, toggle));
        enable.AccessibilityIdentifier = "AgentServerEnableCard";
        AddGroup(null, enable);

        var error = InfoBar(WinoInfoBarSeverity.Error, null, null);
        error.AccessibilityIdentifier = "AgentServerErrorInfoBar";
        Bind.Bind(vm, nameof(vm.ErrorText), s => s.ErrorText, text => error.Message = text);
        Bind.Visible(error, vm, nameof(vm.HasError), s => s.HasError);
        Add(error);

        Add(BuildAccess());
        Add(BuildConnection());
        Add(BuildActivity());

        Bind.Bind(vm, nameof(vm.IsEnabled), s => s.IsEnabled, _ => ApplyEnabled());
        Bind.Bind(vm, nameof(vm.CanAllowSending), s => s.CanAllowSending, _ => ApplyEnabled());
    }

    private WinoSettingsExpander BuildAccess()
    {
        var vm = ViewModel;
        var expander = Section(Translator.AgentServerSettings_AccessHeader, Translator.AgentServerSettings_AccessDescription, WinoIconGlyph.Shield, "AgentServerAccessExpander");

        var readOnly = Radio(Translator.AgentServerSettings_AccessReadOnly, "AgentServerAccessReadOnly", 0);
        var organize = Radio(Translator.AgentServerSettings_AccessOrganize, "AgentServerAccessOrganize", 1);
        Bind.Bind(vm, nameof(vm.AccessIndex), s => s.AccessIndex, index =>
        {
            readOnly.State = index == 0 ? NSCellStateValue.On : NSCellStateValue.Off;
            organize.State = index == 1 ? NSCellStateValue.On : NSCellStateValue.Off;
        });
        expander.Add(RadioRow(Translator.AgentServerSettings_AccessReadOnly, readOnly, 0));
        expander.Add(RadioRow(Translator.AgentServerSettings_AccessOrganize, organize, 1));

        var sendingSwitch = Bind.Switch(vm, nameof(vm.IsSendingAllowed), s => s.IsSendingAllowed, (s, v) => s.IsSendingAllowed = v, Translator.AgentServerSettings_SendingHeader);
        sendingSwitch.Switch.Identifier = "AgentServerSendingToggle";
        _sending = Card(Translator.AgentServerSettings_SendingHeader, Translator.AgentServerSettings_SendingDescription, WinoIconGlyph.Send, sendingSwitch);
        _sending.AccessibilityIdentifier = "AgentServerSendingCard";
        expander.Add(_sending);
        return expander;
    }

    private WinoSettingsExpander BuildConnection()
    {
        var vm = ViewModel;
        var expander = Section(Translator.AgentServerSettings_ConnectionHeader, Translator.AgentServerSettings_ConnectionDescription, WinoIconGlyph.Key, "AgentServerConnectionExpander");

        var address = Bind.Label(vm, nameof(vm.Address), s => s.Address, WinoStyle.Body, WinoStyle.PrimaryText);
        address.Selectable = true;
        address.Identifier = "AgentServerAddressText";
        WinoAccessibility.Label(address, Translator.AgentServerSettings_Address);
        expander.Add(Card(Translator.AgentServerSettings_Address, null, WinoIconGlyph.None, address));

        expander.Add(Card(Translator.AgentServerSettings_PortHeader, Translator.AgentServerSettings_PortDescription, WinoIconGlyph.None, PortField()));

        var copyClaude = Bind.Button(Translator.AgentServerSettings_CopyClaudeCode, vm.CopyClaudeCodeCommandCommand, primary: true);
        copyClaude.Identifier = "AgentServerCopyClaudeCodeButton";
        var copyJson = Bind.Button(Translator.AgentServerSettings_CopyJson, vm.CopyJsonConfigurationCommand);
        copyJson.Identifier = "AgentServerCopyJsonButton";
        var copyToken = Bind.Button(Translator.AgentServerSettings_CopyToken, vm.CopyTokenCommand);
        copyToken.Identifier = "AgentServerCopyTokenButton";
        var buttons = Row(copyClaude, copyJson, copyToken, WinoLayout.Spacer());
        expander.Add(buttons);

        var regenerate = Bind.Button(Translator.AgentServerSettings_RegenerateToken, vm.RegenerateTokenCommand);
        regenerate.Identifier = "AgentServerRegenerateTokenButton";
        expander.Add(Card(Translator.AgentServerSettings_RegenerateToken, Translator.AgentServerSettings_RegenerateTokenDescription, WinoIconGlyph.None, regenerate));
        return expander;
    }

    private WinoSettingsExpander BuildActivity()
    {
        var vm = ViewModel;
        var expander = Section(Translator.AgentServerSettings_ActivityHeader, null, WinoIconGlyph.History, "AgentServerActivityExpander");
        expander.IsExpanded = false;

        var empty = WinoStyle.Label(Translator.AgentServerSettings_ActivityEmpty, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        empty.Identifier = "AgentServerActivityEmptyText";
        Bind.Visible(empty, vm, nameof(vm.HasNoActivity), s => s.HasNoActivity);

        _activity.Alignment = NSLayoutAttribute.Leading;
        _activity.AccessibilityIdentifier = "AgentServerActivityList";
        WinoAccessibility.Label(_activity, Translator.AgentServerSettings_ActivityHeader);
        var content = WinoLayout.VStack(6, empty, _activity);
        content.Alignment = NSLayoutAttribute.Leading;
        _activity.WidthAnchor.ConstraintEqualTo(content.WidthAnchor).Active = true;
        expander.Add(content);
        Bind.Collection(vm.Activity, RebuildActivity);
        return expander;
    }

    private WinoSettingsExpander Section(string header, string? description, WinoIconGlyph icon, string identifier)
    {
        var expander = Expander(header, description, icon, null);
        expander.IsExpanded = true;
        expander.AccessibilityIdentifier = identifier;
        _enabledSections.Add(expander);
        return expander;
    }

    /// <summary>
    /// Every section follows the server switch, as on Windows; the sending card also needs Read and organize. Applied in
    /// one place so the expander does not re-enable the sending card after it was dimmed.
    /// </summary>
    private void ApplyEnabled()
    {
        var enabled = ViewModel.IsEnabled;
        foreach (var section in _enabledSections) section.IsEnabled = enabled;
        if (_sending is not null) _sending.IsEnabled = enabled && ViewModel.CanAllowSending;
    }

    private NSButton Radio(string label, string identifier, int index)
    {
        var radio = new NSButton { Title = string.Empty, TranslatesAutoresizingMaskIntoConstraints = false, Identifier = identifier };
        radio.SetButtonType(NSButtonType.Radio);
        WinoAccessibility.Label(radio, label);
        Bind.OnActivated(radio, () => SelectAccess(index));
        return radio;
    }

    /// <summary>A nested row led by its radio button; clicking anywhere on the row selects it.</summary>
    private WinoSettingsCard RadioRow(string title, NSButton radio, int index)
    {
        var card = new WinoSettingsCard(title) { LeadingView = Indented(radio), IsClickable = true, ShowsChevron = false };
        EventHandler handler = (_, _) =>
        {
            try { SelectAccess(index); }
            catch (Exception exception) { ReportError(exception); }
        };
        card.Activated += handler;
        Bindings.Own(new ActionDisposable(() => card.Activated -= handler));
        return card;
    }

    private void SelectAccess(int index)
    {
        if (!ViewModel.IsEnabled) return;
        ViewModel.AccessIndex = index;
        ApplyEnabled();
    }

    /// <summary>A nested row's leading view starts at the card padding; this moves it to the header text column.</summary>
    private static NSView Indented(NSView view)
    {
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(view, host, 0, WinoSettingsStyle.NestedIndent - WinoSettingsStyle.CardPadding, 0, 0);
        return host;
    }

    /// <summary>
    /// The port commits when editing ends (Return or focus leaving), not on every keystroke: each accepted value
    /// restarts the server, and a half-typed port is often a valid one.
    /// </summary>
    private NSTextField PortField()
    {
        var vm = ViewModel;
        var field = new NSTextField
        {
            Alignment = NSTextAlignment.Right,
            Font = WinoStyle.Body,
            Identifier = "AgentServerPortField",
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        field.Cell.SetSendsActionOnEndEditing(true);
        field.WidthAnchor.ConstraintEqualTo(80).Active = true;
        WinoAccessibility.Label(field, Translator.AgentServerSettings_PortHeader);
        Bind.Bind(vm, nameof(vm.Port), s => s.Port, port => field.StringValue = ((int)port).ToString(CultureInfo.InvariantCulture));
        Bind.OnActivated(field, () =>
        {
            if (int.TryParse(field.StringValue.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out var port))
                vm.Port = port;
            field.StringValue = ((int)vm.Port).ToString(CultureInfo.InvariantCulture);
        });
        return field;
    }

    private void RebuildActivity()
    {
        foreach (var view in _activity.ArrangedSubviews)
        {
            _activity.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            view.Dispose();
        }

        foreach (var row in ViewModel.Activity.ToList())
        {
            var time = WinoStyle.Label(row.Time, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);
            time.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
            var line = WinoStyle.Label(row.Line, WinoStyle.Body, WinoStyle.PrimaryText, 0);
            var summary = WinoStyle.Label(row.Summary, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            summary.Hidden = string.IsNullOrEmpty(row.Summary);
            var text = WinoLayout.VStack(1, line, summary);
            text.Alignment = NSLayoutAttribute.Leading;
            text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
            var item = WinoLayout.HStack(12, time, text);
            item.Alignment = NSLayoutAttribute.Top;
            item.AccessibilityElement = true;
            item.AccessibilityLabel = string.IsNullOrEmpty(row.Summary) ? $"{row.Time}, {row.Line}" : $"{row.Time}, {row.Line}, {row.Summary}";
            _activity.AddArrangedSubview(item);
            item.WidthAnchor.ConstraintEqualTo(_activity.WidthAnchor).Active = true;
        }
    }
}

using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// App lock (Windows AppLockPage, Linux AppLockPage): the hint, the organization's requirement, the PIN group (new PIN,
/// repeat, error, Turn on or Change PIN, Turn off) and read-only notifications. The Mac unlocks with a Wino Mail PIN only,
/// so there is no method picker.
/// </summary>
public sealed class AppLockPageViewController(AppLockPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<AppLockPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    public string? PageTitle => null;

    public string? PageDescription => Translator.Linux_AppLock_Description;

    event EventHandler? ISettingsPageTitleSource.PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var unsupported = InfoBar(WinoInfoBarSeverity.Error, null, Translator.AppLock_NotSupported);
        unsupported.IsClosable = false;
        Add(Bind.Visible(unsupported, vm, nameof(vm.IsNotSupported), static s => s.IsNotSupported));

        var required = InfoBar(WinoInfoBarSeverity.Informational, null, string.Empty);
        required.IsClosable = false;
        Bind.Bind(vm, nameof(vm.RequiredByOrganizationText), static s => s.RequiredByOrganizationText, text => required.Message = text);
        Add(Bind.Visible(required, vm, nameof(vm.IsRequiredByOrganization), static s => s.IsRequiredByOrganization));

        AddIntro(Translator.Linux_AppLock_Hint);

        var newPin = PinField(Translator.AppLock_PinPlaceholder, nameof(vm.NewPin), static s => s.NewPin, static (s, value) => s.NewPin = value);
        var confirmPin = PinField(Translator.AppLock_PinConfirmPlaceholder, nameof(vm.ConfirmPin), static s => s.ConfirmPin, static (s, value) => s.ConfirmPin = value);
        newPin.NextKeyView = confirmPin;

        var error = Bind.Label(vm, nameof(vm.ErrorText), static s => s.ErrorText, WinoSettingsStyle.CardDescription, WinoStyle.Critical, 0);
        Bind.Visible(error, vm, nameof(vm.HasError), static s => s.HasError);

        var apply = Bind.Button(Translator.AppLock_TurnOn, vm.ApplyCommand, primary: true);
        Bind.Bind(vm, nameof(vm.ApplyText), static s => s.ApplyText, text =>
        {
            apply.Title = text ?? Translator.AppLock_TurnOn;
            WinoAccessibility.Label(apply, apply.Title);
        });
        Bind.Enabled(apply, vm, nameof(vm.CanApply), static s => s.CanApply);
        var turnOff = Bind.Button(Translator.AppLock_TurnOff, vm.TurnOffCommand);
        turnOff.HasDestructiveAction = true;
        Bind.Visible(turnOff, vm, nameof(vm.IsLockOn), static s => s.IsLockOn);
        Bind.Enabled(turnOff, vm, nameof(vm.CanTurnOff), static s => s.CanTurnOff);

        // Return in the repeat field applies, as on Windows and Linux.
        confirmPin.Activated += (_, _) =>
        {
            if (vm.CanApply) vm.ApplyCommand.Execute(null);
        };

        var fields = WinoLayout.VStack(8, newPin, confirmPin, error, Row(apply, turnOff));
        fields.Alignment = NSLayoutAttribute.Leading;
        error.WidthAnchor.ConstraintLessThanOrEqualTo(fields.WidthAnchor).Active = true;
        var pinCard = Card(Translator.AppLock_PinEntryHeader, Translator.AppLock_PinDescription, WinoIconGlyph.LockClosed);
        var pinGroup = Group(null, pinCard, fields);
        fields.EdgeInsets = new NSEdgeInsets(4, 16, 12, 16);
        Add(Bind.Visible(pinGroup, vm, nameof(vm.IsPinEntryVisible), static s => s.IsPinEntryVisible));

        var readOnly = Card(Translator.AppLock_ReadOnlyNotificationsHeader, Translator.AppLock_ReadOnlyNotificationsDescription, WinoIconGlyph.Alert,
            Bind.Switch(vm, nameof(vm.AreNotificationsReadOnly), static s => s.AreNotificationsReadOnly, static (s, value) => s.AreNotificationsReadOnly = value,
                Translator.AppLock_ReadOnlyNotificationsHeader));
        var notifications = Group(Translator.AppLock_NotificationsHeader, readOnly);
        Add(Bind.Visible(notifications, vm, nameof(vm.IsLockOn), static s => s.IsLockOn));
    }

    /// <summary>A PIN field that writes the ViewModel as the user types (digits only) and follows it when the ViewModel clears the PINs.</summary>
    private NSSecureTextField PinField(string label, string property, Func<AppLockPageViewModel, string> read, Action<AppLockPageViewModel, string> write)
    {
        var field = new NSSecureTextField
        {
            PlaceholderString = label,
            Font = WinoStyle.Body,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        field.WidthAnchor.ConstraintEqualTo(220).Active = true;
        WinoAccessibility.Label(field, label);
        var applying = false;
        Bind.Bind(ViewModel, property, read, value =>
        {
            var text = value ?? string.Empty;
            if (field.StringValue == text) return;
            applying = true;
            try { field.StringValue = text; }
            finally { applying = false; }
        });
        field.Changed += (_, _) =>
        {
            if (applying) return;
            var text = field.StringValue ?? string.Empty;
            var digits = new string([.. text.Where(char.IsAsciiDigit).Take(Wino.Core.Domain.Models.AppLock.AppLockPinRules.MaximumLength)]);
            if (digits != text)
            {
                applying = true;
                try { field.StringValue = digits; }
                finally { applying = false; }
            }
            write(ViewModel, digits);
        };
        return field;
    }
}

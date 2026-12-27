using System.Collections.Specialized;
using System.Security.Cryptography.X509Certificates;
using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.MacOS.Views.Mail.Compose;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// Options segment extras (design board ComposeExtrasToolbar, Windows OptionsCustomContent): S/MIME
/// signature and encryption toggles with the signing-certificate pop-up, and the read-receipt toggle.
/// The S/MIME group is hidden where the platform has no S/MIME and disabled without a certificate. The OpenPGP toggles
/// show only for a sending address that has its own key.
/// </summary>
public sealed partial class ComposePageViewController
{
    private NSStackView _smimeGroup = null!;
    private NSButton _smimeSignButton = null!;
    private NSPopUpButton _certificatePopup = null!;
    private NSButton _smimeEncryptButton = null!;
    private NSButton _openPgpSignButton = null!;
    private NSButton _openPgpEncryptButton = null!;
    private NSButton _readReceiptButton = null!;
    private readonly List<X509Certificate2> _certificateItems = new();

    private EditorToolbarItem[] BuildSecurityOptions()
    {
        _smimeSignButton = ToggleButton(WinoIconGlyph.Certificate, Translator.Composer_SmimeSignature, Translator.Composer_EnableSmimeSignature,
            on => ViewModel.IsSmimeSignatureEnabled = on);
        _certificatePopup = new NSPopUpButton { PullsDown = false, ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false, ToolTip = Translator.Composer_SigningCertificate };
        _certificatePopup.WidthAnchor.ConstraintLessThanOrEqualTo(220).Active = true;
        _certificatePopup.Activated += (_, _) =>
        {
            var index = (int)_certificatePopup.IndexOfSelectedItem;
            if (index >= 0 && index < _certificateItems.Count) ViewModel.SelectedSigningCertificate = _certificateItems[index];
        };
        WinoAccessibility.Label(_certificatePopup, Translator.Composer_SigningCertificate);
        _smimeEncryptButton = ToggleButton(WinoIconGlyph.LockClosed, Translator.Composer_SmimeEncryption, Translator.Composer_EnableSmimeEncryption,
            on => ViewModel.IsSmimeEncryptionEnabled = on);
        _smimeGroup = WinoLayout.HStack(4, _smimeSignButton, _certificatePopup, _smimeEncryptButton);

        _openPgpSignButton = ToggleButton(WinoIconGlyph.Certificate, Translator.OpenPgp_Composer_Sign, Translator.OpenPgp_Composer_SignTooltip,
            on => ViewModel.IsOpenPgpSignatureEnabled = on);
        _openPgpEncryptButton = ToggleButton(WinoIconGlyph.LockClosed, Translator.OpenPgp_Composer_Encrypt, Translator.OpenPgp_Composer_EncryptTooltip,
            on => ViewModel.IsOpenPgpEncryptionEnabled = on);

        _readReceiptButton = ToggleButton(WinoIconGlyph.MailCheckmark, Translator.Composer_ReadReceipt, Translator.Composer_RequestReadReceipt,
            on => ViewModel.IsReadReceiptRequested = on);
        return
        [
            EditorToolbarItem.Divider(),
            new EditorToolbarItem(_smimeGroup, SmimeMenuItem, () => ViewModel.IsSmimeAvailable),
            new EditorToolbarItem(_openPgpSignButton, () => CheckItem(Translator.OpenPgp_Composer_SignTooltip, ViewModel.IsOpenPgpSignatureEnabled, true,
                () => ViewModel.IsOpenPgpSignatureEnabled = !ViewModel.IsOpenPgpSignatureEnabled), () => ViewModel.CanSignWithOpenPgp),
            new EditorToolbarItem(_openPgpEncryptButton, () => CheckItem(Translator.OpenPgp_Composer_EncryptTooltip, ViewModel.IsOpenPgpEncryptionEnabled, true,
                () => ViewModel.IsOpenPgpEncryptionEnabled = !ViewModel.IsOpenPgpEncryptionEnabled), () => ViewModel.IsOpenPgpAvailable),
            new EditorToolbarItem(_readReceiptButton, () => CheckItem(Translator.Composer_RequestReadReceipt, ViewModel.IsReadReceiptRequested, true,
                () => ViewModel.IsReadReceiptRequested = !ViewModel.IsReadReceiptRequested)),
            BuildFollowUpOption()
        ];
    }

    /// <summary>The S/MIME group as an overflow submenu: sign, the signing certificate and encrypt.</summary>
    private NSMenuItem SmimeMenuItem()
    {
        var available = ViewModel.AreCertificatesAvailable && _certificateItems.Count > 0;
        var menu = new NSMenu(Translator.Composer_SmimeSignature) { AutoEnablesItems = false };
        menu.AddItem(CheckItem(Translator.Composer_EnableSmimeSignature, ViewModel.IsSmimeSignatureEnabled, available,
            () => ViewModel.IsSmimeSignatureEnabled = !ViewModel.IsSmimeSignatureEnabled));
        if (_certificateItems.Count > 0)
        {
            var certificates = new NSMenu(Translator.Composer_SigningCertificate) { AutoEnablesItems = false };
            for (int index = 0; index < _certificateItems.Count; index++)
            {
                var certificate = _certificateItems[index];
                certificates.AddItem(CheckItem(_certificatePopup.ItemTitle(index), ViewModel.SelectedSigningCertificate?.Thumbprint == certificate.Thumbprint, available,
                    () => ViewModel.SelectedSigningCertificate = certificate));
            }
            menu.AddItem(new NSMenuItem(Translator.Composer_SigningCertificate) { Submenu = certificates, Enabled = available });
        }
        menu.AddItem(CheckItem(Translator.Composer_EnableSmimeEncryption, ViewModel.IsSmimeEncryptionEnabled, available,
            () => ViewModel.IsSmimeEncryptionEnabled = !ViewModel.IsSmimeEncryptionEnabled));
        return new NSMenuItem(Translator.Composer_SmimeSignature) { Submenu = menu };
    }

    private static NSMenuItem CheckItem(string title, bool on, bool enabled, Action action)
        => new(title, (_, _) => action()) { State = on ? NSCellStateValue.On : NSCellStateValue.Off, Enabled = enabled };

    private static NSButton ToggleButton(WinoIconGlyph glyph, string title, string tooltip, Action<bool> changed)
    {
        var button = new NSButton
        {
            Title = title,
            BezelStyle = NSBezelStyle.Push,
            ControlSize = NSControlSize.Small,
            Image = WinoIcons.Image(glyph, 13, null, title),
            ImagePosition = NSCellImagePosition.ImageLeading,
            ToolTip = tooltip,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        button.SetButtonType(NSButtonType.PushOnPushOff);
        button.Activated += (_, _) => changed(button.State == NSCellStateValue.On);
        WinoAccessibility.Label(button, title);
        WinoAccessibility.Help(button, tooltip);
        return button;
    }

    private void BindSecurityOptions()
    {
        Bind(nameof(ViewModel.IsSmimeSignatureEnabled), vm => vm.IsSmimeSignatureEnabled, on => _smimeSignButton.State = on ? NSCellStateValue.On : NSCellStateValue.Off);
        Bind(nameof(ViewModel.IsSmimeEncryptionEnabled), vm => vm.IsSmimeEncryptionEnabled, on => _smimeEncryptButton.State = on ? NSCellStateValue.On : NSCellStateValue.Off);
        Bind(nameof(ViewModel.IsOpenPgpSignatureEnabled), vm => vm.IsOpenPgpSignatureEnabled, on => _openPgpSignButton.State = on ? NSCellStateValue.On : NSCellStateValue.Off);
        Bind(nameof(ViewModel.IsOpenPgpEncryptionEnabled), vm => vm.IsOpenPgpEncryptionEnabled, on => _openPgpEncryptButton.State = on ? NSCellStateValue.On : NSCellStateValue.Off);
        Bind(nameof(ViewModel.CanSignWithOpenPgp), vm => vm.CanSignWithOpenPgp, _ => _formatToolbar?.InvalidateOverflow());
        Bind(nameof(ViewModel.IsOpenPgpAvailable), vm => vm.IsOpenPgpAvailable, _ => _formatToolbar?.InvalidateOverflow());
        Bind(nameof(ViewModel.IsReadReceiptRequested), vm => vm.IsReadReceiptRequested, on => _readReceiptButton.State = on ? NSCellStateValue.On : NSCellStateValue.Off);
        Bind(nameof(ViewModel.SelectedSigningCertificate), vm => vm.SelectedSigningCertificate, _ => UpdateCertificates());
        Bind(nameof(ViewModel.AreCertificatesAvailable), vm => vm.AreCertificatesAvailable, _ => UpdateCertificates());
        Bind(nameof(ViewModel.SelectedAlias), vm => vm.SelectedAlias, _ => UpdateCertificates());
        NotifyCollectionChangedEventHandler certificates = (_, _) => _ = Dispatcher.ExecuteOnUIThread(UpdateCertificates);
        ViewModel.AvailableCertificates.CollectionChanged += certificates;
        Bindings.Own(new ActionDisposable(() => ViewModel.AvailableCertificates.CollectionChanged -= certificates));
    }

    private void UpdateCertificates()
    {
        if (_certificatePopup is null) return;
        _certificateItems.Clear();
        _certificatePopup.RemoveAllItems();
        foreach (var certificate in ViewModel.AvailableCertificates.ToArray())
        {
            if (certificate is null) continue;
            string name;
            string expires;
            try
            {
                name = certificate.GetNameInfo(X509NameType.SimpleName, false);
                expires = certificate.NotAfter.ToString("d", System.Globalization.CultureInfo.CurrentCulture);
            }
            catch (System.Security.Cryptography.CryptographicException) { continue; }
            _certificateItems.Add(certificate);
            _certificatePopup.AddItem($"{name} · {Translator.Composer_CertificateExpires.Trim()} {expires}");
        }
        var selected = ViewModel.SelectedSigningCertificate is { } current ? _certificateItems.FindIndex(item => item.Thumbprint == current.Thumbprint) : -1;
        if (selected >= 0) _certificatePopup.SelectItem(selected);

        var available = ViewModel.AreCertificatesAvailable && _certificateItems.Count > 0;
        _smimeSignButton.Enabled = available;
        _certificatePopup.Enabled = available;
        _smimeEncryptButton.Enabled = available;
        _certificatePopup.Hidden = _certificateItems.Count == 0;
        var address = ViewModel.SelectedAlias?.AliasAddress ?? ViewModel.ComposingAccount?.Address ?? string.Empty;
        var unavailable = string.Format(Translator.Composer_SmimeNoCertificateTooltip, address);
        _smimeSignButton.ToolTip = available ? Translator.Composer_EnableSmimeSignature : unavailable;
        _smimeEncryptButton.ToolTip = available ? Translator.Composer_EnableSmimeEncryption : unavailable;
        // A disabled control is still read by VoiceOver; say why it cannot be used.
        WinoAccessibility.Help(_smimeSignButton, _smimeSignButton.ToolTip);
        WinoAccessibility.Help(_smimeEncryptButton, _smimeEncryptButton.ToolTip);
        // The group's width and availability changed.
        _formatToolbar?.InvalidateOverflow();
    }
}

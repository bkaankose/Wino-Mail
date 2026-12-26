using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>OpenPGP in the toolbar's Options page: shown only while the sender's address has its own key.</summary>
internal sealed partial class ComposeView
{
    private void InitializeOpenPgp(EditorFormatToolbar toolbar)
    {
        var sign = WinoIcons.ToggleButton(WinoIconGlyph.Certificate, Translator.OpenPgp_Composer_Sign);
        var encrypt = WinoIcons.ToggleButton(WinoIconGlyph.LockClosed, Translator.OpenPgp_Composer_Encrypt);
        sign.SetTooltipText(Translator.OpenPgp_Composer_SignTooltip);
        encrypt.SetTooltipText(Translator.OpenPgp_Composer_EncryptTooltip);
        WinoA11y.Description(sign, Translator.OpenPgp_Composer_SignTooltip);
        WinoA11y.Description(encrypt, Translator.OpenPgp_Composer_EncryptTooltip);
        sign.AddCssClass("wino-editor-tool");
        encrypt.AddCssClass("wino-editor-tool");

        // The S/MIME buttons beside it have the same two symbols, so the group shows its name.
        var name = Gtk.Label.New("OpenPGP");
        name.AddCssClass("caption");
        name.AddCssClass("dim-label");
        var group = Gtk.Box.New(Gtk.Orientation.Horizontal, 2);
        group.Append(name);
        group.Append(sign);
        group.Append(encrypt);
        WinoA11y.Label(group, "OpenPGP");

        Bind.BindActive(sign, nameof(ComposePageViewModel.IsOpenPgpSignatureEnabled), static vm => vm.IsOpenPgpSignatureEnabled, static (vm, on) => vm.IsOpenPgpSignatureEnabled = on);
        Bind.BindActive(encrypt, nameof(ComposePageViewModel.IsOpenPgpEncryptionEnabled), static vm => vm.IsOpenPgpEncryptionEnabled, static (vm, on) => vm.IsOpenPgpEncryptionEnabled = on);
        Bind.BindVisible(sign, nameof(ComposePageViewModel.CanSignWithOpenPgp), static vm => vm.CanSignWithOpenPgp);
        Bind.Bind(nameof(ComposePageViewModel.IsOpenPgpAvailable), static vm => vm.IsOpenPgpAvailable, _ => toolbar.InvalidateOverflow());

        toolbar.AddOptionsItems(EditorToolbarItem.Divider(), new EditorToolbarItem(group, OpenPgpMenu, () => ViewModel.IsOpenPgpAvailable));
    }

    private void OpenPgpMenu(WinoMenuBuilder menu) => menu.Submenu("OpenPGP", submenu =>
    {
        if (ViewModel.CanSignWithOpenPgp)
            submenu.Check(Translator.OpenPgp_Composer_Sign, ViewModel.IsOpenPgpSignatureEnabled, on => ViewModel.IsOpenPgpSignatureEnabled = on, icon: WinoIconGlyph.Certificate);
        submenu.Check(Translator.OpenPgp_Composer_Encrypt, ViewModel.IsOpenPgpEncryptionEnabled, on => ViewModel.IsOpenPgpEncryptionEnabled = on, icon: WinoIconGlyph.LockClosed);
    }, icon: WinoIconGlyph.Key);

#if DEBUG
    internal string DebugOpenPgp()
        => $"available={ViewModel.IsOpenPgpAvailable} canSign={ViewModel.CanSignWithOpenPgp} sign={ViewModel.IsOpenPgpSignatureEnabled} encrypt={ViewModel.IsOpenPgpEncryptionEnabled}";
#endif
}

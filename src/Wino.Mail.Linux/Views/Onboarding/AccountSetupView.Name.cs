using Wino.Core.Domain;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Onboarding;

/// <summary>
/// The review step's headline (Windows AccountNameTitle): the account name as a large centred entry with the account
/// colour beside it. The ViewModel refuses an empty or taken name and raises AccountNameAttentionRequested; the row then
/// shakes once, takes the focus and stays red while the name error lasts.
/// </summary>
internal sealed partial class AccountSetupView
{
    private Gtk.Entry _nameTitle = null!;
    private Gtk.Box _nameTitleRow = null!;
    private IDisposable? _shake;
    private bool _shakeFlip;

    private Gtk.Widget BuildAccountNameTitle()
    {
        AccountNameTitleStyle.Ensure();
        var vm = ViewModel;

        _nameTitle = Gtk.Entry.New();
        _nameTitle.AddCssClass(AccountNameTitleStyle.Entry);
        _nameTitle.SetAlignment(0.5f);
        _nameTitle.SetPlaceholderText(Translator.AccountSetup_Review_NamePlaceholder);
        _nameTitle.SetSizeRequest(300, -1);
        _nameTitle.SetHexpand(false);
        _nameTitle.SetValign(Gtk.Align.Center);
        WinoA11y.Label(_nameTitle, Translator.AccountSetup_AccountNameHeader);
        WinoA11y.Description(_nameTitle, Translator.AccountSetup_Review_NameDescription);
        _form.Bind.BindText(_nameTitle, nameof(vm.AccountName), s => s.AccountName, (s, v) => s.AccountName = v, coalesceWrites: true);
        Field("review-name", _nameTitle);
        Bindings.Own(GtkSignals.Connect<Gtk.Entry>(h => _nameTitle.OnActivate += h, h => _nameTitle.OnActivate -= h, (_, _) =>
        {
            if (ViewModel.IsPrimaryVisible) _form.Run(ViewModel.PrimaryCommand);
        }));
        _form.Apply(() =>
        {
            if (ViewModel.HasAccountNameError) _nameTitle.AddCssClass("error");
            else _nameTitle.RemoveCssClass("error");
        });

        var balance = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        balance.SetSizeRequest(36, -1);
        _nameTitleRow = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        _nameTitleRow.SetHalign(Gtk.Align.Center);
        _nameTitleRow.Append(balance);
        _nameTitleRow.Append(_nameTitle);
        _nameTitleRow.Append(BuildAccountColorButton());

        var caption = OnboardingUi.Caption(Translator.AccountSetup_Review_NameDescription);
        CenterLabel(caption);
        _form.When(caption, s => !s.HasAccountNameError);
        var error = _form.Text(OnboardingUi.Error(), s => s.AccountNameError);
        CenterLabel(error);
        _form.When(error, s => s.HasAccountNameError);

        var block = OnboardingUi.Column(4, _nameTitleRow, caption, error);
        block.SetMarginBottom(12);
        _form.When(block, s => s.IsAccountNameTitle);

        vm.AccountNameAttentionRequested += OnAccountNameAttentionRequested;
        Bindings.Own(new ActionDisposable(() =>
        {
            ViewModel.AccountNameAttentionRequested -= OnAccountNameAttentionRequested;
            _shake?.Dispose();
            _shake = null;
        }));
        return block;
    }

    private static void CenterLabel(Gtk.Label label)
    {
        label.SetJustify(Gtk.Justification.Center);
        label.SetXalign(0.5f);
    }

    /// <summary>A round button with the account colour (an empty ring while none is chosen) that opens the swatches.</summary>
    private Gtk.Widget BuildAccountColorButton()
    {
        var vm = ViewModel;
        var dot = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        dot.AddCssClass(AccountNameTitleStyle.ColorDot);
        dot.SetHalign(Gtk.Align.Center);
        dot.SetValign(Gtk.Align.Center);
        var face = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        face.SetHalign(Gtk.Align.Center);
        face.SetValign(Gtk.Align.Center);
        face.Append(dot);

        var colors = new WinoColorSwatches(Translator.AccountDetailsPage_ColorPicker_Title);
        _swatches.Add(colors);
        colors.SelectionChanged += hex => _form.Run(ViewModel.SelectColorCommand, hex);
        var clamp = Adw.Clamp.New();
        clamp.SetMaximumSize(184);
        clamp.SetTighteningThreshold(184);
        clamp.SetChild(colors.Root);
        var clear = _form.Link(Translator.ProviderSelection_ClearColor, vm.SelectColorCommand);
        clear.SetHalign(Gtk.Align.Center);
        _form.When(clear, s => s.IsColorSelected);
        var content = OnboardingUi.Column(8, clamp, clear);
        content.SetMarginTop(6);
        content.SetMarginBottom(6);
        content.SetMarginStart(6);
        content.SetMarginEnd(6);
        var popover = Gtk.Popover.New();
        popover.SetChild(content);

        var button = Gtk.MenuButton.New();
        button.SetChild(face);
        button.SetPopover(popover);
        button.AddCssClass("flat");
        button.AddCssClass("circular");
        button.SetSizeRequest(36, 36);
        button.SetValign(Gtk.Align.Center);
        WinoA11y.LabelWithTooltip(button, Translator.AccountDetailsPage_ColorPicker_Title);
        WinoA11y.Description(button, Translator.AccountDetailsPage_ColorPicker_Description);

        string? shownClass = null;
        _form.Apply(() =>
        {
            var hex = ViewModel.SelectedColor?.Hex;
            if (!string.Equals(colors.SelectedHex, hex, StringComparison.OrdinalIgnoreCase)) colors.SelectedHex = hex;
            var colorClass = WinoSwatchCss.Solid(hex);
            if (colorClass != shownClass)
            {
                if (!string.IsNullOrEmpty(shownClass)) dot.RemoveCssClass(shownClass);
                if (colorClass.Length > 0) dot.AddCssClass(colorClass);
                shownClass = colorClass;
            }
            if (colorClass.Length > 0) dot.RemoveCssClass(AccountNameTitleStyle.ColorDotEmpty);
            else dot.AddCssClass(AccountNameTitleStyle.ColorDotEmpty);
        });
        return button;
    }

    private void OnAccountNameAttentionRequested(object? sender, EventArgs e)
        => _ = Dispatcher.ExecuteOnUIThread(ShowAccountNameAttention);

    private void ShowAccountNameAttention()
    {
        if (IsReleased) return;
        _form.Refresh();
        _nameTitle.GrabFocus();

        _shake?.Dispose();
        _nameTitleRow.RemoveCssClass(AccountNameTitleStyle.ShakeA);
        _nameTitleRow.RemoveCssClass(AccountNameTitleStyle.ShakeB);
        if ((Gtk.Settings.GetForDisplay(_nameTitleRow.GetDisplay()) ?? Gtk.Settings.GetDefault())?.GtkEnableAnimations == false) return;

        _shakeFlip = !_shakeFlip;
        var shake = _shakeFlip ? AccountNameTitleStyle.ShakeA : AccountNameTitleStyle.ShakeB;
        _nameTitleRow.AddCssClass(shake);
        _shake = MainLoop.Delay(AccountNameTitleStyle.ShakeMilliseconds + 60, () =>
        {
            _shake = null;
            if (!IsReleased) _nameTitleRow.RemoveCssClass(shake);
        });
    }
}

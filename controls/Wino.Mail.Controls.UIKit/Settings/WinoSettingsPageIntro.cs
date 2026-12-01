using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Settings;

/// <summary>Button styles of the settings pages (the intro card and banner actions).</summary>
public static class WinoSettingsButtons
{
    /// <summary>A filled accent button, the page intro's first action.</summary>
    public static UIButton Filled(string title, Action action)
    {
        var configuration = UIButtonConfiguration.FilledButtonConfiguration;
        configuration.Title = title;
        configuration.BaseBackgroundColor = WinoSettingsStyle.Accent;
        configuration.BaseForegroundColor = WinoSettingsStyle.OnTile;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Large;
        return Create(configuration, action);
    }

    /// <summary>A text button in the accent, the page intro's second action and a banner's action.</summary>
    public static UIButton Plain(string title, Action action)
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Title = title;
        configuration.BaseForegroundColor = WinoSettingsStyle.Accent;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        return Create(configuration, action);
    }

    private static UIButton Create(UIButtonConfiguration configuration, Action action)
    {
        var button = new UIButton { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        button.PrimaryActionTriggered += (_, _) => action();
        return button;
    }
}

/// <summary>
/// The intro card at the top of a page that introduces a feature (design/components/PageIntro): an illustration or a
/// 56 pt tile, the feature name, one sentence, optional status chips and up to two buttons, all centred.
/// </summary>
public sealed class WinoSettingsPageIntro : UIView
{
    private readonly UIStackView _chips;
    private readonly UIStackView _buttons;
    private readonly UILabel _title;
    private readonly UILabel _text;

    public WinoSettingsPageIntro(string title, string text, WinoSettingsIllustration? illustration = null,
        (WinoIconGlyph Glyph, string Family)? tile = null, UIView? artwork = null)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.GroupFill,
            CornerRadius = WinoSettingsStyle.GroupRadius,
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        AddSubview(surface);
        WinoLayout.Fill(surface, this);

        var parts = new List<UIView>();
        if (artwork is not null)
        {
            parts.Add(artwork);
        }
        else if (illustration is { } kind)
        {
            parts.Add(new WinoSettingsIllustrationView(kind));
        }
        else if (tile is { } icon)
        {
            var glyph = MakeGlyph(icon.Glyph, 34, WinoSettingsStyle.OnTile);
            var tileView = new UIView
            {
                BackgroundColor = WinoSettingsStyle.TileColor(icon.Family),
                TranslatesAutoresizingMaskIntoConstraints = false,
            };
            tileView.Layer.CornerRadius = 13;
            tileView.AddSubview(glyph);
            NSLayoutConstraint.ActivateConstraints(
            [
                tileView.WidthAnchor.ConstraintEqualTo(56),
                tileView.HeightAnchor.ConstraintEqualTo(56),
                glyph.CenterXAnchor.ConstraintEqualTo(tileView.CenterXAnchor),
                glyph.CenterYAnchor.ConstraintEqualTo(tileView.CenterYAnchor),
            ]);
            parts.Add(tileView);
        }

        _title = WinoStyle.Label(title, WinoSettingsStyle.IntroTitle, WinoSettingsStyle.Label, 2);
        _title.TextAlignment = UITextAlignment.Center;
        _title.AccessibilityTraits = UIAccessibilityTrait.Header;
        parts.Add(_title);

        _text = WinoStyle.Label(text, WinoSettingsStyle.Subhead, WinoSettingsStyle.SecondaryLabel, 0);
        _text.TextAlignment = UITextAlignment.Center;
        parts.Add(_text);

        _chips = WinoLayout.HStack(6);
        _chips.Alignment = UIStackViewAlignment.Center;
        _chips.Distribution = UIStackViewDistribution.FillEqually;
        _chips.Hidden = true;
        parts.Add(_chips);

        _buttons = WinoLayout.VStack(8);
        _buttons.Alignment = UIStackViewAlignment.Fill;
        _buttons.Hidden = true;
        parts.Add(_buttons);

        var stack = WinoLayout.VStack(8, parts.ToArray());
        stack.Alignment = UIStackViewAlignment.Center;
        if (artwork is not null || illustration is not null || tile is not null) stack.SetCustomSpacing(12, parts[0]);
        surface.AddSubview(stack);
        WinoLayout.Fill(stack, surface, 20, 20, 18, 20);
        foreach (var view in parts) view.SetContentCompressionResistancePriority(750, UILayoutConstraintAxis.Horizontal);
    }

    /// <summary>The status chips under the sentence (Connected, a rule count), in the order given.</summary>
    /// <summary>Replaces the feature name, for an intro whose title follows a setting (Privacy & security names the mode).</summary>
    public void SetTitle(string title) => _title.Text = title;

    /// <summary>Replaces the sentence under the title.</summary>
    public void SetText(string text) => _text.Text = text;

    public void SetChips(params string[] chips)
    {
        foreach (var chip in _chips.ArrangedSubviews)
        {
            _chips.RemoveArrangedSubview(chip);
            chip.RemoveFromSuperview();
        }
        foreach (var chip in chips)
        {
            var label = WinoStyle.Label(chip, WinoSettingsStyle.Footnote, WinoSettingsStyle.Label, 1);
            label.TextAlignment = UITextAlignment.Center;
            var pill = new UIView { BackgroundColor = WinoSettingsStyle.Fill, TranslatesAutoresizingMaskIntoConstraints = false };
            pill.Layer.CornerRadius = 999;
            pill.AddSubview(label);
            WinoLayout.Fill(label, pill, 4, 10, 4, 10);
            _chips.AddArrangedSubview(pill);
        }
        _chips.Hidden = chips.Length == 0;
    }

    /// <summary>One filled button and, optionally, a text button under it.</summary>
    public void SetActions(string primaryTitle, Action primary, string? secondaryTitle = null, Action? secondary = null)
    {
        foreach (var button in _buttons.ArrangedSubviews)
        {
            _buttons.RemoveArrangedSubview(button);
            button.RemoveFromSuperview();
        }
        _buttons.AddArrangedSubview(WinoSettingsButtons.Filled(primaryTitle, primary));
        if (secondaryTitle is not null && secondary is not null)
            _buttons.AddArrangedSubview(WinoSettingsButtons.Plain(secondaryTitle, secondary));
        _buttons.Hidden = false;
    }

    private static WinoIconView MakeGlyph(WinoIconGlyph glyph, double size, UIColor tint)
        => new(glyph, size, tint) { TranslatesAutoresizingMaskIntoConstraints = false };
}

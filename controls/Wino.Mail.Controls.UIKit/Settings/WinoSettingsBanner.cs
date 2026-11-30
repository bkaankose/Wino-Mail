using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Presentation.UIKit;

namespace Wino.Mail.Controls.UIKit.Settings;

/// <summary>The tone of a settings banner: information or a warning that needs attention before the page changes.</summary>
public enum WinoSettingsBannerTone
{
    Info,
    Warning,
}

/// <summary>
/// A state the user should know about before they change anything on the page (design/components/Banner): one sentence,
/// at most one action, and the icon in the tone's colour. It sits above the first group.
/// </summary>
public sealed class WinoSettingsBanner : UIView
{
    private readonly UILabel _message;
    private readonly UIButton? _action;
    private readonly UIImageView _icon;

    public WinoSettingsBanner(WinoSettingsBannerTone tone, string? message, string? actionTitle = null, Action? action = null)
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

        var glyph = tone == WinoSettingsBannerTone.Warning ? WinoIconGlyph.Warning : WinoIconGlyph.Info;
        var tint = tone == WinoSettingsBannerTone.Warning ? WinoSettingsStyle.Warning : WinoSettingsStyle.Accent;
        _icon = new UIImageView(WinoIcons.TemplateImage(glyph, 20, tone == WinoSettingsBannerTone.Warning ? "Warning" : "Information"))
        {
            TintColor = tint,
            ContentMode = UIViewContentMode.ScaleAspectFit,
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        _icon.SetContentHuggingPriority(1000, UILayoutConstraintAxis.Horizontal);

        _message = WinoStyle.Label(message, WinoSettingsStyle.Subhead, WinoSettingsStyle.Label, 0);

        var text = WinoLayout.VStack(6, _message);
        text.Alignment = UIStackViewAlignment.Fill;
        if (!string.IsNullOrEmpty(actionTitle) && action is not null)
        {
            _action = WinoSettingsButtons.Plain(actionTitle, action);
            text.AddArrangedSubview(WinoLayout.HStack(0, _action, WinoLayout.Spacer()));
        }

        var line = WinoLayout.HStack(12, _icon, text);
        line.Alignment = UIStackViewAlignment.Top;
        surface.AddSubview(line);
        WinoLayout.Fill(line, surface, 12, 16, 12, 16);
    }

    /// <summary>The sentence of the banner. It is announced as the page's status.</summary>
    public string? Message
    {
        get => _message.Text;
        set
        {
            _message.Text = value ?? string.Empty;
            Hidden = string.IsNullOrEmpty(value);
        }
    }

    public UIButton? ActionButton => _action;
}

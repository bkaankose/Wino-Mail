using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Button;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Android;

namespace Wino.Mail.Controls.Android.Settings;

/// <summary>
/// A state the user should know about before changing anything on a page (design Banner, Android): one sentence, a tone
/// and at most one action. It sits above the first group, on md-surface-variant. A warning shows the warning glyph beside
/// the sentence; an information banner shows none.
/// </summary>
public sealed class WinoSettingsBanner : LinearLayout
{
    public WinoSettingsBanner(Context context, string message, bool warning, string? actionTitle = null, Action? action = null) : base(context)
    {
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.CenterVertical);
        WinoTokens.Pad(this, Resource.Dimension.wino_m3_settings_content_padding, Resource.Dimension.wino_m3_settings_row_padding_vertical,
            Resource.Dimension.wino_m3_settings_content_padding, Resource.Dimension.wino_m3_settings_row_padding_vertical);
        var surface = new GradientDrawable();
        surface.SetColor(WinoTokens.Color(context, Resource.Color.md_surface_variant));
        surface.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_m3_settings_bar_radius));
        Background = surface;
        ContentDescription = message;

        if (warning)
        {
            var glyph = new WinoIconView(context)
            {
                Icon = WinoIconGlyph.Alert,
                GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_ml),
                Colorful = false,
                Gravity = GravityFlags.Center
            };
            glyph.SetTextColor(WinoTokens.Color(context, Resource.Color.md_warn));
            AddView(glyph, new LayoutParams(WinoTokens.Px(context, Resource.Dimension.wino_glyph_ml), WinoTokens.Px(context, Resource.Dimension.wino_glyph_ml))
            {
                MarginEnd = WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_row_gap)
            });
        }

        var text = WinoTokens.Style(new TextView(context) { Text = message }, WinoTextStyle.Description);
        text.SetTextColor(WinoTokens.Color(context, Resource.Color.md_on_surface));
        AddView(text, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));

        if (actionTitle is { Length: > 0 } title && action is not null)
        {
            var button = SettingsBinder.CreateButton(context, title, outlined: false);
            button.Click += (_, _) => action();
            AddView(button, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                MarginStart = WinoTokens.Px(context, Resource.Dimension.wino_space_xs)
            });
        }
    }
}

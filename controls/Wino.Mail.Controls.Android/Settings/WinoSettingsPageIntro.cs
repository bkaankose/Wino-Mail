using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Wino.Presentation.Android;

namespace Wino.Mail.Controls.Android.Settings;

/// <summary>The text of a page intro: the illustration, the title and one sentence.</summary>
public sealed record WinoSettingsIntro(WinoSettingsArt Art, string Title, string? Text);

/// <summary>
/// The intro at the top of a settings page that introduces a feature (design PageIntro, Android): an illustration banner on
/// md-primary-container with 28 dp corners, then the feature's title and one sentence, left aligned. Optional status chips
/// sit under the sentence.
/// </summary>
public sealed class WinoSettingsPageIntro : LinearLayout
{
    private readonly TextView _heading;
    private readonly TextView? _body;

    public WinoSettingsPageIntro(Context context, WinoSettingsArt art, string title, string? text, IReadOnlyList<string>? chips = null) : base(context)
    {
        Orientation = Orientation.Vertical;
        int side = WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_header_start) * 2;
        int inset = WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_content_padding);

        var banner = new FrameLayout(context);
        var ground = new GradientDrawable();
        ground.SetColor(WinoTokens.Color(context, Resource.Color.md_primary_container));
        ground.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_m3_settings_bar_radius));
        banner.Background = ground;
        banner.SetPadding(side * 2, 0, side * 2, 0);
        banner.AddView(new WinoSettingsIllustration(context, art), new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_illustration_height)));
        AddView(banner, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginStart = inset,
            MarginEnd = inset,
            TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_section_gap)
        });

        var heading = _heading = WinoTokens.Style(new TextView(context) { Text = title }, WinoTextStyle.SettingsPageIntroTitle);
        heading.TextAlignment = global::Android.Views.TextAlignment.ViewStart;
        AndroidX.Core.View.ViewCompat.SetAccessibilityHeading(heading, true);
        AddView(heading, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginStart = inset + side,
            MarginEnd = inset,
            TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_m)
        });

        _body = WinoTokens.Style(new TextView(context) { Text = text }, WinoTextStyle.SettingsRowValue);
        _body.TextAlignment = global::Android.Views.TextAlignment.ViewStart;
        AddView(_body, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginStart = inset + side,
            MarginEnd = inset,
            TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_2xs)
        });

        if (chips is { Count: > 0 })
        {
            var row = new LinearLayout(context) { Orientation = Orientation.Horizontal };
            foreach (var chip in chips)
            {
                var label = WinoTokens.Style(new TextView(context) { Text = chip }, WinoTextStyle.SettingsRowValue);
                label.SetTextColor(WinoTokens.Color(context, Resource.Color.md_on_surface));
                var outline = new GradientDrawable();
                outline.SetStroke(WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_group_stroke), WinoTokens.Color(context, Resource.Color.md_outline_strong));
                outline.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_m3_settings_banner_radius));
                label.Background = outline;
                WinoTokens.Pad(label, Resource.Dimension.wino_space_s, Resource.Dimension.wino_space_2xs, Resource.Dimension.wino_space_s, Resource.Dimension.wino_space_2xs);
                var layout = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = WinoTokens.Px(context, Resource.Dimension.wino_space_s) };
                row.AddView(label, layout);
            }
            AddView(row, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                MarginStart = inset + side,
                TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_s)
            });
        }
    }

    /// <summary>Replaces the title and the sentence (a page whose intro follows its state).</summary>
    public void Update(string title, string? text)
    {
        _heading.Text = title;
        _body.Text = text;
        _body.Visibility = string.IsNullOrWhiteSpace(text) ? ViewStates.Gone : ViewStates.Visible;
    }
}

using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Wino.Presentation.Android;

namespace Wino.Mail.Controls.Android.Settings;

/// <summary>
/// The main switch of a page that holds three or more dependents (design MainSwitch, Android): a bar on md-primary-container
/// with 28 dp corners and the feature's title, with the switch at its end. Off, the bar is md-surface-variant. The switch is
/// the page's own control, hosted here, so its binding does not change.
/// </summary>
public sealed class WinoSettingsMainSwitch : LinearLayout
{
    private readonly GradientDrawable _surface = new();
    private readonly TextView _title;
    private readonly CompoundButton? _toggle;

    public WinoSettingsMainSwitch(Context context, string? title, View control) : base(context)
    {
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.CenterVertical);
        SetMinimumHeight(WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_bar_min_height));
        WinoTokens.Pad(this, Resource.Dimension.wino_m3_settings_content_padding, Resource.Dimension.wino_m3_settings_row_padding_vertical,
            Resource.Dimension.wino_m3_settings_content_padding, Resource.Dimension.wino_m3_settings_row_padding_vertical);
        _surface.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_m3_settings_bar_radius));
        Background = _surface;
        Clickable = true;
        Focusable = true;
        Click += (_, _) => { if (_toggle is { Enabled: true } toggle) toggle.PerformClick(); };

        _title = WinoTokens.Style(new TextView(context) { Text = title ?? string.Empty }, WinoTextStyle.SettingsRowTitle);
        AddView(_title, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { MarginEnd = WinoTokens.Px(context, Resource.Dimension.wino_m3_settings_row_gap) });

        (control.Parent as ViewGroup)?.RemoveView(control);
        AddView(control, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        _toggle = control as CompoundButton ?? (control as ViewGroup)?.FindChildOfType<CompoundButton>();
        if (_toggle is not null) _toggle.CheckedChange += (_, _) => ApplyColors();
        ApplyColors();
    }

    private void ApplyColors()
    {
        var context = this.RequireContext();
        bool on = _toggle?.Checked ?? true;
        _surface.SetColor(on
            ? WinoTokens.Color(context, Resource.Color.md_primary_container)
            : WinoTokens.Color(context, Resource.Color.md_surface_variant));
        _title.SetTextColor(on
            ? WinoTokens.Color(context, Resource.Color.md_on_primary_container)
            : WinoTokens.Color(context, Resource.Color.md_on_surface));
    }
}

internal static class WinoSettingsViewExtensions
{
    /// <summary>The first descendant of <typeparamref name="T"/> in depth-first order, or null.</summary>
    public static T? FindChildOfType<T>(this ViewGroup group) where T : class
    {
        for (int index = 0; index < group.ChildCount; index++)
        {
            var child = group.GetChildAt(index);
            if (child is T found) return found;
            if (child is ViewGroup nested && nested.FindChildOfType<T>() is { } deeper) return deeper;
        }
        return null;
    }
}

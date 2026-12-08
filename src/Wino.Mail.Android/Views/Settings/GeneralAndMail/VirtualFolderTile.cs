using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Views.Accessibility;
using Android.Widget;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// A tile of the virtual folder editor (Windows ItemsView / GridView item): an outlined card with a ripple. A checkable
/// tile (the account picker) shows its selection as a tinted fill, an accent outline and a check mark in the end
/// corner, and reads to TalkBack as a check box; a plain tile (the presets) is a button.
/// </summary>
internal sealed class VirtualFolderTile : FrameLayout
{
    private readonly GradientDrawable _shape = new();
    private readonly WinoIconView? _check;
    private bool _isChecked;

    public VirtualFolderTile(Context context, View content, bool checkable) : base(context)
    {
        IsCheckable = checkable;
        Clickable = true;
        Focusable = true;
        _shape.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_radius_pill));
        Background = _shape;
        Foreground = new RippleDrawable(global::Android.Content.Res.ColorStateList.ValueOf(WinoColors.SubtleFill(context)), null, _shape);
        int horizontal = WinoTokens.Px(context, Resource.Dimension.wino_space_m);
        int vertical = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
        // A checkable tile keeps room at the end for its check mark, so long names never run under it.
        // Check tiles centre their one or two lines; plain tiles of different heights line up at the top.
        var contentLayout = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, checkable ? GravityFlags.CenterVertical : GravityFlags.Top)
        {
            TopMargin = vertical,
            BottomMargin = vertical,
            MarginStart = horizontal,
            MarginEnd = checkable ? WinoTokens.Px(context, Resource.Dimension.wino_space_3xl) : horizontal
        };
        AddView(content, contentLayout);
        if (checkable)
        {
            _check = new WinoIconView(context)
            {
                Icon = WinoIconGlyph.CheckmarkCircleFilled,
                Colorful = false,
                GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_m),
                ImportantForAccessibility = ImportantForAccessibility.No,
                Visibility = ViewStates.Invisible
            };
            int inset = WinoTokens.Px(context, Resource.Dimension.wino_space_xs);
            AddView(_check, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.End)
            {
                TopMargin = inset,
                MarginEnd = inset
            });
        }
        Apply();
    }

    public bool IsCheckable { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value) return;
            _isChecked = value;
            Apply();
            SendAccessibilityEvent(EventTypes.ViewSelected);
        }
    }

    private void Apply()
    {
        var context = Context!;
        bool selected = IsCheckable && _isChecked;
        _shape.SetColor(selected ? WinoColors.SelectedFill(context) : WinoColors.CardFill(context));
        _shape.SetStroke(selected ? WinoTokens.Px(context, Resource.Dimension.wino_vf_tile_selected_stroke) : WinoTokens.Px(context, Resource.Dimension.wino_stroke_hairline),
            selected ? WinoColors.Accent(context) : WinoColors.CardStroke(context));
        if (_check is not null)
        {
            _check.SetTextColor(WinoColors.Accent(context));
            _check.Visibility = selected ? ViewStates.Visible : ViewStates.Invisible;
        }
        Selected = selected;
    }

    protected override void OnAttachedToWindow()
    {
        base.OnAttachedToWindow();
        WinoThemeSurfaces.Changed += ThemeChanged;
        Apply();
    }

    protected override void OnDetachedFromWindow()
    {
        WinoThemeSurfaces.Changed -= ThemeChanged;
        base.OnDetachedFromWindow();
    }

    private void ThemeChanged(object? sender, EventArgs args) => Apply();

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info is null) return;
        info.ClassName = IsCheckable ? "android.widget.CheckBox" : "android.widget.Button";
        if (!IsCheckable) return;
        info.Checkable = true;
#pragma warning disable CA1422, CS0618 // setChecked(boolean) is the form every supported API level reads.
        info.Checked = _isChecked;
#pragma warning restore CA1422, CS0618
    }
}

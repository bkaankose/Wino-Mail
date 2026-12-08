using Android.Content;
using Android.Runtime;
using Android.Util;
using Android.Views;

namespace Wino.Mail.Controls.Android.Common;

/// <summary>
/// A wrapping grid of equal columns (the Windows UniformGridLayout / ItemsWrapGrid): as many columns as fit at
/// <see cref="MinItemWidth"/>, at most <see cref="MaxColumns"/>; the items share the width (up to
/// <see cref="MaxItemWidth"/>, then they start at the start edge), and the items of a line take the tallest one's height
/// (or are square). <see cref="Spacing"/>, <see cref="MinItemWidth"/> and <see cref="MaxItemWidth"/> are in pixels.
/// </summary>
[Register("com.winomail.controls.WinoUniformGrid")]
public sealed class WinoUniformGrid : ViewGroup
{
    public WinoUniformGrid(Context context) : base(context) { }
    public WinoUniformGrid(Context context, IAttributeSet? attrs) : base(context, attrs) { }
    private WinoUniformGrid(IntPtr handle, JniHandleOwnership transfer) : base(handle, transfer) { }

    public int Spacing { get; set; }

    public int MinItemWidth { get; set; } = 1;

    /// <summary>0 for no limit.</summary>
    public int MaxItemWidth { get; set; }

    /// <summary>0 for no limit.</summary>
    public int MaxColumns { get; set; }

    /// <summary>Items are as tall as they are wide.</summary>
    public bool IsSquare { get; set; }

    private int _columns = 1;
    private int _itemWidth;
    private readonly List<int> _lineHeights = [];

    private List<View> VisibleChildren()
    {
        var children = new List<View>();
        for (int index = 0; index < ChildCount; index++)
            if (GetChildAt(index) is { Visibility: not ViewStates.Gone } child) children.Add(child);
        return children;
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int width = MeasureSpec.GetMode(widthMeasureSpec) == MeasureSpecMode.Unspecified
            ? (MaxColumns > 0 ? MaxColumns : 1) * Math.Max(1, MinItemWidth) + PaddingLeft + PaddingRight
            : MeasureSpec.GetSize(widthMeasureSpec);
        int available = Math.Max(0, width - PaddingLeft - PaddingRight);
        var children = VisibleChildren();
        int columns = Math.Max(1, (available + Spacing) / (Math.Max(1, MinItemWidth) + Spacing));
        if (MaxColumns > 0) columns = Math.Min(columns, MaxColumns);
        if (children.Count > 0) columns = Math.Min(columns, children.Count);
        int itemWidth = Math.Max(0, (available - Spacing * (columns - 1)) / columns);
        if (MaxItemWidth > 0) itemWidth = Math.Min(itemWidth, MaxItemWidth);
        _columns = columns;
        _itemWidth = itemWidth;
        _lineHeights.Clear();

        var exactWidth = MeasureSpec.MakeMeasureSpec(itemWidth, MeasureSpecMode.Exactly);
        for (int start = 0; start < children.Count; start += columns)
        {
            int lineHeight = 0;
            int end = Math.Min(children.Count, start + columns);
            for (int index = start; index < end; index++)
            {
                children[index].Measure(exactWidth, IsSquare ? exactWidth : MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified));
                lineHeight = Math.Max(lineHeight, children[index].MeasuredHeight);
            }
            if (!IsSquare)
            {
                var exactHeight = MeasureSpec.MakeMeasureSpec(lineHeight, MeasureSpecMode.Exactly);
                for (int index = start; index < end; index++)
                    if (children[index].MeasuredHeight != lineHeight) children[index].Measure(exactWidth, exactHeight);
            }
            _lineHeights.Add(lineHeight);
        }
        int height = PaddingTop + PaddingBottom + _lineHeights.Sum() + Spacing * Math.Max(0, _lineHeights.Count - 1);
        SetMeasuredDimension(ResolveSize(width, widthMeasureSpec), ResolveSize(height, heightMeasureSpec));
    }

    protected override void OnLayout(bool changed, int l, int t, int r, int b)
    {
        bool rtl = LayoutDirection == global::Android.Views.LayoutDirection.Rtl;
        int width = r - l;
        var children = VisibleChildren();
        int y = PaddingTop;
        for (int line = 0; line < _lineHeights.Count; line++)
        {
            for (int column = 0; column < _columns; column++)
            {
                int index = line * _columns + column;
                if (index >= children.Count) break;
                int offset = column * (_itemWidth + Spacing);
                int left = rtl ? width - PaddingRight - offset - _itemWidth : PaddingLeft + offset;
                var child = children[index];
                child.Layout(left, y, left + child.MeasuredWidth, y + child.MeasuredHeight);
            }
            y += _lineHeights[line] + Spacing;
        }
    }
}

using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;

namespace Wino.Mail.Controls.AppKit.Common;

/// <summary>
/// A left-aligned row of <see cref="WinoPill"/>s that wraps to more lines when it runs out of width. The bar is hidden
/// and takes no height while it has no pills or is collapsed. A pill inserted while the bar is on screen pops in;
/// pills that stay or move keep their view and do not animate again.
/// </summary>
public class WinoPillBar : NSView
{
    private const double Spacing = 6;
    private const double EntranceDuration = 0.25;
    private const double EntranceStagger = 0.04;
    private const double EntranceRise = 6;
    private const float EntranceScale = 0.85f;

    private readonly List<WinoPill> _pills = [];
    private readonly List<WinoPill> _entering = [];
    private NSEdgeInsets _insets;
    private bool _isCollapsed;
    private double _contentHeight;

    public WinoPillBar()
    {
        WantsLayer = true;
        TranslatesAutoresizingMaskIntoConstraints = false;
        SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Vertical);
        SetContentCompressionResistancePriority(750, NSLayoutConstraintOrientation.Vertical);
        Hidden = true;
    }

    public override bool IsFlipped => true;

    public IReadOnlyList<WinoPill> Pills => _pills;

    /// <summary>Space around the pills, applied only while the bar is shown.</summary>
    public NSEdgeInsets Insets
    {
        get => _insets;
        set { _insets = value; InvalidateIntrinsicContentSize(); NeedsLayout = true; }
    }

    /// <summary>Hides the bar whatever pills it holds, for when the box it belongs to is hidden.</summary>
    public bool IsCollapsed
    {
        get => _isCollapsed;
        set { if (_isCollapsed == value) return; _isCollapsed = value; UpdateVisibility(); }
    }

    public void Insert(int index, WinoPill pill, bool animate)
    {
        index = Math.Clamp(index, 0, _pills.Count);
        _pills.Insert(index, pill);
        AddSubview(pill);
        if (animate && Window is not null && !NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion)
        {
            pill.AlphaValue = 0;
            _entering.Add(pill);
        }
        UpdateVisibility();
    }

    public void Move(int oldIndex, int newIndex)
    {
        if (oldIndex == newIndex || oldIndex < 0 || oldIndex >= _pills.Count) return;
        var pill = _pills[oldIndex];
        _pills.RemoveAt(oldIndex);
        _pills.Insert(Math.Clamp(newIndex, 0, _pills.Count), pill);
        NeedsLayout = true;
    }

    public void RemoveAt(int index)
    {
        if (index < 0 || index >= _pills.Count) return;
        var pill = _pills[index];
        _pills.RemoveAt(index);
        Release(pill);
        UpdateVisibility();
    }

    public void Clear()
    {
        foreach (var pill in _pills) Release(pill);
        _pills.Clear();
        UpdateVisibility();
    }

    /// <summary>Called before a pill leaves the bar and is disposed.</summary>
    protected virtual void OnPillRemoved(WinoPill pill) { }

    private void Release(WinoPill pill)
    {
        _entering.Remove(pill);
        OnPillRemoved(pill);
        pill.RemoveFromSuperview();
        pill.Dispose();
    }

    private void UpdateVisibility()
    {
        Hidden = _isCollapsed || _pills.Count == 0;
        InvalidateIntrinsicContentSize();
        NeedsLayout = true;
    }

    public override CGSize IntrinsicContentSize
        => new(NSView.NoIntrinsicMetric, Hidden ? 0 : _insets.Top + Math.Max(_contentHeight, WinoPill.Height) + _insets.Bottom);

    public override void Layout()
    {
        base.Layout();
        var left = _insets.Left;
        var right = Bounds.Width - _insets.Right;
        double x = left, y = _insets.Top;
        foreach (var pill in _pills)
        {
            var size = pill.PreferredSize;
            var width = Math.Min(size.Width, Math.Max(0, right - left));
            if (x > left && x + width > right)
            {
                x = left;
                y += WinoPill.Height + Spacing;
            }
            pill.Frame = new CGRect(x, y, width, size.Height);
            x += width + Spacing;
        }

        var height = _pills.Count == 0 ? 0 : y - _insets.Top + WinoPill.Height;
        if (height != _contentHeight)
        {
            _contentHeight = height;
            InvalidateIntrinsicContentSize();
        }

        for (var i = 0; i < _entering.Count; i++)
            PlayEntrance(_entering[i], i * EntranceStagger);
        _entering.Clear();
    }

    private void PlayEntrance(WinoPill pill, double delay)
    {
        pill.AlphaValue = 1;
        pill.LayoutSubtreeIfNeeded();
        if (pill.Layer is not { } layer) return;

        var bounds = layer.Bounds;
        var anchor = layer.AnchorPoint;
        var centerX = bounds.Width * (0.5 - anchor.X);
        var centerY = bounds.Height * (0.5 - anchor.Y);
        var rise = layer.SuperLayer?.GeometryFlipped == false ? -EntranceRise : EntranceRise;
        var from = CATransform3D.MakeTranslation((nfloat)(-centerX), (nfloat)(-centerY), 0)
            .Concat(CATransform3D.MakeScale(EntranceScale, EntranceScale, 1))
            .Concat(CATransform3D.MakeTranslation((nfloat)centerX, (nfloat)(centerY + rise), 0));

        var transform = CABasicAnimation.FromKeyPath("transform");
        transform.From = NSValue.FromCATransform3D(from);
        transform.To = NSValue.FromCATransform3D(CATransform3D.Identity);
        var opacity = CABasicAnimation.FromKeyPath("opacity");
        opacity.From = NSNumber.FromFloat(0);
        opacity.To = NSNumber.FromFloat(1);

        var group = new CAAnimationGroup
        {
            Animations = [transform, opacity],
            Duration = EntranceDuration,
            BeginTime = layer.ConvertTimeFromLayer(CAAnimation.CurrentMediaTime(), null) + delay,
            FillMode = CAFillMode.Backwards,
            TimingFunction = CAMediaTimingFunction.FromControlPoints(0.1f, 0.9f, 0.2f, 1f)
        };
        layer.AddAnimation(group, "entrance");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var pill in _pills) OnPillRemoved(pill);
            _pills.Clear();
            _entering.Clear();
        }
        base.Dispose(disposing);
    }
}

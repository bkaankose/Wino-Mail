using AppKit;
using CoreGraphics;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.SearchBar;
using Wino.Presentation.AppKit;

namespace Wino.Mail.Controls.AppKit.MailList;

/// <summary>An active search filter: a flat 24 pt tag with its text and a button that removes it.</summary>
internal sealed class WinoSearchTagView : WinoSurfaceView
{
    private const double TagHeight = 24;
    private const double MaximumTextWidth = 220;

    public WinoSearchTagView(string text, string removeLabel)
    {
        Fill = WinoStyle.SubtleFill;
        CornerRadius = 4;
        var label = WinoStyle.Label(text, NSFont.SystemFontOfSize(12), WinoStyle.PrimaryText);
        label.LineBreakMode = NSLineBreakMode.TruncatingTail;
        label.ToolTip = text;
        label.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)MaximumTextWidth).Active = true;
        var remove = new WinoSearchBarButton(WinoIconGlyph.Dismiss, 8, removeLabel, 18, 18, 4);
        remove.OnActivated(this, static tag => tag.Removed?.Invoke(tag, EventArgs.Empty));
        var row = WinoLayout.HStack(2, label, remove);
        row.EdgeInsets = new NSEdgeInsets(0, 8, 0, 3);
        WinoLayout.Fill(row, this);
        HeightAnchor.ConstraintEqualTo((nfloat)TagHeight).Active = true;
    }

    public event EventHandler? Removed;

    public override CGSize IntrinsicContentSize => new(NoIntrinsicMetric, (nfloat)TagHeight);

    protected override void Dispose(bool disposing)
    {
        if (disposing) Removed = null;
        base.Dispose(disposing);
    }
}

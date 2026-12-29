using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>One row of "Which Anna do you mean?": the picture, the name and the address, as one button.</summary>
internal sealed class SmartSearchPersonRow : NSButton
{
    private const double PictureSize = 28;
    private const double RowHeight = 42;

    private NSTrackingArea? _tracking;

    public SmartSearchPersonRow(SmartSearchPersonItem item)
    {
        Title = string.Empty;
        Bordered = false;
        WantsLayer = true;
        Layer!.CornerRadius = 4;
        TranslatesAutoresizingMaskIntoConstraints = false;

        NSView picture;
        if (item.IsPerson)
        {
            var avatar = new WinoContactPicture(PictureSize);
            avatar.SetIdentity(item.Name, item.Address);
            picture = avatar;
        }
        else
        {
            var glyph = new WinoIconView(WinoIconGlyph.People, 18, WinoStyle.SecondaryText);
            picture = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
            picture.AddSubview(glyph);
            WinoLayout.Size(picture, PictureSize, PictureSize);
            glyph.CenterXAnchor.ConstraintEqualTo(picture.CenterXAnchor).Active = true;
            glyph.CenterYAnchor.ConstraintEqualTo(picture.CenterYAnchor).Active = true;
        }

        var name = WinoStyle.Label(item.Name, WinoStyle.Body, WinoStyle.PrimaryText);
        var detail = WinoStyle.Label(item.Detail, WinoStyle.Caption, WinoStyle.SecondaryText);
        foreach (var label in new[] { name, detail })
        {
            label.LineBreakMode = NSLineBreakMode.TruncatingTail;
            label.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        }

        var texts = WinoLayout.VStack(0, name, detail);
        texts.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var content = item.IsChosen
            ? WinoLayout.HStack(10, picture, texts, new WinoIconView(WinoIconGlyph.Checkmark, 14, WinoStyle.PrimaryText) { Colorful = false })
            : WinoLayout.HStack(10, picture, texts);
        AddSubview(content);
        NSLayoutConstraint.ActivateConstraints(
        [
            HeightAnchor.ConstraintEqualTo((nfloat)RowHeight),
            content.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, 4),
            content.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, -4),
            content.CenterYAnchor.ConstraintEqualTo(CenterYAnchor)
        ]);

        WinoAccessibility.Label(this, item.AutomationName);
        Activated += (_, _) => item.ChooseCommand.Execute(item);
    }

    public override NSView? HitTest(CGPoint point) => base.HitTest(point) is null ? null : this;

    public override void UpdateTrackingAreas()
    {
        base.UpdateTrackingAreas();
        if (_tracking is not null) RemoveTrackingArea(_tracking);
        _tracking = new NSTrackingArea(Bounds, NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.ActiveInKeyWindow | NSTrackingAreaOptions.InVisibleRect, this, null);
        AddTrackingArea(_tracking);
    }

    public override void MouseEntered(NSEvent theEvent)
        => EffectiveAppearance.PerformAsCurrentDrawingAppearance(() => Layer!.BackgroundColor = WinoStyle.SubtleFill.CGColor);

    public override void MouseExited(NSEvent theEvent) => Layer!.BackgroundColor = null;
}

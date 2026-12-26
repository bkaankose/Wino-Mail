using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Extras;

/// <summary>Content of the on-device AI tip: what it does, that the model must be downloaded, the page's button and "Don't ask me again".</summary>
internal sealed class DeviceAiTipViewController : NSViewController
{
    private const double Width = 320;

    private readonly NSButton _dontAsk = NSButton.CreateCheckbox(Translator.OnDeviceAi_Tip_DontAskAgain, () => { });

    public event EventHandler? OpenRequested;
    public event EventHandler? CloseRequested;

    public bool IsDontAskAgain => _dontAsk.State == NSCellStateValue.On;

    private NSButton? _open;
    private NSButton? _close;

#if DEBUG
    internal void Press(string name)
        => (name switch { "open" => _open, "close" => _close, _ => _dontAsk })?.PerformClick(this);
#endif

    public override void LoadView()
    {
        var icon = WinoStyle.SymbolView("apple.intelligence", null, 18, WinoStyle.PrimaryText);
        icon.AccessibilityElement = false;
        var title = WinoStyle.Label(Translator.OnDeviceAi_Tip_Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
        var close = _close = new NSButton
        {
            Title = string.Empty,
            Bordered = false,
            Image = WinoIcons.Image(WinoIconGlyph.Dismiss, 11, WinoStyle.SecondaryText, Translator.Buttons_Close),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ToolTip = Translator.Buttons_Close,
            KeyEquivalent = "\u001b",
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(close, Translator.Buttons_Close);
        WinoLayout.Size(close, 20, 20);
        close.Activated += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        var header = WinoLayout.HStack(8, icon, title, WinoLayout.Spacer(), close);
        header.Alignment = NSLayoutAttribute.CenterY;

        var message = WinoStyle.Label(Translator.OnDeviceAi_Tip_Message, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        _dontAsk.TranslatesAutoresizingMaskIntoConstraints = false;
        var open = _open = new NSButton { Title = Translator.OnDeviceAi_Tip_Open, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        open.Activated += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);

        var stack = WinoLayout.VStack(10, header, message, _dontAsk, open);
        stack.Alignment = NSLayoutAttribute.Leading;
        header.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        message.WidthAnchor.ConstraintEqualTo(stack.WidthAnchor).Active = true;
        message.PreferredMaxLayoutWidth = (nfloat)(Width - 32);

        var root = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        root.WidthAnchor.ConstraintEqualTo((nfloat)Width).Active = true;
        WinoLayout.Fill(stack, root, 14, 16, 16, 16);
        View = root;
        PreferredContentSize = new CGSize(Width, root.FittingSize.Height);
        WinoAccessibility.Label(root, Translator.OnDeviceAi_Tip_Title);
    }

    public override void ViewDidAppear()
    {
        base.ViewDidAppear();
        // The tip takes no focus, so VoiceOver would not notice it.
        NSAccessibility.PostNotification(View, new NSString("AXAnnouncementRequested"),
            NSDictionary.FromObjectAndKey(new NSString($"{Translator.OnDeviceAi_Tip_Title}. {Translator.OnDeviceAi_Tip_Message}"), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
    }
}

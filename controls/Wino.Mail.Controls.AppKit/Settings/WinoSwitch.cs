using AppKit;
using CoreImage;
using Foundation;

namespace Wino.Mail.Controls.AppKit.Settings;

/// <summary>
/// An NSSwitch that looks disabled when it is disabled. macOS keeps the accent colour of a disabled switch that is on,
/// so it reads as active; this one turns grey and pale, and still shows which way it is set.
/// </summary>
public sealed class WinoSwitch : NSSwitch
{
    public WinoSwitch()
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        // Content filters need a layer that draws in this process.
        WantsLayer = true;
        LayerUsesCoreImageFilters = true;
    }

    public override bool Enabled
    {
        get => base.Enabled;
        set
        {
            base.Enabled = value;
            AlphaValue = value ? 1 : 0.5f;
            ContentFilters = value ? [] : [new CIColorControls { Saturation = 0, Brightness = 0, Contrast = 1 }];
        }
    }
}

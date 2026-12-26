using AppKit;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>A status as a colored symbol, or a spinner, with plain text beside it (Windows StatusLabel).</summary>
internal sealed class StatusLabelView : NSStackView
{
    private readonly NSImageView _symbol = WinoStyle.SymbolView("info.circle.fill", null, 13);
    private readonly NSProgressIndicator _spinner = new()
    {
        Style = NSProgressIndicatorStyle.Spinning,
        ControlSize = NSControlSize.Small,
        Indeterminate = true,
        Hidden = true,
        TranslatesAutoresizingMaskIntoConstraints = false
    };
    private readonly NSTextField _text = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.PrimaryText);

    public StatusLabelView(string text = "", StatusTone tone = StatusTone.Neutral)
    {
        TranslatesAutoresizingMaskIntoConstraints = false;
        Orientation = NSUserInterfaceLayoutOrientation.Horizontal;
        Alignment = NSLayoutAttribute.CenterY;
        Spacing = 6;
        WinoLayout.Size(_symbol, 16, 16);
        WinoLayout.Size(_spinner, 14, 14);
        AddArrangedSubview(_symbol);
        AddArrangedSubview(_spinner);
        AddArrangedSubview(_text);
        SetHuggingPriority(751, NSLayoutConstraintOrientation.Horizontal);
        _symbol.AccessibilityElement = false;
        _spinner.AccessibilityElement = false;
        _text.AccessibilityElement = false;
        AccessibilityElement = true;
        AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
        Apply(text, tone);
    }

    public void Apply(string? text, StatusTone tone, bool isBusy = false)
    {
        var (symbol, color) = tone switch
        {
            StatusTone.Accent => ("info.circle.fill", WinoStyle.Accent),
            StatusTone.Caution => ("exclamationmark.triangle.fill", WinoStyle.Caution),
            StatusTone.Critical => ("xmark.circle.fill", WinoStyle.Critical),
            StatusTone.Success => ("checkmark.circle.fill", WinoStyle.Success),
            _ => ("info.circle.fill", WinoStyle.SecondaryText)
        };
        _symbol.Image = WinoStyle.Symbol(symbol, null, 13);
        _symbol.ContentTintColor = color;
        _symbol.Hidden = isBusy;
        _spinner.Hidden = !isBusy;
        if (isBusy) _spinner.StartAnimation(null);
        else _spinner.StopAnimation(null);
        _text.StringValue = text ?? string.Empty;
        AccessibilityLabel = text;
        AccessibilityValue = new Foundation.NSString(text ?? string.Empty);
    }
}

using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.WinUI.Controls;

/// <summary>
/// The keyboard stop of the scheduling timeline. Screen readers see a slider whose value is the chosen time.
/// </summary>
public sealed partial class SchedulingTimelineSurface : ContentControl
{
    private string _valueText = string.Empty;

    public string ValueText
    {
        get => _valueText;
        set
        {
            var previous = _valueText;
            _valueText = value ?? string.Empty;

            if (previous != _valueText && FrameworkElementAutomationPeer.FromElement(this) is { } peer)
                peer.RaisePropertyChangedEvent(ValuePatternIdentifiers.ValueProperty, previous, _valueText);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SchedulingTimelineSurfaceAutomationPeer(this);

    private sealed partial class SchedulingTimelineSurfaceAutomationPeer(SchedulingTimelineSurface owner)
        : FrameworkElementAutomationPeer(owner), IValueProvider
    {
        public bool IsReadOnly => true;
        public string Value => owner.ValueText;

        public void SetValue(string value)
        {
        }

        protected override string GetClassNameCore() => nameof(SchedulingTimelineSurface);

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;

        protected override object? GetPatternCore(PatternInterface patternInterface)
            => patternInterface == PatternInterface.Value ? this : base.GetPatternCore(patternInterface);
    }
}

using System;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace Wino.Mail.Controls.IntelligenceHeader;

/// <summary>The compact card's row button. Screen readers get its open or closed state, not only a name.</summary>
public sealed partial class WinoIntelligenceRowToggleButton : Button
{
    private bool _canExpand;
    private bool _isExpanded;

    internal Action<bool>? ExpandRequested { get; set; }

    internal bool CanExpand => _canExpand;

    internal bool IsExpanded => _isExpanded;

    internal void SetExpandState(bool canExpand, bool isExpanded)
    {
        var oldState = StateOf(_canExpand, _isExpanded);
        _canExpand = canExpand;
        _isExpanded = isExpanded;
        var newState = StateOf(canExpand, isExpanded);
        if (oldState == newState) return;

        if (FrameworkElementAutomationPeer.FromElement(this) is AutomationPeer peer)
            peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, oldState, newState);
    }

    internal static ExpandCollapseState StateOf(bool canExpand, bool isExpanded)
        => !canExpand ? ExpandCollapseState.LeafNode : isExpanded ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    protected override AutomationPeer OnCreateAutomationPeer() => new WinoIntelligenceRowToggleButtonAutomationPeer(this);
}

internal sealed partial class WinoIntelligenceRowToggleButtonAutomationPeer(WinoIntelligenceRowToggleButton owner)
    : ButtonAutomationPeer(owner), IExpandCollapseProvider
{
    public ExpandCollapseState ExpandCollapseState => WinoIntelligenceRowToggleButton.StateOf(owner.CanExpand, owner.IsExpanded);

    public void Expand()
    {
        if (owner.CanExpand && !owner.IsExpanded) owner.ExpandRequested?.Invoke(true);
    }

    public void Collapse()
    {
        if (owner.CanExpand && owner.IsExpanded) owner.ExpandRequested?.Invoke(false);
    }

    protected override object? GetPatternCore(PatternInterface patternInterface)
        => patternInterface == PatternInterface.ExpandCollapse && owner.CanExpand ? this : base.GetPatternCore(patternInterface);
}

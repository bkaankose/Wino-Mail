using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Wino.Mail.Controls.MailListView;

internal sealed partial class WinoMailListViewItemAutomationPeer :
    ListViewItemAutomationPeer,
    IExpandCollapseProvider,
    IInvokeProvider
{
    private readonly WinoMailListViewItem _owner;

    public WinoMailListViewItemAutomationPeer(WinoMailListViewItem owner)
        : base(owner)
    {
        _owner = owner;
    }

    public ExpandCollapseState ExpandCollapseState => _owner.Row switch
    {
        { IsThreadHead: true, IsExpanded: false } => ExpandCollapseState.Collapsed,
        { IsThreadHead: true, IsExpanded: true } => ExpandCollapseState.Expanded,
        _ => ExpandCollapseState.LeafNode,
    };

    public void Collapse()
    {
        if (_owner.Row is { IsThreadHead: true, IsExpanded: true } row)
        {
            _owner.OwnerList?.CollapseThread(row.ThreadKey);
        }
    }

    public void Expand()
    {
        if (_owner.Row is { IsThreadHead: true, IsExpanded: false } row)
        {
            _owner.OwnerList?.ExpandThread(row.ThreadKey);
        }
    }

    public void Invoke()
    {
        if (_owner.Row is { } row)
        {
            _owner.OwnerList?.TryActivateRow(row);
        }
    }

    protected override object? GetPatternCore(PatternInterface patternInterface)
    {
        if (patternInterface == PatternInterface.ExpandCollapse &&
            _owner.Row?.IsThreadHead == true)
        {
            return this;
        }

        // Only while "Enter opens the message text" is in effect; otherwise the row keeps the patterns it had.
        if (patternInterface == PatternInterface.Invoke &&
            _owner.Row is { IsThreadHead: false } &&
            _owner.OwnerList?.IsItemActivationEnabled == true)
        {
            return this;
        }

        return base.GetPatternCore(patternInterface);
    }

    protected override string GetNameCore()
    {
        if (AutomationProperties.GetName(_owner) is { Length: > 0 } name)
        {
            return name;
        }

        if (_owner.Row is { } row)
        {
            _lastRowName = _owner.OwnerList?.GetRowAutomationName(row) ?? row.SourceItem.NameSortKey;
            return _lastRowName;
        }

        // A container that is being recycled or removed has no row; its content would otherwise be read out as the
        // row's type name, so it keeps the name it last had.
        return _lastRowName ?? string.Empty;
    }

    private string? _lastRowName;
}

using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail.Compose;

/// <summary>
/// The organization's footer notice (Windows ComposePage OrganizationFooterInfoBar): says the footer is added when the
/// message is sent, with the footer text as the tooltip. Closing it hides it for this draft.
/// </summary>
internal sealed partial class ComposeView
{
    private WinoInfoBar? _organizationFooterBar;

    partial void InitializeOrganizationFooter()
    {
        var bar = _organizationFooterBar = new WinoInfoBar(WinoInfoBarSeverity.Informational)
        {
            IsClosable = true,
            IsOpen = false,
        };
        bar.Root.SetMarginTop(10);
        bar.Root.SetMarginStart(12);
        bar.Root.SetMarginEnd(12);
        _page.InsertChildAfter(bar.Root, _scheduledSendBar?.Root ?? _syncFailedBar.Root);
        Action<WinoInfoBar, WinoInfoBarCloseReason> closed = (_, _) =>
        {
            if (!IsReleased && ViewModel.DismissOrganizationFooterNoticeCommand.CanExecute(null)) ViewModel.DismissOrganizationFooterNoticeCommand.Execute(null);
        };
        bar.Closed += closed;
        Bindings.Own(new ActionDisposable(() => bar.Closed -= closed));
        Bindings.Own(bar);
        Bind.BindAny(static vm => (vm.HasOrganizationFooterNotice, vm.OrganizationFooterNoticeText, vm.OrganizationFooterText), _ => UpdateOrganizationFooterBar());
    }

    partial void DeactivateOrganizationFooter()
    {
        if (_organizationFooterBar is { } bar && bar.Root.GetParent() is not null) _page.Remove(bar.Root);
        _organizationFooterBar = null;
    }

    private void UpdateOrganizationFooterBar()
    {
        if (IsReleased || _organizationFooterBar is not { } bar) return;
        var vm = ViewModel;
        bar.Message = vm.OrganizationFooterNoticeText;
        bar.Root.SetTooltipText(string.IsNullOrWhiteSpace(vm.OrganizationFooterText) ? null : vm.OrganizationFooterText);
        bar.IsOpen = vm.HasOrganizationFooterNotice;
    }

#if DEBUG
    internal string DebugOrganizationFooter()
        => $"footerBar={_organizationFooterBar?.Describe() ?? "none"} tooltip='{_organizationFooterBar?.Root.GetTooltipText()}'";
#endif
}

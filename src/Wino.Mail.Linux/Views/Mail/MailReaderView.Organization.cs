using Wino.Core.Domain;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The organization's warnings on the open message (Windows MailRenderingPage FlaggedSenderBar, SafetyTipBar and
/// ExternalSenderBar), above the remote-content bars and in the Windows order: a sender the organization flagged (with
/// Report to IT and Block sender), a safety tip, mail from outside the company's domains. None can be closed: a closed bar
/// must not stay closed for the next message. Nothing is built into the body; the renderer is untouched.
/// </summary>
internal sealed partial class MailReaderView
{
    private WinoInfoBar? _flaggedSenderBar;
    private WinoInfoBar? _safetyTipBar;
    private WinoInfoBar? _externalSenderBar;
    private Gtk.Button? _blockFlaggedSender;

    partial void BuildOrganization()
    {
        _flaggedSenderBar = OrganizationBar(WinoInfoBarSeverity.Error, Translator.Business_FlaggedSender_Title);
        var block = _blockFlaggedSender = Gtk.Button.NewWithLabel(Translator.MailOperation_BlockSender);
        block.SetHalign(Gtk.Align.Start);
        WinoA11y.Rename(block, Translator.MailOperation_BlockSender);
        _flaggedSenderBar.Content = block;
        _safetyTipBar = OrganizationBar(WinoInfoBarSeverity.Warning, Translator.Business_SafetyTip_Title);
        _externalSenderBar = OrganizationBar(WinoInfoBarSeverity.Warning, Translator.Business_ExternalSenderTitle);
        var bars = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        bars.Append(_flaggedSenderBar.Root);
        bars.Append(_safetyTipBar.Root);
        bars.Append(_externalSenderBar.Root);
        _organizationSlot.SetChild(bars);
    }

    private WinoInfoBar OrganizationBar(WinoInfoBarSeverity severity, string title)
    {
        var bar = new WinoInfoBar(severity, title, null)
        {
            IsClosable = false,
            IsOpen = false,
        };
        Bindings.Own(bar);
        return bar;
    }

    partial void InitializeOrganization()
    {
        Bind.BindAny(static vm => (vm.IsFlaggedSender, vm.FlaggedSenderText, vm.HasSafetyTip, vm.SafetyTipText, vm.IsExternalSender, vm.ExternalSenderText,
            vm.CanReportToOrganization, vm.CanBlockFlaggedSender), _ => UpdateOrganization());

        Action<WinoInfoBar> report = _ =>
        {
            if (!IsReleased && ViewModel.ReportToOrganizationCommand.CanExecute(null)) Observe(ViewModel.ReportToOrganizationCommand.ExecuteAsync(null));
        };
        foreach (var bar in new[] { _flaggedSenderBar, _safetyTipBar, _externalSenderBar })
        {
            if (bar is null) continue;
            bar.ActionInvoked += report;
            Bindings.Own(new ActionDisposable(() => bar.ActionInvoked -= report));
        }
        if (_blockFlaggedSender is { } block)
        {
            Bindings.Own(GtkSignals.OnClicked(block, () =>
            {
                if (!IsReleased && ViewModel.BlockFlaggedSenderCommand.CanExecute(null)) Observe(ViewModel.BlockFlaggedSenderCommand.ExecuteAsync(null));
            }));
        }
        UpdateOrganization();
#if DEBUG
        WhenDescribing(() => $"organization flagged={_flaggedSenderBar?.Describe()} block={_blockFlaggedSender?.GetVisible() == true} "
            + $"safetyTip={_safetyTipBar?.Describe()} external={_externalSenderBar?.Describe()} visible={_organizationSlot.GetVisible()}");
#endif
    }

    private void UpdateOrganization()
    {
        if (IsReleased) return;
        var vm = ViewModel;
        var reportTitle = vm.CanReportToOrganization ? Translator.MailOperation_ReportToOrganization : null;
        Show(_flaggedSenderBar, vm.IsFlaggedSender, vm.FlaggedSenderText, reportTitle);
        _blockFlaggedSender?.SetVisible(vm.CanBlockFlaggedSender);
        Show(_safetyTipBar, vm.HasSafetyTip, vm.SafetyTipText, reportTitle);
        Show(_externalSenderBar, vm.IsExternalSender, vm.ExternalSenderText, reportTitle);
        _organizationSlot.SetVisible(vm.IsFlaggedSender || vm.HasSafetyTip || vm.IsExternalSender);

        static void Show(WinoInfoBar? bar, bool open, string message, string? actionTitle)
        {
            if (bar is null) return;
            bar.Message = message;
            bar.ActionTitle = actionTitle;
            bar.IsOpen = open;
        }
    }

#if DEBUG
    /// <summary>Clicks a bar's button as the pointer does: report on the first open bar, or block on the flagged sender bar.</summary>
    internal string DebugClickOrganization(string which)
    {
        if (which == "block")
        {
            if (_blockFlaggedSender is not { } block || !block.GetVisible()) return "no block button";
            block.Activate();
            return "block clicked";
        }
        var bar = new[] { _flaggedSenderBar, _safetyTipBar, _externalSenderBar }.FirstOrDefault(bar => bar?.IsOpen == true);
        if (bar is null || Infrastructure.Diagnostics.TriageDebugActions.FindButton(bar.Root, Translator.MailOperation_ReportToOrganization) is not { } button)
            return "no report button";
        button.Activate();
        return "report clicked";
    }

    /// <summary>Opens a link from the open message as a click in the body does.</summary>
    internal void DebugOpenLink(Uri uri, string? text)
    {
        if (!IsReleased) Observe(ViewModel.OpenLinkAsync(uri, text));
    }
#endif
}

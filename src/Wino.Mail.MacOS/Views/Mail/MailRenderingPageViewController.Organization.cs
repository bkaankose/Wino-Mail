using AppKit;
using Wino.Core.Domain;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The reader's Wino Team and Wino Business bars (Windows MailRenderingPage): a sender the organization flagged
/// (Report to IT, Block sender), one safety tip about the sender, and mail from outside the company (Report to IT).
/// They sit with the privacy bars, are never closable and follow the opened message. Personal users never see them:
/// the ViewModel only raises them for a member of an active organization.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private WinoInfoBar _flaggedBar = null!;
    private WinoInfoBar _safetyTipBar = null!;
    private WinoInfoBar _externalBar = null!;
    private NSButton _flaggedReport = null!;
    private NSButton _flaggedBlock = null!;
    private NSStackView _organizationBars = null!;

    private NSStackView BuildOrganizationBars()
    {
        _flaggedReport = new NSButton { Title = Translator.MailOperation_ReportToOrganization, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _flaggedReport.Activated += (_, _) => Observe(ViewModel.ReportToOrganizationCommand.ExecuteAsync(null));
        _flaggedBlock = new NSButton { Title = Translator.MailOperation_BlockSender, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        _flaggedBlock.Activated += (_, _) => Observe(ViewModel.BlockFlaggedSenderCommand.ExecuteAsync(null));
        _flaggedBar = new WinoInfoBar(WinoInfoBarSeverity.Error, Translator.Business_FlaggedSender_Title, null)
        {
            IsClosable = false,
            Hidden = true,
            Content = WinoLayout.HStack(8, _flaggedReport, _flaggedBlock)
        };

        _safetyTipBar = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.Business_SafetyTip_Title, null) { IsClosable = false, Hidden = true };
        _externalBar = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.Business_ExternalSenderTitle, null) { IsClosable = false, Hidden = true };
        foreach (var bar in new[] { _safetyTipBar, _externalBar })
            bar.ActionInvoked += (_, _) => Observe(ViewModel.ReportToOrganizationCommand.ExecuteAsync(null));

        _organizationBars = WinoLayout.VStack(8, _flaggedBar, _safetyTipBar, _externalBar);
        _organizationBars.Alignment = NSLayoutAttribute.Leading;
        _organizationBars.DetachesHiddenViews = true;
        _organizationBars.Hidden = true;
        foreach (var bar in new[] { _flaggedBar, _safetyTipBar, _externalBar })
            bar.WidthAnchor.ConstraintEqualTo(_organizationBars.WidthAnchor).Active = true;
        return _organizationBars;
    }

    private void BindOrganization()
    {
        foreach (var property in new[]
        {
            nameof(ViewModel.IsFlaggedSender), nameof(ViewModel.FlaggedSenderText), nameof(ViewModel.CanBlockFlaggedSender),
            nameof(ViewModel.HasSafetyTip), nameof(ViewModel.SafetyTipText), nameof(ViewModel.IsExternalSender),
            nameof(ViewModel.ExternalSenderText), nameof(ViewModel.CanReportToOrganization)
        })
        {
            Bind(property, _ => 0, _ => UpdateOrganization());
        }
#if DEBUG
        // "reader-org" prints the organization bars; "reader-report" runs Report to IT as the bar's button does.
        Infrastructure.MacDebugBridge.Register("reader-org", _ => Task.FromResult(
            $"flagged={!_flaggedBar.Hidden} '{_flaggedBar.Message}' block={!_flaggedBlock.Hidden} tip={!_safetyTipBar.Hidden} '{_safetyTipBar.Message}' " +
            $"external={!_externalBar.Hidden} '{_externalBar.Message}' report={ViewModel.CanReportToOrganization}"));
        Infrastructure.MacDebugBridge.Register("reader-report", args =>
        {
            _ = ViewModel.ReportToOrganizationCommand.ExecuteAsync(null);
            return Task.FromResult("ok");
        });
#endif
    }

    private void UpdateOrganization()
    {
        var vm = ViewModel;
        var report = vm.CanReportToOrganization ? Translator.MailOperation_ReportToOrganization : null;
        _flaggedBar.Message = vm.FlaggedSenderText;
        _flaggedBar.Hidden = !vm.IsFlaggedSender;
        _flaggedReport.Hidden = !vm.CanReportToOrganization;
        _flaggedBlock.Hidden = !vm.CanBlockFlaggedSender;
        _flaggedBar.Content!.Hidden = _flaggedReport.Hidden && _flaggedBlock.Hidden;
        _safetyTipBar.Message = vm.SafetyTipText;
        _safetyTipBar.ActionTitle = report;
        _safetyTipBar.Hidden = !vm.HasSafetyTip;
        _externalBar.Message = vm.ExternalSenderText;
        _externalBar.ActionTitle = report;
        _externalBar.Hidden = !vm.IsExternalSender;
        _organizationBars.Hidden = _flaggedBar.Hidden && _safetyTipBar.Hidden && _externalBar.Hidden;
    }
}

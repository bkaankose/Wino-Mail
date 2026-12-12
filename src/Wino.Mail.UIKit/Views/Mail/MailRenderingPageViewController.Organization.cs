using UIKit;
using Wino.Core.Domain;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// Wino Team and Wino Business warnings under the reader header (Windows MailRenderingPage FlaggedSenderBar, SafetyTipBar
/// and ExternalSenderBar): a sender the organization flagged (with Block sender), the strongest safety tip, and mail from
/// outside the company. Each offers "Report to IT" while the organization takes reports. They are hints; nothing here
/// moves or blocks mail by itself.
/// </summary>
public sealed partial class MailRenderingPageViewController
{
    private WinoInfoBar _flaggedSenderBar = null!;
    private WinoInfoBar _safetyTipBar = null!;
    private WinoInfoBar _externalSenderBar = null!;
    private UIButton _blockFlaggedSender = null!;
    private UIStackView _organizationBars = null!;

    private UIStackView BuildOrganizationBars()
    {
        // Not closable: a closed warning must not stay closed for the next message.
        _flaggedSenderBar = new WinoInfoBar(WinoInfoBarSeverity.Error, Translator.Business_FlaggedSender_Title, null) { IsClosable = false, Hidden = true };
        _flaggedSenderBar.AccessibilityIdentifier = "FlaggedSenderBar";
        _blockFlaggedSender = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, HorizontalAlignment = UIControlContentHorizontalAlignment.Leading };
        var block = UIButtonConfiguration.PlainButtonConfiguration;
        block.Title = Translator.MailOperation_BlockSender;
        block.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        block.BaseForegroundColor = WinoStyle.Critical;
        _blockFlaggedSender.Configuration = block;
        _blockFlaggedSender.AccessibilityIdentifier = "FlaggedSenderBlockButton";
        _blockFlaggedSender.PrimaryActionTriggered += (_, _) => Observe(ViewModel.BlockFlaggedSenderCommand.ExecuteAsync(null));
        _flaggedSenderBar.Content = WinoLayout.HStack(0, _blockFlaggedSender, WinoLayout.Spacer());

        _safetyTipBar = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.Business_SafetyTip_Title, null) { IsClosable = false, Hidden = true };
        _safetyTipBar.AccessibilityIdentifier = "SafetyTipBar";
        _externalSenderBar = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.Business_ExternalSenderTitle, null) { IsClosable = false, Hidden = true };
        _externalSenderBar.AccessibilityIdentifier = "ExternalSenderBar";
        foreach (var bar in new[] { _flaggedSenderBar, _safetyTipBar, _externalSenderBar })
            bar.ActionInvoked += (_, _) => Observe(ViewModel.ReportToOrganizationCommand.ExecuteAsync(null));

        _organizationBars = WinoLayout.VStack(8, _flaggedSenderBar, _safetyTipBar, _externalSenderBar);
        _organizationBars.Alignment = UIStackViewAlignment.Fill;
        _organizationBars.Hidden = true;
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
    }

    private void UpdateOrganization()
    {
        var vm = ViewModel;
        var report = vm.CanReportToOrganization ? Translator.MailOperation_ReportToOrganization : null;

        _flaggedSenderBar.Message = vm.FlaggedSenderText;
        _flaggedSenderBar.Hidden = !vm.IsFlaggedSender;
        _flaggedSenderBar.ActionTitle = report;
        _blockFlaggedSender.Hidden = !vm.CanBlockFlaggedSender;
        _flaggedSenderBar.Content!.Hidden = !vm.CanBlockFlaggedSender;

        _safetyTipBar.Message = vm.SafetyTipText;
        _safetyTipBar.Hidden = !vm.HasSafetyTip;
        _safetyTipBar.ActionTitle = report;

        _externalSenderBar.Message = vm.ExternalSenderText;
        _externalSenderBar.Hidden = !vm.IsExternalSender;
        _externalSenderBar.ActionTitle = report;

        _organizationBars.Hidden = !(vm.IsFlaggedSender || vm.HasSafetyTip || vm.IsExternalSender);
    }
}

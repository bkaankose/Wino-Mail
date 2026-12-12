using UIKit;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Mail;

/// <summary>
/// Windows ComposeOrganizationFooterInfoBar: the user's organization adds a footer to this message when it is sent (to
/// every message, or only when it leaves the company). The footer itself is not in the editor; closing the bar hides it
/// for this draft.
/// </summary>
public sealed partial class ComposePageViewController
{
    private UIView BuildOrganizationFooterBar()
    {
        var bar = new WinoInfoBar(WinoInfoBarSeverity.Informational) { IsClosable = true, AccessibilityIdentifier = "ComposeOrganizationFooterInfoBar" };
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        bar.TranslatesAutoresizingMaskIntoConstraints = false;
        WinoLayout.Fill(bar, host, 10, 12, 4, 12);
        bar.Closed += (_, _) => { if (ViewModel.DismissOrganizationFooterNoticeCommand.CanExecute(null)) ViewModel.DismissOrganizationFooterNoticeCommand.Execute(null); };
        void Update()
        {
            bar.Message = ViewModel.OrganizationFooterNoticeText;
            host.Hidden = !ViewModel.HasOrganizationFooterNotice;
            if (!host.Hidden) bar.Hidden = false;
        }
        Bind(nameof(ViewModel.HasOrganizationFooterNotice), vm => vm.HasOrganizationFooterNotice, _ => Update());
        Bind(nameof(ViewModel.OrganizationFooterNoticeText), vm => vm.OrganizationFooterNoticeText, _ => Update());
        return host;
    }
}

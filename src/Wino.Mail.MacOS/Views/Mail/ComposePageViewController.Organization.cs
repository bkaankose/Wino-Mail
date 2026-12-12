using AppKit;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// The organization's mail footer (Windows ComposeOrganizationFooterInfoBar): an informational line saying the footer
/// is added when the message is sent, with the footer text as its tooltip. The footer itself is added at send time by
/// the shared ViewModel; the bar only tells the user.
/// </summary>
public sealed partial class ComposePageViewController
{
    private NSView BuildOrganizationFooterNotice()
    {
        var bar = new WinoInfoBar(WinoInfoBarSeverity.Informational, null, null)
        {
            TranslatesAutoresizingMaskIntoConstraints = false,
            IsClosable = false
        };
        var host = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(bar, host, 10, 12, 0, 12);
        Bind(nameof(ViewModel.OrganizationFooterNoticeText), static vm => vm.OrganizationFooterNoticeText, text => bar.Message = text);
        Bind(nameof(ViewModel.OrganizationFooterText), static vm => vm.OrganizationFooterText, text => bar.ToolTip = string.IsNullOrWhiteSpace(text) ? null : text);
        Bind(nameof(ViewModel.HasOrganizationFooterNotice), static vm => vm.HasOrganizationFooterNotice, visible => host.Hidden = !visible);
        return host;
    }
}

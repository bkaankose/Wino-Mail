using Android.Views;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Android.Infrastructure;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Mail.Compose;

/// <summary>
/// Wino Team and Wino Business (Windows OrganizationFooterInfoBar): the organization adds its footer when the message is
/// sent; it is not in the editor. The bar can be closed for this message.
/// </summary>
public sealed partial class ComposeFragment
{
    private void BuildOrganizationFooter(View view, ComposePageViewModel viewModel, IDispatcher dispatcher)
    {
        if (view.FindViewById<WinoInfoBar>(Resource.Id.compose_organization_footer) is not { } bar) return;
        bar.Severity = WinoInfoBarSeverity.Informational;
        bar.IsClosable = true;
        EventHandler<WinoInfoBarClosedEventArgs> closed = (_, _) =>
        {
            if (viewModel.DismissOrganizationFooterNoticeCommand.CanExecute(null)) viewModel.DismissOrganizationFooterNoticeCommand.Execute(null);
        };
        bar.Closed += closed;
        Bindings.Own(new ActionDisposable(() => bar.Closed -= closed));
        Bind(viewModel, dispatcher, nameof(viewModel.OrganizationFooterNoticeText), vm => vm.OrganizationFooterNoticeText, text => bar.Message = text);
        Bind(viewModel, dispatcher, nameof(viewModel.HasOrganizationFooterNotice), vm => vm.HasOrganizationFooterNotice, open => bar.IsOpen = open);
    }
}

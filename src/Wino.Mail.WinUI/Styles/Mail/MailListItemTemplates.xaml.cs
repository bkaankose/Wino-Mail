using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Wino.Mail.Controls.Core;
using Wino.Mail.Controls.MailListView;
using Wino.Mail.WinUI.Views.Mail;
using WinRT;

namespace Wino.Mail.WinUI.Styles.Mail;

/// <summary>
/// Mail row body templates shared by the mail list and the Settings message list preview.
/// Connects the subject expander to its containing mail row.
/// </summary>
public sealed partial class MailListItemTemplates
{
    public MailListItemTemplates()
    {
        InitializeComponent();
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void ThreadSenderTextLoaded(object sender, RoutedEventArgs e)
    {
        Wino.Mail.WinUI.Helpers.MailRowSender.ApplyFrom((DependencyObject)sender);
        Wino.Mail.WinUI.Helpers.MailRowConversation.ApplyFrom((DependencyObject)sender);
    }

    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    private void ThreadChevronLoaded(object sender, RoutedEventArgs e)
    {
        var presenter = (ContentPresenter)sender;
        presenter.Content = null;
        presenter.Visibility = Visibility.Collapsed;

        // The container knows its row before the row body gets a data context, which is still null here for
        // rows realized outside the viewport. The shared body also appears in Settings, where there is no container.
        for (var parent = VisualTreeHelper.GetParent(presenter); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is WinoMailListViewItem container)
            {
                if (container.Row is { Kind: MailListRowKind.ThreadHead } row)
                {
                    presenter.Content = row;
                    presenter.Visibility = Visibility.Visible;
                }

                return;
            }
        }
    }

    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    private void ThreadChevronUnloaded(object sender, RoutedEventArgs e)
    {
        var presenter = (ContentPresenter)sender;

        // WinUI can raise Unloaded after the Loaded of a quick re-insert; the row is on screen again then.
        if (presenter.IsLoaded) return;

        presenter.Content = null;
        presenter.Visibility = Visibility.Collapsed;
    }

    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private void ThreadChevronPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        for (var parent = VisualTreeHelper.GetParent((DependencyObject)sender); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is MailListPage page)
            {
                page.ThreadExpanderPointerPressed(sender, e);
                return;
            }
        }
    }
}

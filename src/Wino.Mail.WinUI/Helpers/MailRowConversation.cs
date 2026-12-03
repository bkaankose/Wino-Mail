using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace Wino.Mail.WinUI.Helpers;

/// <summary>
/// Carries what only a conversation child row shows (the folder of a mail from another folder) into the shared
/// row body. The head and the first child share one mail item, so this cannot live on the item: the row template
/// sets it on the body presenter, as <see cref="MailRowSender"/> does.
/// </summary>
public static class MailRowConversation
{
    // Attached properties require static accessors, which the instance dependency-property
    // generator does not support. The empty default keeps rows that show nothing from running the callback.
    public static readonly DependencyProperty FolderTextProperty = DependencyProperty.RegisterAttached(
        "FolderText", typeof(string), typeof(MailRowConversation), new PropertyMetadata(string.Empty, OnValueChanged));

    public static string GetFolderText(DependencyObject element) => (string)element.GetValue(FolderTextProperty);

    public static void SetFolderText(DependencyObject element, string value) => element.SetValue(FolderTextProperty, value);

    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    private static void OnValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not ContentPresenter presenter) return;

        presenter.Loaded -= OnPresenterLoaded;
        presenter.Loaded += OnPresenterLoaded;
        Apply(presenter);
    }

    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    private static void OnPresenterLoaded(object sender, RoutedEventArgs args) => Apply((ContentPresenter)sender);

    /// <summary>Applies the values of the nearest body presenter above a body element that was just created.</summary>
    [DynamicWindowsRuntimeCast(typeof(ContentPresenter))]
    public static void ApplyFrom(DependencyObject bodyElement)
    {
        for (var parent = VisualTreeHelper.GetParent(bodyElement); parent != null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is ContentPresenter presenter)
            {
                // A new body shows no folder, so only a row that has one needs the lookup.
                if (!string.IsNullOrEmpty(GetFolderText(presenter)))
                {
                    Apply(presenter);
                }

                return;
            }
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(TextBlock))]
    private static void Apply(ContentPresenter presenter)
    {
        if (VisualTreeHelper.GetChildrenCount(presenter) == 0 ||
            VisualTreeHelper.GetChild(presenter, 0) is not FrameworkElement body)
        {
            return;
        }

        if (body.FindName("ConversationFolderText") is TextBlock folderText)
        {
            var folder = GetFolderText(presenter);
            folderText.Text = folder;
            folderText.Visibility = string.IsNullOrEmpty(folder) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}

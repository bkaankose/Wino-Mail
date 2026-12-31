using Microsoft.UI.Xaml;
using Windows.UI.ViewManagement;

namespace Wino.Mail.WinUI.Views.Settings;

public sealed partial class ContactsPage
{
    /// <summary>From this width a list row has columns for the contact information and the categories.</summary>
    private const double MediumListMinWidth = 720;

    /// <summary>From this width a list row also has a column for the company.</summary>
    private const double WideListMinWidth = 1040;

    private readonly UISettings _uiSettings = new();
    private string _contactsListState = string.Empty;

    private void ContactsListView_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyContactsListState();

    private void ApplyContactsListState()
    {
        var state = (ContactsListView.ActualWidth / _uiSettings.TextScaleFactor) switch
        {
            >= WideListMinWidth => "WideListState",
            >= MediumListMinWidth => "MediumListState",
            _ => "NarrowListState"
        };

        if (state != _contactsListState && VisualStateManager.GoToState(this, state, false))
            _contactsListState = state;
    }
}

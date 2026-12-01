using UIKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// A detail page of a Settings page that has no route of its own (Quiet hours, New mail, a notification account). Its
/// content is built by the owning page with the owning page's view model; the bindings it created live in
/// <see cref="_scope"/> and are released when the page is popped.
/// </summary>
public sealed class SettingsSubPageViewController : UIViewController
{
    private readonly UIView _content;
    private readonly BindingScope _scope;

    public SettingsSubPageViewController(string title, UIView content, BindingScope scope)
    {
        Title = title;
        _content = content;
        _scope = scope;
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
    }

    public override void LoadView()
    {
        (View, _) = SettingsPageScrollView.Create(_content);
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        SettingsSheetChrome.Install(NavigationController);
    }

    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        if (IsMovingFromParentViewController) _scope.Dispose();
    }
}

using Android.Content;
using Android.Views;
using Android.Widget;
using Wino.Presentation.Android;

namespace Wino.Mail.Controls.Android.MailList;

/// <summary>
/// The mail list date group header (UIKit <c>WinoMailGroupHeaderView</c>; canvas Material pass Inbox "Today"): a Material 3
/// list subheader, label-large in the primary (accent) colour without a fill.
/// </summary>
public static class WinoMailGroupHeaderView
{
    /// <summary>A new header strip from <c>wino_mail_group_header.xml</c>.</summary>
    public static TextView Create(Context context, ViewGroup? parent)
    {
        var view = LayoutInflater.From(context)?.Inflate(Resource.Layout.wino_mail_group_header, parent, false) as TextView
            ?? throw new InvalidOperationException("wino_mail_group_header.xml did not inflate to a TextView.");
        RefreshTheme(view);
        return view;
    }

    /// <summary>
    /// A header strip with a text button at its trailing edge (the Windows Back from snooze header with Hide): the
    /// title from <c>wino_mail_group_header.xml</c> fills the row and the button keeps a 48 dp touch target.
    /// </summary>
    public static (LinearLayout Root, TextView Title, Google.Android.Material.Button.MaterialButton Action) CreateWithAction(Context context, ViewGroup? parent)
    {
        var root = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        root.SetGravity(GravityFlags.CenterVertical);
        root.LayoutParameters = new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        var title = Create(context, root);
        root.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var action = new Google.Android.Material.Button.MaterialButton(context, null, Resource.Attribute.borderlessButtonStyle);
        action.SetMinimumHeight(WinoUnits.Dp(context, 48));
        action.SetTextColor(WinoColors.AccentText(context));
        root.AddView(action, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            MarginEnd = WinoUnits.Dp(context, 8)
        });
        return (root, title, action);
    }

    /// <summary>Re-applies the primary colour (accent or theme change).</summary>
    public static void RefreshTheme(TextView view) => view.SetTextColor(WinoColors.AccentText(view.RequireContext()));
}

using Android.Content;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Wino.Core.Domain;
using Wino.Presentation.Android;

namespace Wino.Mail.Controls.Android.Settings;

/// <summary>
/// The live preview of a mail row on the Message List page (design MessageList, Android): a sample sender, time, subject
/// and preview line. Its sender picture and preview line follow the page's two switches.
/// </summary>
public sealed class WinoSettingsMailPreview : LinearLayout
{
    private readonly View _picture;
    private readonly TextView _preview;

    public WinoSettingsMailPreview(Context context) : base(context)
    {
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.Top);
        WinoTokens.Pad(this, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_m, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_m);
        var surface = new GradientDrawable();
        surface.SetColor(WinoTokens.Color(context, Resource.Color.md_group));
        surface.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_radius_small));
        Background = surface;

        int size = WinoTokens.Px(context, Resource.Dimension.wino_size_control);
        _picture = new View(context);
        var circle = new GradientDrawable();
        circle.SetShape(ShapeType.Oval);
        circle.SetColor(WinoTokens.Color(context, Resource.Color.md_primary_container));
        _picture.Background = circle;
        AddView(_picture, new LayoutParams(size, size));

        var texts = new LinearLayout(context) { Orientation = Orientation.Vertical };
        var header = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        var sender = WinoTokens.Style(new TextView(context) { Text = "Ada Lovelace" }, WinoTextStyle.ItemTitle);
        sender.SetMaxLines(1);
        header.AddView(sender, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        header.AddView(WinoTokens.Style(new TextView(context) { Text = "09:41" }, WinoTextStyle.Caption));
        texts.AddView(header);
        texts.AddView(WinoTokens.Style(new TextView(context) { Text = Translator.Mobile_MessageList_PreviewSubject }, WinoTextStyle.SettingsRowValue));
        _preview = WinoTokens.Style(new TextView(context) { Text = Translator.Mobile_MessageList_PreviewSample }, WinoTextStyle.Description);
        _preview.SetMaxLines(2);
        texts.AddView(_preview);
        AddView(texts, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1) { MarginStart = WinoTokens.Px(context, Resource.Dimension.wino_space_l) });
    }

    public void ShowPicture(bool show) => _picture.Visibility = show ? ViewStates.Visible : ViewStates.Invisible;

    public void ShowPreview(bool show) => _preview.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
}

using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Dialog;
using Wino.Core.Domain;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Infrastructure;

public sealed partial class AndroidDialogService
{
    private const string ProductHuntPostcardAsset = "ProductHunt/Postcard.png";

    /// <summary>The Product Hunt launch postcard over the message (Windows ProductHuntLaunchDialog). Back or Close dismisses it.</summary>
    public Task<bool?> ShowProductHuntLaunchAsync()
        => PresentAsync<bool?>((activity, completion) =>
        {
            var body = Body(activity);
            if (Postcard(activity) is { } picture)
            {
                var image = new ImageView(activity) { ImportantForAccessibility = ImportantForAccessibility.No };
                image.SetAdjustViewBounds(true);
                image.SetScaleType(ImageView.ScaleType.FitCenter);
                image.SetImageBitmap(picture);
                body.AddView(image, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(activity, 16) });
            }
            var text = WinoTokens.Style(new TextView(activity)
            {
                Text = string.Join("\n\n", Translator.ProductHuntLaunch_Message, Translator.ProductHuntLaunch_Story, Translator.ProductHuntLaunch_Signature)
            }, WinoTextStyle.Body);
            text.SetTextColor(WinoColors.SecondaryText(activity));
            body.AddView(text);
            // Large text: the message scrolls inside half the screen, so the stacked buttons stay on screen.
            var scroll = new CappedScrollView(activity, (activity.Resources?.DisplayMetrics?.HeightPixels ?? 0) / 2);
            scroll.AddView(body);

            var dialog = new MaterialAlertDialogBuilder(activity)
                .SetTitle(Translator.ProductHuntLaunch_Title)
                .SetView(scroll)
                .SetPositiveButton(Translator.ProductHuntLaunch_Open, (_, _) => completion.TrySetResult(true))
                .SetNegativeButton(Translator.Buttons_Close, (_, _) => completion.TrySetResult(false))
                .Create();
            dialog.DismissEvent += (_, _) => completion.TrySetResult(false);
            return dialog;
        }, null);

    private sealed class CappedScrollView(Context context, int maxHeight) : ScrollView(context)
    {
        protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
        {
            if (maxHeight > 0)
            {
                int size = MeasureSpec.GetSize(heightMeasureSpec);
                int limit = MeasureSpec.GetMode(heightMeasureSpec) == MeasureSpecMode.Unspecified ? maxHeight : Math.Min(size, maxHeight);
                heightMeasureSpec = MeasureSpec.MakeMeasureSpec(limit, MeasureSpecMode.AtMost);
            }
            base.OnMeasure(widthMeasureSpec, heightMeasureSpec);
        }
    }

    private static Bitmap? Postcard(Context context)
    {
        try
        {
            if (context.Assets is not { } assets) return null;
            using var stream = assets.Open(ProductHuntPostcardAsset);
            return BitmapFactory.DecodeStream(stream);
        }
        catch (Java.IO.IOException exception)
        {
            Serilog.Log.Warning(exception, "The Product Hunt postcard could not be read.");
            return null;
        }
    }
}

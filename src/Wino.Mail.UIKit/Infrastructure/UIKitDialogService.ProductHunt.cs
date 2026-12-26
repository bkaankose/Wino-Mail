using UIKit;
using Wino.Core.Domain;
using Wino.Mail.UIKit.Views.Dialogs;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Infrastructure;

/// <summary>The Product Hunt launch postcard (Windows ProductHuntLaunchDialog).</summary>
public sealed partial class UIKitDialogService
{
    /// <summary>A sheet with the postcard over the message: Open Product Hunt, or Close and a swipe down close it.</summary>
    public Task<bool?> ShowProductHuntLaunchAsync()
        => PresentAsync<bool?>(async presenter =>
        {
            var form = new FormSheet(string.Empty, null, Translator.ProductHuntLaunch_Open) { PrefersLargeDetent = true };
            if (form.Controller.NavigationItem.LeftBarButtonItem is { } close) close.Title = Translator.Buttons_Close;

            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "ProductHunt", "Postcard.png");
            if (UIImage.FromFile(path) is { } image)
            {
                var picture = new UIImageView(image)
                {
                    ContentMode = UIViewContentMode.ScaleAspectFit,
                    TranslatesAutoresizingMaskIntoConstraints = false,
                    IsAccessibilityElement = false
                };
                picture.HeightAnchor.ConstraintEqualTo(picture.WidthAnchor, image.Size.Height / image.Size.Width).Active = true;
                form.AddRow(null, picture);
            }

            var heading = WinoStyle.Label(Translator.ProductHuntLaunch_Title, WinoStyle.Heading, WinoStyle.PrimaryText, 0);
            heading.AccessibilityTraits = UIAccessibilityTrait.Header;
            var message = WinoStyle.Label(string.Join("\n\n", Translator.ProductHuntLaunch_Message, Translator.ProductHuntLaunch_Story, Translator.ProductHuntLaunch_Signature),
                WinoStyle.Subheadline, WinoStyle.SecondaryText, 0);
            var text = WinoLayout.VStack(WinoStyle.Space2, heading, message);
            text.Alignment = UIStackViewAlignment.Fill;
            form.AddRow(null, text);
            return await form.PresentAsync(presenter);
        }, null);
}

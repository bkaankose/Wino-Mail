using Wino.Core.Domain;
using Wino.Mail.Linux.Views.Dialogs;

namespace Wino.Mail.Linux.Infrastructure;

internal sealed partial class GtkDialogService
{
    /// <summary>True for Open Product Hunt, false for Close or Escape, null when no window could show it.</summary>
    public async Task<bool?> ShowProductHuntLaunchAsync()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "ProductHunt", "Postcard.png");
        var postcard = await Task.Run(() => ThemeImaging.DecodeToFit(path, 1040, 452));
        var answer = await PresentAsync(owner =>
        {
            var picture = Gtk.Picture.New();
            picture.AccessibleRole = Gtk.AccessibleRole.Presentation;
            picture.SetCanShrink(true);
            picture.SetSizeRequest(260, 113);
            if (postcard is not null) picture.SetPaintable(ThemeImaging.ToTexture(postcard));
            return AlertPresenter.PresentAsync(owner, new AlertRequest(
                Translator.ProductHuntLaunch_Title,
                string.Join("\n\n", Translator.ProductHuntLaunch_Message, Translator.ProductHuntLaunch_Story, Translator.ProductHuntLaunch_Signature),
                [
                    new AlertResponse(Cancel, Translator.Buttons_Close),
                    new AlertResponse(Primary, Translator.ProductHuntLaunch_Open, Adw.ResponseAppearance.Suggested),
                ])
            {
                CloseResponse = Cancel,
                DefaultResponse = Primary,
                ExtraChild = picture,
                PreferWideLayout = true,
            });
        }, NoWindow);
        return answer switch
        {
            NoWindow => null,
            Primary => true,
            _ => false
        };
    }
}

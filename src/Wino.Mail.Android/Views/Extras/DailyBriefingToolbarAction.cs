using Android.Views;
using Google.Android.Material.AppBar;
using Microsoft.Extensions.DependencyInjection;
using Wino.Mail.Android.Infrastructure;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Presentation.Android;
using Wino.Presentation.Bindings;

namespace Wino.Mail.Android.Views.Extras;

/// <summary>
/// The Daily briefing action of a mode's top app bar (Windows title-bar button, shown in every mode): visible while the
/// shared entitlement rule offers the briefing, with the unseen dot (Windows DailyBriefingUnseenBadge). The sheet belongs
/// to the page it was opened over, so it closes when that page's view goes away (Windows closes it on a mode switch).
/// </summary>
internal static class DailyBriefingToolbarAction
{
    public const int ItemId = 0x5742;

    /// <summary>Adds the action to <paramref name="menu"/>; call again after the page clears its menu.</summary>
    public static void Add(IMenu menu, int order = 0)
        => menu.Add(0, ItemId, order, Translator.DailyBriefing_Menu)?.SetShowAsAction(ShowAsAction.Always);

    /// <summary>Follows the presenter's state for the toolbar's action and opens the sheet when it is tapped.</summary>
    public static void Attach(MaterialToolbar toolbar, BindingScope bindings, Func<bool> compact)
    {
        var presenter = MainApplication.Services?.GetService<AndroidDailyBriefingPresenter>();
        EventHandler<AndroidX.AppCompat.Widget.Toolbar.MenuItemClickEventArgs> clicked = (_, args) =>
        {
            if (args.Item?.ItemId == ItemId && toolbar.Context is { } context) presenter?.Show(context, compact());
        };
        toolbar.MenuItemClick += clicked;
        if (presenter is null)
        {
            Update(toolbar, null);
            bindings.Own(new ActionDisposable(() => toolbar.MenuItemClick -= clicked));
            return;
        }
        EventHandler changed = (_, _) => Update(toolbar, presenter);
        presenter.StateChanged += changed;
        bindings.Own(new ActionDisposable(() =>
        {
            toolbar.MenuItemClick -= clicked;
            presenter.StateChanged -= changed;
            presenter.Close();
        }));
        Update(toolbar, presenter);
    }

    /// <summary>Shows the action while the briefing is available, with the unseen dot.</summary>
    public static void Update(MaterialToolbar toolbar, AndroidDailyBriefingPresenter? presenter)
    {
        if (toolbar.Menu?.FindItem(ItemId) is not { } item || toolbar.Context is not { } context) return;
        bool available = presenter?.IsAvailable == true;
        item.SetVisible(available);
        if (!available) return;
        var glyph = WinoIcons.Drawable(context, WinoIconGlyph.WeatherSunny, WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph), WinoColors.SecondaryText(context));
        if (presenter?.HasUnseenItems == true)
        {
            var dot = new global::Android.Graphics.Drawables.GradientDrawable();
            dot.SetShape(global::Android.Graphics.Drawables.ShapeType.Oval);
            dot.SetColor(WinoColors.Accent(context));
            int size = WinoTokens.Px(context, Resource.Dimension.wino_m3_briefing_new_dot);
            dot.SetSize(size, size);
            var layers = new global::Android.Graphics.Drawables.LayerDrawable([glyph, dot]);
            int offset = glyph.IntrinsicWidth - size;
            layers.SetLayerInset(1, offset, 0, 0, offset);
            item.SetIcon(layers);
            AndroidX.Core.View.MenuItemCompat.SetContentDescription(item, Translator.DailyBriefing_Menu + ", " + Translator.DailyBriefing_New);
        }
        else
        {
            item.SetIcon(glyph);
            AndroidX.Core.View.MenuItemCompat.SetContentDescription(item, Translator.DailyBriefing_Menu);
        }
    }
}

using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// The one window that sells Wino Plus, Wino Pro and the Pro upgrade: the account limit, both plans side by side, or one
/// product. <see cref="WinoPurchaseViewModel"/> decides everything it shows; "Compare with Wino Pro" turns the account
/// limit into the plans in the same window.
/// </summary>
internal sealed class PurchaseDialog
{
    public const int CompactWidth = 440;
    private const int PlansWidth = 620;
    private const int MinimumCardWidth = 240;

    private readonly WinoPurchaseViewModel _viewModel;
    private readonly PurchaseDialogFrame _frame;
    private readonly GtkBinder<WinoPurchaseViewModel> _bind;
    private readonly Adw.Bin _offer = Adw.Bin.New();
    private Gtk.CheckButton? _plusCard;
    private Gtk.CheckButton? _proCard;
    private BindingScope? _offerScope;

    private PurchaseDialog(WinoPurchaseViewModel viewModel, IDispatcher dispatcher)
    {
        _viewModel = viewModel;
        _frame = new PurchaseDialogFrame(viewModel.IsPlans ? PlansWidth : CompactWidth);
        _bind = new GtkBinder<WinoPurchaseViewModel>(viewModel, _frame.Own(new BindingScope()), dispatcher,
            static exception => Serilog.Log.Error(exception, "The purchase window could not be updated."));

        var tiles = PurchaseDialogFrame.Tiles(viewModel.AccountTiles, PurchaseDialogFrame.GlyphTile(WinoIconGlyph.Add, "add"));
        tiles.SetMarginBottom(6);
        var title = PurchaseDialogFrame.Text(string.Empty, "title-2");
        var message = PurchaseDialogFrame.Text(viewModel.LimitMessage);
        _bind.BindVisible(tiles, nameof(viewModel.IsAccountLimit), static vm => vm.IsAccountLimit);
        _bind.BindVisible(message, nameof(viewModel.IsAccountLimit), static vm => vm.IsAccountLimit);
        _bind.Bind(nameof(viewModel.Title), static vm => vm.Title, text =>
        {
            title.SetText(text);
            _frame.Dialog.SetTitle(text);
        });

        _frame.Body.Append(tiles);
        _frame.Body.Append(title);
        _frame.Body.Append(message);
        _frame.Body.Append(_offer);
        _frame.Body.Append(PaymentRows());
        _frame.Body.Append(CompareLink());

        _bind.Bind(nameof(viewModel.View), static vm => vm.View, ShowView);
        _bind.Bind(nameof(viewModel.PrimaryButtonText), static vm => vm.PrimaryButtonText, text => _frame.SetButtons(text, Translator.Buttons_NotNow));
        // The view model reports the button text last, after everything that can change the height.
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(viewModel.PrimaryButtonText)) _frame.FitHeight();
        };
        if (SelectedCard() is { } card) _frame.Dialog.SetFocus(card);
    }

    /// <summary>Main thread only. Null when the user closed the window without a choice.</summary>
    public static async Task<WinoPurchaseChoice?> ShowAsync(Gtk.Widget owner, WinoPurchaseOffer offer, IDispatcher dispatcher)
    {
        using var viewModel = new WinoPurchaseViewModel(offer);
        var dialog = new PurchaseDialog(viewModel, dispatcher);
        var answer = dialog._frame.PresentAsync(owner);
        _ = LoadAsync(viewModel);
        return await answer ? viewModel.Choice : null;
    }

    private static async Task LoadAsync(WinoPurchaseViewModel viewModel)
    {
        try { await viewModel.LoadAsync(); }
        catch (Exception exception) { Serilog.Log.Error(exception, "The purchase window could not load its channels and prices."); }
    }

    private void ShowView(WinoPurchaseView view)
    {
        _offerScope?.Dispose();
        var bind = _bind.Child();
        _offerScope = bind.Scope;
        _offer.SetChild(view switch
        {
            WinoPurchaseView.Plans => Plans(bind),
            WinoPurchaseView.SingleOffer => SingleOffer(bind),
            _ => OfferRow(bind)
        });
        if (view != WinoPurchaseView.Plans || !_frame.Dialog.GetMapped()) return;

        _frame.Dialog.SetContentWidth(PlansWidth);
        SelectedCard()?.GrabFocus();
    }

    private Gtk.CheckButton? SelectedCard() => _viewModel.Pro.IsSelected ? _proCard : _plusCard;

    /// <summary>What the user gets on the left and what it costs on the right, between two hairlines.</summary>
    private Gtk.Box OfferRow(GtkBinder<WinoPurchaseViewModel> bind)
    {
        var item = _viewModel.SelectedItem;
        var what = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        what.SetHexpand(true);
        what.SetValign(Gtk.Align.Center);
        what.Append(PurchaseDialogFrame.Text(item.Title, "heading"));
        what.Append(PurchaseDialogFrame.Text(item.Subtitle, "caption", "dim-label"));

        var price = PriceLabel(bind.For(item), "title-2");
        price.SetXalign(1);
        var caption = PurchaseDialogFrame.Text(item.PriceCaption, "caption", "dim-label");
        caption.SetXalign(1);
        caption.SetJustify(Gtk.Justification.Right);
        var cost = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        cost.SetValign(Gtk.Align.Center);
        cost.Append(price);
        cost.Append(caption);

        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 18);
        row.AddCssClass("wino-purchase-offer");
        row.Append(what);
        row.Append(cost);
        return row;
    }

    private Gtk.Box SingleOffer(GtkBinder<WinoPurchaseViewModel> bind)
    {
        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        content.Append(OfferRow(bind));
        AppendDetails(content, _viewModel.SelectedItem);
        return content;
    }

    private Adw.WrapBox Plans(GtkBinder<WinoPurchaseViewModel> bind)
    {
        _plusCard = PlanCard(bind.For(_viewModel.Plus), _viewModel.SelectPlus);
        _proCard = PlanCard(bind.For(_viewModel.Pro), _viewModel.SelectPro);
        _proCard.SetGroup(_plusCard);
        SelectedCard()?.SetActive(true);

        // Side by side while both minimum widths fit, below each other on a narrow tile.
        var cards = Adw.WrapBox.New();
        cards.SetChildSpacing(12);
        cards.SetLineSpacing(12);
        cards.SetWrapPolicy(Adw.WrapPolicy.Minimum);
        cards.SetJustify(Adw.JustifyMode.Fill);
        cards.SetJustifyLastLine(true);
        cards.SetLineHomogeneous(false);
        cards.Append(_plusCard);
        cards.Append(_proCard);
        return cards;
    }

    /// <summary>A radio button that looks like a card: GTK gives the group its arrow keys, its mark and its role.</summary>
    private static Gtk.CheckButton PlanCard(GtkBinder<WinoPurchaseProductViewModel> bind, Action select)
    {
        var item = bind.Source;
        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        content.SetHexpand(true);
        content.Append(PurchaseDialogFrame.Text(item.Title, "heading"));
        content.Append(PurchaseDialogFrame.Text(item.Subtitle, "caption", "dim-label"));
        var cost = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        cost.SetMarginTop(4);
        cost.SetMarginBottom(6);
        cost.Append(PriceLabel(bind, "title-2"));
        cost.Append(PurchaseDialogFrame.Text(item.PriceCaption, "caption", "dim-label"));
        content.Append(cost);
        AppendDetails(content, item);

        var card = Gtk.CheckButton.New();
        card.AddCssClass("wino-purchase-card");
        card.SetSizeRequest(MinimumCardWidth, -1);
        card.SetChild(content);
        card.GetFirstChild()?.SetValign(Gtk.Align.Start);
        bind.Bind(nameof(item.AccessibleName), static product => product.AccessibleName, name => WinoA11y.Rename(card, name));
        bind.Bind(nameof(item.IsSelected), static product => product.IsSelected, selected =>
        {
            if (selected) card.AddCssClass("selected");
            else card.RemoveCssClass("selected");
            if (selected && !card.GetActive()) card.SetActive(true);
        });
        bind.Scope.Own(GtkSignals.OnToggled(card, () =>
        {
            if (card.GetActive() && !item.IsSelected) select();
        }));
        return card;
    }

    /// <summary>An unknown price is an empty line, so nothing moves when it arrives.</summary>
    private static Gtk.Label PriceLabel(GtkBinder<WinoPurchaseProductViewModel> bind, string cssClass)
    {
        var label = PurchaseDialogFrame.Text(string.Empty, cssClass);
        bind.BindText(label, nameof(bind.Source.Price), static product => product.Price);
        return label;
    }

    private static void AppendDetails(Gtk.Box content, WinoPurchaseProductViewModel item)
    {
        foreach (var feature in item.Features)
        {
            var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 14);
            check.AddCssClass("success");
            check.SetValign(Gtk.Align.Start);
            check.SetMarginTop(2);
            var text = PurchaseDialogFrame.Text(feature);
            text.SetHexpand(true);
            var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            line.Append(check);
            line.Append(text);
            content.Append(line);
        }
        if (item.HasNote) content.Append(PurchaseDialogFrame.Text(item.Note, "caption", "dim-label"));
    }

    private Gtk.Box PaymentRows()
    {
        var caption = PurchaseDialogFrame.Text(Translator.WinoPurchase_PayWith);
        caption.SetHexpand(true);
        var picker = Gtk.DropDown.NewFromStrings([]);
        picker.SetValign(Gtk.Align.Center);
        WinoA11y.Label(picker, Translator.WinoPurchase_PayWith);
        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        row.Append(caption);
        row.Append(picker);

        var filling = false;
        void Select(int index)
        {
            if (picker.GetSelected() != (uint)index) picker.SetSelected((uint)index);
        }
        _bind.Bind(nameof(_viewModel.ChannelNames), static vm => vm.ChannelNames, names =>
        {
            filling = true;
            try
            {
                picker.SetModel(Gtk.StringList.New(names));
                Select(_viewModel.SelectedChannelIndex);
            }
            finally { filling = false; }
        });
        _bind.Bind(nameof(_viewModel.SelectedChannelIndex), static vm => vm.SelectedChannelIndex, Select);
        _bind.Scope.Own(GtkSignals.OnNotify(picker, "selected", () =>
        {
            if (!filling && picker.GetSelected() < _viewModel.Channels.Length) _viewModel.SelectedChannelIndex = (int)picker.GetSelected();
        }));
        _bind.BindVisible(row, nameof(_viewModel.IsChannelListVisible), static vm => vm.IsChannelListVisible);

        var stripeOnly = PurchaseDialogFrame.Text(Translator.WinoPurchase_StripeOnly, "caption", "dim-label");
        _bind.BindVisible(stripeOnly, nameof(_viewModel.IsStripeOnly), static vm => vm.IsStripeOnly);
        var priceNote = PurchaseDialogFrame.Text(Translator.WinoPurchase_StripePriceNote, "caption", "dim-label");
        _bind.BindVisible(priceNote, nameof(_viewModel.IsStripeSelected), static vm => vm.IsStripeSelected);

        var rows = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        rows.Append(row);
        rows.Append(stripeOnly);
        rows.Append(priceNote);
        return rows;
    }

    private Gtk.Button CompareLink()
    {
        var link = Gtk.Button.NewWithLabel(Translator.WinoPurchase_Limit_Compare);
        link.AddCssClass("flat");
        link.AddCssClass("accent");
        link.AddCssClass("wino-purchase-link");
        link.SetHalign(Gtk.Align.Start);
        if (link.GetChild() is Gtk.Label label) label.SetWrap(true);
        _bind.BindVisible(link, nameof(_viewModel.IsAccountLimit), static vm => vm.IsAccountLimit);
        _bind.Scope.Own(GtkSignals.OnClicked(link, () => _viewModel.ComparePlansCommand.Execute(null)));
        return link;
    }
}

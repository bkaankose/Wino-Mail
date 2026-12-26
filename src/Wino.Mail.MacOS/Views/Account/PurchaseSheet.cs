using System.ComponentModel;
using AppKit;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.AppKit.Extras;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.AppKit;
using WinoSettingsStyle = Wino.Mail.Controls.AppKit.Settings.WinoSettingsStyle;

namespace Wino.Mail.MacOS.Views.Account;

/// <summary>
/// The purchase window (Windows PurchaseDialog) as a sheet: the account limit, both plans side by side, or one product.
/// <see cref="WinoPurchaseViewModel"/> decides every text, price and channel; the account limit's link turns the same
/// sheet into the wider plans view. Not now and Escape return null.
/// </summary>
internal sealed class PurchaseSheet : WinoAccountSheet<WinoPurchaseChoice>
{
    private const double OfferWidth = 440;
    private const double PlansWidth = 620;
    private const double HorizontalInsets = 48;
    private const double CardSpacing = 12;
    private const double CardInset = 16;

    private readonly WinoPurchaseViewModel _viewModel;
    private readonly NSStackView _content = WinoLayout.VStack(16);
    private readonly NSStackView _payment = WinoLayout.VStack(8);
    private readonly NSStackView _channelRow;
    private readonly NSPopUpButton _channels;
    private readonly NSTextField _stripeOnly;
    private readonly NSTextField _stripeNote;
    private readonly List<PlanCard> _cards = [];
    private OfferRow? _offerRow;

    public PurchaseSheet(WinoPurchaseViewModel viewModel) : base(OfferWidth)
    {
        _viewModel = viewModel;
        Sheet.AutorecalculatesKeyViewLoop = true;

        _channels = new NSPopUpButton { TranslatesAutoresizingMaskIntoConstraints = false };
        _channels.WidthAnchor.ConstraintGreaterThanOrEqualTo(200).Active = true;
        WinoAccessibility.Label(_channels, Translator.WinoPurchase_PayWith);
        _channels.Activated += (_, _) => _viewModel.SelectedChannelIndex = (int)_channels.IndexOfSelectedItem;
        var payWith = WinoStyle.Label(Translator.WinoPurchase_PayWith, WinoStyle.Body, WinoStyle.PrimaryText, 0);
        payWith.AccessibilityElement = false;
        _channelRow = WinoLayout.HStack(16, payWith, WinoLayout.Spacer(), _channels);
        _stripeOnly = WinoStyle.Label(Translator.WinoPurchase_StripeOnly, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        _stripeNote = WinoStyle.Label(Translator.WinoPurchase_StripePriceNote, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
        foreach (var row in (NSView[])[_channelRow, _stripeOnly, _stripeNote])
        {
            _payment.AddArrangedSubview(row);
            row.WidthAnchor.ConstraintEqualTo(_payment.WidthAnchor).Active = true;
        }
        AddRow(_content);

        Secondary.Title = Translator.Buttons_NotNow;
        Primary.BezelColor = WinoStyle.Accent;
        ShowView();
        ShowChannels();
        Primary.Title = _viewModel.PrimaryButtonText;

        _viewModel.PropertyChanged += ViewModelChanged;
        foreach (var product in Products) product.PropertyChanged += ProductChanged;
    }

    private WinoPurchaseProductViewModel[] Products => [_viewModel.Plus, _viewModel.Pro, _viewModel.Upgrade];

    private double ContentWidth => Width - HorizontalInsets;

    protected override NSView? InitialResponder => SelectedCard;

    private PlanCard? SelectedCard => _cards.FirstOrDefault(card => card.Product.IsSelected);

    protected override Task PrimaryAsync()
    {
        Finish(_viewModel.Choice);
        return Task.CompletedTask;
    }

    protected override void Opened()
    {
#if DEBUG
        DebugCurrent = this;
#endif
        _ = _viewModel.LoadAsync();
    }

    protected override void Closed()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        _viewModel.PropertyChanged -= ViewModelChanged;
        foreach (var product in Products) product.PropertyChanged -= ProductChanged;
        _viewModel.Dispose();
    }

#if DEBUG
    internal static PurchaseSheet? DebugCurrent { get; private set; }

    internal WinoPurchaseViewModel DebugViewModel => _viewModel;

    internal NSWindow DebugWindow => Sheet;
#endif

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(WinoPurchaseViewModel.View):
                ShowView();
                Resize();
                if (SelectedCard is { } card) Sheet.MakeFirstResponder(card);
                break;
            case nameof(WinoPurchaseViewModel.Channels):
                ShowChannels();
                Resize();
                break;
            case nameof(WinoPurchaseViewModel.SelectedChannelIndex):
                ShowSelectedChannel();
                Resize();
                break;
            case nameof(WinoPurchaseViewModel.PrimaryButtonText):
                Primary.Title = _viewModel.PrimaryButtonText;
                break;
        }
    }

    private void ProductChanged(object? sender, PropertyChangedEventArgs args)
    {
        _offerRow?.Refresh();
        foreach (var card in _cards) card.Refresh();
    }

    private void ShowView()
    {
        foreach (var view in _content.ArrangedSubviews) view.RemoveFromSuperview();
        _cards.Clear();
        _offerRow = null;
        Width = _viewModel.IsPlans ? PlansWidth : OfferWidth;
        Sheet.Title = _viewModel.Title;
        _stripeOnly.PreferredMaxLayoutWidth = _stripeNote.PreferredMaxLayoutWidth = (nfloat)ContentWidth;

        if (_viewModel.IsAccountLimit) _content.AddArrangedSubview(PurchaseTiles.Row(_viewModel.AccountTiles, isPurchased: false));

        var heading = WinoLayout.VStack(4, PurchaseTiles.Text(_viewModel.Title, WinoStyle.Heading, WinoStyle.PrimaryText, ContentWidth));
        if (_viewModel.IsAccountLimit)
            heading.AddArrangedSubview(PurchaseTiles.Text(_viewModel.LimitMessage, WinoStyle.Body, WinoStyle.SecondaryText, ContentWidth));
        AddContent(heading);

        if (_viewModel.IsPlans)
        {
            AddContent(PlanCards());
        }
        else
        {
            _offerRow = new OfferRow(_viewModel.SelectedItem, ContentWidth);
            AddContent(_offerRow);
        }

        if (_viewModel.IsSingleOffer)
        {
            var features = PurchaseTiles.Features(_viewModel.SelectedItem.Features, ContentWidth);
            if (_viewModel.SelectedItem.HasNote)
                features.AddArrangedSubview(PurchaseTiles.Text(_viewModel.SelectedItem.Note, WinoStyle.Caption, WinoStyle.SecondaryText, ContentWidth));
            AddContent(features);
        }

        AddContent(_payment);
        if (_viewModel.IsAccountLimit)
        {
            var compare = Link(Translator.WinoPurchase_Limit_Compare, () => _viewModel.ComparePlansCommand.Execute(null));
            compare.SetValueForKey(new NSString("PurchaseSheetCompareButton"), new NSString("accessibilityIdentifier"));
            _content.AddArrangedSubview(compare);
        }
        ShowSelectedChannel();
    }

    private void AddContent(NSView view)
    {
        _content.AddArrangedSubview(view);
        view.WidthAnchor.ConstraintEqualTo(_content.WidthAnchor).Active = true;
    }

    private NSView PlanCards()
    {
        var cardWidth = (ContentWidth - CardSpacing) / 2;
        var plus = new PlanCard(_viewModel.Plus, cardWidth) { AccessibilityIdentifier = "PurchaseSheetPlusCard" };
        var pro = new PlanCard(_viewModel.Pro, cardWidth) { AccessibilityIdentifier = "PurchaseSheetProCard" };
        plus.Clicked += (_, _) => _viewModel.SelectPlus();
        pro.Clicked += (_, _) => _viewModel.SelectPro();
        plus.MoveRequested += (_, _) => MoveTo(pro);
        pro.MoveRequested += (_, _) => MoveTo(plus);
        _cards.AddRange([plus, pro]);

        var group = WinoLayout.HStack(CardSpacing, plus, pro);
        group.Alignment = NSLayoutAttribute.Top;
        group.Distribution = NSStackViewDistribution.FillEqually;
        pro.HeightAnchor.ConstraintEqualTo(plus.HeightAnchor).Active = true;
        group.AccessibilityElement = true;
        group.AccessibilityRole = NSAccessibilityRoles.RadioGroupRole;
        WinoAccessibility.Label(group, _viewModel.Title);
        return group;
    }

    private void MoveTo(PlanCard card)
    {
        if (ReferenceEquals(card.Product, _viewModel.Pro)) _viewModel.SelectPro(); else _viewModel.SelectPlus();
        Sheet.MakeFirstResponder(card);
    }

    private void ShowChannels()
    {
        _channels.RemoveAllItems();
        _channels.AddItems(_viewModel.ChannelNames);
        ShowSelectedChannel();
    }

    private void ShowSelectedChannel()
    {
        if (_viewModel.SelectedChannelIndex >= 0 && _viewModel.SelectedChannelIndex < _channels.ItemCount) _channels.SelectItem(_viewModel.SelectedChannelIndex);
        _channelRow.Hidden = !_viewModel.IsChannelListVisible;
        _stripeOnly.Hidden = !_viewModel.IsStripeOnly;
        _stripeNote.Hidden = !_viewModel.IsStripeSelected;
        _payment.Hidden = _channelRow.Hidden && _stripeOnly.Hidden && _stripeNote.Hidden;
    }

    private static NSTextField PriceLabel(double height)
    {
        var label = WinoStyle.Label(null, NSFont.SystemFontOfSize(20, NSFontWeight.Semibold), WinoStyle.PrimaryText);
        label.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)height).Active = true;
        label.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
        label.SetContentHuggingPriorityForOrientation(750, NSLayoutConstraintOrientation.Horizontal);
        return label;
    }

    /// <summary>The product and its price between two hairlines. The price's height is kept free until the price arrives.</summary>
    private sealed class OfferRow : NSView
    {
        private readonly WinoPurchaseProductViewModel _product;
        private readonly double _width;
        private readonly NSTextField _title, _subtitle, _price;
        private readonly NSStackView _priceColumn;

        public OfferRow(WinoPurchaseProductViewModel product, double width)
        {
            _product = product;
            _width = width;
            TranslatesAutoresizingMaskIntoConstraints = false;

            _title = WinoStyle.Label(product.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
            _subtitle = WinoStyle.Label(product.Subtitle, WinoStyle.Caption, WinoStyle.SecondaryText, 0);
            var text = WinoLayout.VStack(2, _title, _subtitle);
            text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);

            _price = PriceLabel(24);
            _price.SetValueForKey(new NSString("PurchaseSheetPrice"), new NSString("accessibilityIdentifier"));
            var caption = WinoStyle.Label(product.PriceCaption, WinoStyle.Caption, WinoStyle.SecondaryText);
            caption.SetContentCompressionResistancePriority(1000, NSLayoutConstraintOrientation.Horizontal);
            _priceColumn = WinoLayout.VStack(0, _price, caption);
            _priceColumn.Alignment = NSLayoutAttribute.Trailing;
            _priceColumn.SetHuggingPriority(750, NSLayoutConstraintOrientation.Horizontal);

            var row = WinoLayout.HStack(16, text, _priceColumn);
            WinoLayout.Fill(row, this, 12, 0, 12, 0);
            foreach (var isTop in (bool[])[true, false])
            {
                var line = new WinoSeparator();
                AddSubview(line);
                NSLayoutConstraint.ActivateConstraints(
                [
                    line.LeadingAnchor.ConstraintEqualTo(LeadingAnchor),
                    line.TrailingAnchor.ConstraintEqualTo(TrailingAnchor),
                    isTop ? line.TopAnchor.ConstraintEqualTo(TopAnchor) : line.BottomAnchor.ConstraintEqualTo(BottomAnchor)
                ]);
            }
            Refresh();
        }

        public void Refresh()
        {
            _price.StringValue = _product.Price;
            _price.AccessibilityElement = _product.HasPrice;
            _title.PreferredMaxLayoutWidth = _subtitle.PreferredMaxLayoutWidth = (nfloat)(_width - 16) - _priceColumn.FittingSize.Width;
        }
    }

    /// <summary>One plan as a radio button: the whole card and Space select, the arrow keys move to the other card.</summary>
    private sealed class PlanCard : WinoPressableView
    {
        private readonly NSTextField _price;
        private readonly WinoSurfaceView _mark = new() { CornerRadius = 9, AccessibilityElement = false };

        public PlanCard(WinoPurchaseProductViewModel product, double width)
        {
            Product = product;
            CornerRadius = WinoStyle.ControlRadius;
            var textWidth = width - CardInset * 2;

            WinoLayout.Size(_mark, 18, 18);
            var name = WinoLayout.VStack(2,
                PurchaseTiles.Text(product.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, textWidth - 28),
                PurchaseTiles.Text(product.Subtitle, WinoStyle.Caption, WinoStyle.SecondaryText, textWidth - 28));
            _price = PriceLabel(24);
            var price = WinoLayout.VStack(0, _price, PurchaseTiles.Text(product.PriceCaption, WinoStyle.Caption, WinoStyle.SecondaryText, textWidth));
            var body = WinoLayout.VStack(12, name, price, PurchaseTiles.Features(product.Features, textWidth));
            if (product.HasNote) body.AddArrangedSubview(PurchaseTiles.Text(product.Note, WinoStyle.Caption, WinoStyle.SecondaryText, textWidth));
            AddSubview(body);
            AddSubview(_mark);

            var bottom = body.BottomAnchor.ConstraintEqualTo(BottomAnchor, (nfloat)(-CardInset));
            bottom.Priority = 1;
            body.SetHuggingPriority(750, NSLayoutConstraintOrientation.Vertical);
            NSLayoutConstraint.ActivateConstraints(
            [
                body.TopAnchor.ConstraintEqualTo(TopAnchor, (nfloat)CardInset),
                body.LeadingAnchor.ConstraintEqualTo(LeadingAnchor, (nfloat)CardInset),
                body.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, (nfloat)(-CardInset)),
                body.BottomAnchor.ConstraintLessThanOrEqualTo(BottomAnchor, (nfloat)(-CardInset)),
                bottom,
                _mark.TopAnchor.ConstraintEqualTo(TopAnchor, (nfloat)CardInset),
                _mark.TrailingAnchor.ConstraintEqualTo(TrailingAnchor, (nfloat)(-CardInset))
            ]);

            AccessibilityRole = NSAccessibilityRoles.RadioButtonRole;
            AccessibilityChildren = [];
            Refresh();
        }

        public WinoPurchaseProductViewModel Product { get; }

        public event EventHandler? MoveRequested;

        public void Refresh()
        {
            _price.StringValue = Product.Price;
            Fill = Product.IsSelected ? WinoStyle.Accent.ColorWithAlphaComponent(0.08f) : WinoSettingsStyle.CardFill;
            Stroke = Product.IsSelected ? WinoStyle.Accent : WinoSettingsStyle.CardStroke;
            StrokeWidth = Product.IsSelected ? 2 : 1;
            _mark.Stroke = Product.IsSelected ? WinoStyle.Accent : WinoStyle.TertiaryText;
            _mark.StrokeWidth = Product.IsSelected ? 5.5 : 1;
            AccessibilityLabel = Product.AccessibleName;
            AccessibilityValue = new NSNumber(Product.IsSelected ? 1 : 0);
        }

        public override bool AcceptsFirstResponder() => Enabled;

        public override void KeyDown(NSEvent theEvent)
        {
            if (theEvent.KeyCode is >= 123 and <= 126)
            {
                MoveRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            // WinoPressableView presses on Return; here Return belongs to the sheet's default button.
            if (theEvent.CharactersIgnoringModifiers is "\r" or "\u0003")
            {
                NextResponder?.KeyDown(theEvent);
                return;
            }
            base.KeyDown(theEvent);
        }

        protected override void OnPressedChanged() { }
    }
}

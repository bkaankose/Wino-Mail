using System.ComponentModel;
using Foundation;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.UIKit.Extras;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels.Common;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Account;

/// <summary>
/// The purchase window (Windows PurchaseDialog, the Mac PurchaseSheet): the account limit, both plans, or one product.
/// <see cref="WinoPurchaseViewModel"/> decides every text, price and channel; the account limit's link turns the same
/// sheet into the plans view. The plans stack on iPhone and sit side by side when the sheet is wide enough. Not now,
/// Escape and swiping the sheet away return null.
/// </summary>
internal sealed class PurchaseSheet
{
    private const double OfferPadWidth = 480;
    private const double PlansPadWidth = 660;
    private const double SideBySideWidth = 560;

    private readonly TaskCompletionSource<WinoPurchaseChoice?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly WinoPurchaseViewModel _viewModel;
    private readonly PurchaseSheetHost _host;
    private readonly UIStackView _content = WinoLayout.VStack(20);
    private readonly UIStackView _payment = WinoLayout.VStack(8);
    private readonly UIStackView _channelRow;
    private readonly UIButton _channels;
    private readonly UILabel _stripeOnly;
    private readonly UILabel _stripeNote;
    private readonly List<PlanCard> _cards = [];
    private UIStackView? _cardStack;
    private OfferRow? _offerRow;
    private double _width;
    private bool _finished;

    public PurchaseSheet(WinoPurchaseViewModel viewModel)
    {
        _viewModel = viewModel;
        _content.Alignment = UIStackViewAlignment.Fill;
        _payment.Alignment = UIStackViewAlignment.Fill;

        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Indicator = UIButtonConfigurationIndicator.Popup;
        configuration.TitleLineBreakMode = UILineBreakMode.TailTruncation;
        _channels = new UIButton { Configuration = configuration, ShowsMenuAsPrimaryAction = true, TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityIdentifier = "PurchaseSheetChannels" };
        _channels.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        WinoLayout.Priorities(_channels, UILayoutConstraintAxis.Horizontal, 750, 750);
        var payWith = WinoStyle.Label(Translator.WinoPurchase_PayWith, WinoStyle.Subheadline, WinoStyle.PrimaryText, 0);
        payWith.IsAccessibilityElement = false;
        WinoLayout.Priorities(payWith, UILayoutConstraintAxis.Horizontal, 1, 745);
        _channelRow = WinoLayout.HStack(12, payWith, _channels);
        _stripeOnly = WinoStyle.Label(Translator.WinoPurchase_StripeOnly, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _stripeNote = WinoStyle.Label(Translator.WinoPurchase_StripePriceNote, WinoStyle.Description, WinoStyle.SecondaryText, 0);
        _payment.AddArrangedSubview(_channelRow);
        _payment.AddArrangedSubview(_stripeOnly);
        _payment.AddArrangedSubview(_stripeNote);

        _host = new PurchaseSheetHost(_content, () => Finish(_viewModel.Choice, dismiss: true), dismiss => Finish(null, dismiss),
            _viewModel.IsPlans ? PlansPadWidth : OfferPadWidth) { WidthChanged = ApplyWidth };
        PurchaseSheetHost.SetTitle(_host.Primary, _viewModel.PrimaryButtonText);
        PurchaseSheetHost.SetTitle(_host.Secondary, Translator.Buttons_NotNow);
        ShowView();
    }

    private WinoPurchaseProductViewModel[] Products => [_viewModel.Plus, _viewModel.Pro, _viewModel.Upgrade];

    public Task<WinoPurchaseChoice?> PresentAsync(UIViewController presenter)
    {
        _viewModel.PropertyChanged += ViewModelChanged;
        foreach (var product in Products) product.PropertyChanged += ProductChanged;
#if DEBUG
        DebugCurrent = this;
#endif
        _host.Present(presenter);
        _ = _viewModel.LoadAsync();
        return _completion.Task;
    }

#if DEBUG
    internal static PurchaseSheet? DebugCurrent { get; private set; }

    internal WinoPurchaseViewModel DebugViewModel => _viewModel;
#endif

    private void Finish(WinoPurchaseChoice? choice, bool dismiss)
    {
        if (_finished) return;
        _finished = true;
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        _viewModel.PropertyChanged -= ViewModelChanged;
        foreach (var product in Products) product.PropertyChanged -= ProductChanged;
        _viewModel.Dispose();
        if (dismiss) _host.DismissViewController(true, () => _completion.TrySetResult(choice));
        else _completion.TrySetResult(choice);
    }

    private void ViewModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        switch (args.PropertyName)
        {
            case nameof(WinoPurchaseViewModel.View):
                ShowView();
                _host.ContentChanged(PlansPadWidth);
                UIAccessibility.PostNotification(UIAccessibilityPostNotification.ScreenChanged, _content);
                break;
            case nameof(WinoPurchaseViewModel.Channels):
            case nameof(WinoPurchaseViewModel.SelectedChannelIndex):
                ShowPayment();
                _host.ContentChanged();
                break;
            case nameof(WinoPurchaseViewModel.PrimaryButtonText):
                PurchaseSheetHost.SetTitle(_host.Primary, _viewModel.PrimaryButtonText);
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
        _cardStack = null;
        _offerRow = null;

        if (_viewModel.IsAccountLimit) _content.AddArrangedSubview(PurchaseTiles.Row(_viewModel.AccountTiles, isPurchased: false));
        _content.AddArrangedSubview(PurchaseTiles.Heading(_viewModel.Title, _viewModel.IsAccountLimit ? _viewModel.LimitMessage : null));

        if (_viewModel.IsPlans)
        {
            AddPlanCards();
        }
        else
        {
            _offerRow = new OfferRow(_viewModel.SelectedItem);
            _content.AddArrangedSubview(_offerRow);
        }

        if (_viewModel.IsSingleOffer)
        {
            _content.AddArrangedSubview(PurchaseTiles.Features(_viewModel.SelectedItem.Features));
            if (_viewModel.SelectedItem.HasNote)
                _content.AddArrangedSubview(WinoStyle.Label(_viewModel.SelectedItem.Note, WinoStyle.Description, WinoStyle.SecondaryText, 0));
        }

        _content.AddArrangedSubview(_payment);
        if (_viewModel.IsAccountLimit) _content.AddArrangedSubview(CompareButton());
        _host.ArrowPressed = _viewModel.IsPlans ? SelectOther : null;
        ShowPayment();
    }

    private UIView CompareButton()
    {
        var compare = new UIButton(UIButtonType.System) { TranslatesAutoresizingMaskIntoConstraints = false, AccessibilityIdentifier = "PurchaseSheetCompareButton" };
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Title = Translator.WinoPurchase_Limit_Compare;
        configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
        configuration.BaseForegroundColor = WinoStyle.Accent;
        compare.Configuration = configuration;
        compare.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoStyle.MinimumHitTarget).Active = true;
        compare.PrimaryActionTriggered += (_, _) => _viewModel.ComparePlansCommand.Execute(null);
        return WinoLayout.HStack(0, compare, WinoLayout.Spacer());
    }

    private void AddPlanCards()
    {
        var plus = new PlanCard(_viewModel.Plus) { AccessibilityIdentifier = "PurchaseSheetPlusCard" };
        var pro = new PlanCard(_viewModel.Pro) { AccessibilityIdentifier = "PurchaseSheetProCard" };
        plus.Clicked += (_, _) => _viewModel.SelectPlus();
        pro.Clicked += (_, _) => _viewModel.SelectPro();
        _cards.AddRange([plus, pro]);
        _cardStack = WinoLayout.VStack(12, plus, pro);
        _cardStack.Alignment = UIStackViewAlignment.Fill;
        _cardStack.SetValueForKey(new NSNumber((long)UIAccessibilityContainerType.SemanticGroup), new NSString("accessibilityContainerType"));
        _cardStack.AccessibilityLabel = _viewModel.Title;
        _content.AddArrangedSubview(_cardStack);
        ApplyWidth(_width);
    }

    private void SelectOther()
    {
        if (_viewModel.Plus.IsSelected) _viewModel.SelectPro(); else _viewModel.SelectPlus();
    }

    private void ApplyWidth(double width)
    {
        _width = width;
        if (_cardStack is not { } stack) return;
        var isWide = width >= SideBySideWidth;
        var axis = isWide ? UILayoutConstraintAxis.Horizontal : UILayoutConstraintAxis.Vertical;
        if (stack.Axis == axis) return;
        stack.Axis = axis;
        stack.Distribution = isWide ? UIStackViewDistribution.FillEqually : UIStackViewDistribution.Fill;
    }

    private void ShowPayment()
    {
        var names = _viewModel.ChannelNames;
        var selected = _viewModel.SelectedChannelIndex;
        _channels.Menu = UIMenu.Create([.. names.Select((name, index) =>
        {
            var action = UIAction.Create(name, null, null, _ => _viewModel.SelectedChannelIndex = index);
            action.State = index == selected ? UIMenuElementState.On : UIMenuElementState.Off;
            return (UIMenuElement)action;
        })]);
        var name = selected >= 0 && selected < names.Length ? names[selected] : string.Empty;
        PurchaseSheetHost.SetTitle(_channels, name);
        _channels.AccessibilityLabel = Translator.WinoPurchase_PayWith;
        _channels.AccessibilityValue = name;

        _channelRow.Hidden = !_viewModel.IsChannelListVisible;
        _stripeOnly.Hidden = !_viewModel.IsStripeOnly;
        _stripeNote.Hidden = !_viewModel.IsStripeSelected;
        _payment.Hidden = _channelRow.Hidden && _stripeOnly.Hidden && _stripeNote.Hidden;
    }

    private static UILabel PriceLabel()
    {
        var label = WinoStyle.Label(null, WinoStyle.Scaled(22, UIFontWeight.Semibold), WinoStyle.PrimaryText);
        label.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)Math.Ceiling(label.Font.LineHeight)).Active = true;
        return label;
    }

    /// <summary>The product and its price between two hairlines. The price's height is kept free until the price arrives.</summary>
    private sealed class OfferRow : UIView
    {
        private readonly WinoPurchaseProductViewModel _product;
        private readonly UILabel _price = PriceLabel();

        public OfferRow(WinoPurchaseProductViewModel product)
        {
            _product = product;
            var title = WinoStyle.Label(product.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0);
            var subtitle = WinoStyle.Label(product.Subtitle, WinoStyle.Description, WinoStyle.SecondaryText, 0);
            var text = WinoLayout.VStack(2, title, subtitle);
            text.Alignment = UIStackViewAlignment.Fill;
            foreach (var label in (UILabel[])[title, subtitle]) WinoLayout.Priorities(label, UILayoutConstraintAxis.Horizontal, 1, 250);

            var caption = WinoStyle.Label(product.PriceCaption, WinoStyle.Description, WinoStyle.SecondaryText);
            foreach (var label in (UILabel[])[_price, caption]) WinoLayout.Priorities(label, UILayoutConstraintAxis.Horizontal, 750, 751);
            var price = WinoLayout.VStack(0, _price, caption);
            price.Alignment = UIStackViewAlignment.Trailing;

            WinoLayout.Fill(WinoLayout.HStack(16, text, price), this, 14, 0, 14, 0);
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
            _price.Text = _product.Price;
            _price.IsAccessibilityElement = _product.HasPrice;
        }
    }

    /// <summary>One plan as a single-choice card: a tap anywhere on it selects.</summary>
    private sealed class PlanCard : WinoPressableView
    {
        private readonly WinoPurchaseProductViewModel _product;
        private readonly UILabel _price = PriceLabel();
        private readonly WinoSurfaceView _mark = new() { CornerRadius = 11, UserInteractionEnabled = false };

        public PlanCard(WinoPurchaseProductViewModel product)
        {
            _product = product;
            CornerRadius = WinoStyle.ControlRadius;

            WinoLayout.Size(_mark, 22, 22);
            var name = WinoLayout.VStack(2,
                WinoStyle.Label(product.Title, WinoStyle.BodyStrong, WinoStyle.PrimaryText, 0),
                WinoStyle.Label(product.Subtitle, WinoStyle.Description, WinoStyle.SecondaryText, 0));
            name.Alignment = UIStackViewAlignment.Fill;
            var top = WinoLayout.HStack(12, name, _mark);
            top.Alignment = UIStackViewAlignment.Top;
            var price = WinoLayout.VStack(0, _price, WinoStyle.Label(product.PriceCaption, WinoStyle.Description, WinoStyle.SecondaryText, 0));
            price.Alignment = UIStackViewAlignment.Fill;
            var body = WinoLayout.VStack(12, top, price, PurchaseTiles.Features(product.Features));
            body.Alignment = UIStackViewAlignment.Fill;
            if (product.HasNote) body.AddArrangedSubview(WinoStyle.Label(product.Note, WinoStyle.Description, WinoStyle.SecondaryText, 0));
            // The shorter card of a pair keeps its text together at the top.
            body.SetCustomSpacing(0, body.ArrangedSubviews[^1]);
            body.AddArrangedSubview(WinoLayout.Spacer());
            body.UserInteractionEnabled = false;
            WinoLayout.Fill(body, this, 16, 16, 16, 16);
            Refresh();
        }

        public void Refresh()
        {
            _price.Text = _product.Price;
            Fill = _product.IsSelected ? WinoStyle.Accent.ColorWithAlpha(0.08f) : WinoSettingsStyle.SubtleFill;
            Stroke = _product.IsSelected ? WinoStyle.Accent : WinoStyle.Separator;
            StrokeWidth = _product.IsSelected ? 2 : 1;
            _mark.Stroke = _product.IsSelected ? WinoStyle.Accent : WinoStyle.TertiaryText;
            _mark.StrokeWidth = _product.IsSelected ? 6.5 : 1;
            AccessibilityLabel = _product.AccessibleName;
            AccessibilityTraits = _product.IsSelected ? UIAccessibilityTrait.Button | UIAccessibilityTrait.Selected : UIAccessibilityTrait.Button;
        }
    }
}

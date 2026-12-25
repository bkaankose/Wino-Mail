#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;

namespace Wino.Mail.ViewModels.Common;

/// <summary>One product with its price in the selected channel.</summary>
public partial class WinoPurchaseProductViewModel : ObservableObject
{
    internal WinoPurchaseProductViewModel(WinoAddOnProductType product, string title, string subtitle, string[] features, string? note)
    {
        Product = product;
        Title = title;
        Subtitle = subtitle;
        Features = features;
        Note = note ?? string.Empty;
    }

    public WinoAddOnProductType Product { get; }

    /// <summary>What the buyer gets ("Unlimited Accounts").</summary>
    public string Title { get; }

    /// <summary>The plan's name ("Wino Plus"), or why the upgrade costs less.</summary>
    public string Subtitle { get; }

    public string[] Features { get; }

    /// <summary>A limit of this device; empty when there is none.</summary>
    public string Note { get; }

    public bool HasNote => Note.Length > 0;

    public string PriceCaption => Translator.WinoPurchase_OneTimePurchase;

    /// <summary>The formatted price, or empty while it is not known. The purchase never waits for it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrice))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial string Price { get; internal set; } = string.Empty;

    public bool HasPrice => Price.Length > 0;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    /// <summary>Title, plan, price and features in reading order, for a card that screen readers read as one item.</summary>
    public string AccessibleName => string.Join(", ", new[] { Title, Subtitle, Price, PriceCaption, string.Join(", ", Features), Note }.Where(part => part.Length > 0));
}

/// <summary>
/// The state of the purchase window on every platform: which view it shows, what is selected, where the user pays and
/// every text. A head creates it for a <see cref="WinoPurchaseOffer"/>, shows the window, calls <see cref="LoadAsync"/>
/// on the UI thread and disposes it when the window closed. <see cref="Choice"/> is what the main button buys.
/// </summary>
public sealed partial class WinoPurchaseViewModel : ObservableObject, IDisposable
{
    private const int MaximumAccountTiles = 3;

    private readonly WinoPurchaseOffer _offer;
    private readonly CancellationTokenSource _closed = new();
    private readonly Dictionary<(WinoAddOnProductType, UnlimitedAccountsPurchaseChannel), string> _prices = [];
    private readonly HashSet<(WinoAddOnProductType, UnlimitedAccountsPurchaseChannel)> _requestedPrices = [];
    private bool _isWinoAccountSignedIn = true;
    private bool _isLoaded;

    public WinoPurchaseViewModel(WinoPurchaseOffer offer)
    {
        _offer = offer;
        AccountTiles = [.. offer.Accounts.Take(MaximumAccountTiles)];
        Plus = new WinoPurchaseProductViewModel(WinoAddOnProductType.PLUS, Translator.WinoAddOn_UNLIMITED_ACCOUNTS_Name, Translator.WinoAddOn_PLUS_Name,
            [Translator.WinoPurchase_Feature_Accounts], null);

        var aiNote = offer.ProAiSupport == WinoProAiSupport.None ? Translator.SettingsAppPreferences_AiFeatures_Unsupported : null;
        Pro = new WinoPurchaseProductViewModel(WinoAddOnProductType.PRO, Translator.WinoPurchase_ProOffer, Translator.WinoAddOn_PRO_Name,
            [Translator.WinoPurchase_Feature_EverythingInPlus, .. GetAiFeatures(offer.ProAiSupport)], aiNote);
        Upgrade = new WinoPurchaseProductViewModel(WinoAddOnProductType.PLUS_UPGRADE, Translator.WinoPurchase_Upgrade_Offer, Translator.WinoPurchase_Upgrade_Difference,
            GetAiFeatures(offer.ProAiSupport), aiNote);

        View = offer.View;
        SelectedItem = Find(offer.Product);
        SelectedItem.IsSelected = true;
        Channels = [.. offer.InitialChannels];
        ApplyPrices();
    }

    public MailAccount[] AccountTiles { get; }

    public WinoPurchaseProductViewModel Plus { get; }

    public WinoPurchaseProductViewModel Pro { get; }

    public WinoPurchaseProductViewModel Upgrade { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccountLimit))]
    [NotifyPropertyChangedFor(nameof(IsPlans))]
    [NotifyPropertyChangedFor(nameof(IsSingleOffer))]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(PrimaryButtonText))]
    public partial WinoPurchaseView View { get; private set; }

    public bool IsAccountLimit => View == WinoPurchaseView.AccountLimit;

    public bool IsPlans => View == WinoPurchaseView.Plans;

    public bool IsSingleOffer => View == WinoPurchaseView.SingleOffer;

    public string Title => View switch
    {
        WinoPurchaseView.AccountLimit => Translator.WinoPurchase_Limit_Title,
        WinoPurchaseView.SingleOffer when _offer.Product is not WinoAddOnProductType.PLUS => Translator.WinoPurchase_Upgrade_Title,
        _ => Translator.WinoUpgradeDialog_Title
    };

    public string LimitMessage { get; } = string.Format(Translator.WinoPurchase_Limit_Message, Constants.FreeAccountLimit);

    /// <summary>What the main button buys: the offered product, or the selected plan card.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrimaryButtonText))]
    public partial WinoPurchaseProductViewModel SelectedItem { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChannelNames))]
    [NotifyPropertyChangedFor(nameof(SelectedChannel))]
    [NotifyPropertyChangedFor(nameof(IsChannelListVisible))]
    [NotifyPropertyChangedFor(nameof(IsStripeOnly))]
    [NotifyPropertyChangedFor(nameof(IsStripeSelected))]
    [NotifyPropertyChangedFor(nameof(PrimaryButtonText))]
    public partial UnlimitedAccountsPurchaseChannel[] Channels { get; private set; }

    /// <summary>The "Pay with" entries, in the order of <see cref="Channels"/>.</summary>
    public string[] ChannelNames => [.. Channels.Select(GetChannelName)];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedChannel))]
    [NotifyPropertyChangedFor(nameof(IsStripeSelected))]
    [NotifyPropertyChangedFor(nameof(PrimaryButtonText))]
    public partial int SelectedChannelIndex { get; set; }

    public UnlimitedAccountsPurchaseChannel SelectedChannel
        => SelectedChannelIndex >= 0 && SelectedChannelIndex < Channels.Length ? Channels[SelectedChannelIndex] : Channels[0];

    /// <summary>One channel is no choice, so the list is hidden.</summary>
    public bool IsChannelListVisible => Channels.Length > 1;

    /// <summary>Stripe is the only channel (Linux and the Mac outside the App Store), so one line says how the user pays.</summary>
    public bool IsStripeOnly => Channels is [UnlimitedAccountsPurchaseChannel.WinoAccount];

    /// <summary>Stripe shows the list price here and the local price at checkout.</summary>
    public bool IsStripeSelected => SelectedChannel == UnlimitedAccountsPurchaseChannel.WinoAccount;

    public string PrimaryButtonText
    {
        get
        {
            if (IsStripeSelected && !_isWinoAccountSignedIn)
                return Translator.WinoPurchase_SignInToBuy;

            var (text, format) = SelectedItem.Product switch
            {
                WinoAddOnProductType.PLUS_UPGRADE => (Translator.WinoUpgradeButton, Translator.WinoPurchase_UpgradeFor),
                WinoAddOnProductType.PRO when IsPlans => (Translator.WinoPurchase_BuyPro, Translator.WinoPurchase_BuyProFor),
                WinoAddOnProductType.PLUS when IsPlans => (Translator.WinoPurchase_BuyPlus, Translator.WinoPurchase_BuyPlusFor),
                _ => (Translator.WinoPurchase_Buy, Translator.WinoPurchase_BuyFor)
            };

            return SelectedItem.HasPrice ? string.Format(format, SelectedItem.Price) : text;
        }
    }

    public WinoPurchaseChoice Choice => new(SelectedItem.Product, SelectedChannel);

    /// <summary>Reads the channels and the prices. The window is usable before and without them.</summary>
    public async Task LoadAsync()
    {
        if (_isLoaded)
            return;

        _isLoaded = true;
        await Task.WhenAll(LoadChannelsAsync(), LoadPricesAsync());
    }

    public void SelectPlus() => Select(Plus);

    public void SelectPro() => Select(Pro);

    /// <summary>The account limit's link: the same window with both plans, Plus selected.</summary>
    [RelayCommand]
    private void ComparePlans()
    {
        Select(Plus);
        View = WinoPurchaseView.Plans;
        ApplyPrices();
        _ = LoadPricesAsync();
    }

    partial void OnSelectedChannelIndexChanged(int value)
    {
        ApplyPrices();
        if (_isLoaded)
            _ = LoadPricesAsync();
    }

    private void Select(WinoPurchaseProductViewModel item)
    {
        // A head's radio button reports the selection back while it is applied; selecting again would never end.
        if (item == SelectedItem)
            return;

        SelectedItem.IsSelected = false;
        item.IsSelected = true;
        SelectedItem = item;
    }

    private async Task LoadChannelsAsync()
    {
        try
        {
            var loaded = await _offer.GetChannelsAsync(_closed.Token);
            if (_closed.IsCancellationRequested || loaded.Channels.Count == 0)
                return;

            var selected = SelectedChannel;
            _isWinoAccountSignedIn = loaded.IsWinoAccountSignedIn;
            if (!loaded.Channels.SequenceEqual(Channels))
                Channels = [.. loaded.Channels];

            SelectedChannelIndex = Math.Max(0, Array.IndexOf(Channels, selected));
            ApplyPrices();
            OnPropertyChanged(nameof(PrimaryButtonText));
            await LoadPricesAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The purchase channels could not be read; the window keeps the certain ones.");
        }
    }

    private Task LoadPricesAsync()
    {
        var channel = SelectedChannel;
        return Task.WhenAll(VisibleItems().Select(item => LoadPriceAsync(item.Product, channel)));
    }

    private async Task LoadPriceAsync(WinoAddOnProductType product, UnlimitedAccountsPurchaseChannel channel)
    {
        if (!_requestedPrices.Add((product, channel)))
            return;

        try
        {
            var price = await _offer.GetPriceAsync(product, channel, _closed.Token);
            if (_closed.IsCancellationRequested || string.IsNullOrWhiteSpace(price))
                return;

            _prices[(product, channel)] = price;
            ApplyPrices();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The price of {Product} could not be read.", product);
        }
    }

    private IEnumerable<WinoPurchaseProductViewModel> VisibleItems() => IsPlans ? [Plus, Pro] : [SelectedItem];

    private void ApplyPrices()
    {
        foreach (var item in (WinoPurchaseProductViewModel[])[Plus, Pro, Upgrade])
            item.Price = _prices.GetValueOrDefault((item.Product, SelectedChannel), string.Empty);

        OnPropertyChanged(nameof(PrimaryButtonText));
    }

    private WinoPurchaseProductViewModel Find(WinoAddOnProductType product) => product switch
    {
        WinoAddOnProductType.PRO => Pro,
        WinoAddOnProductType.PLUS_UPGRADE => Upgrade,
        _ => Plus
    };

    private static string[] GetAiFeatures(WinoProAiSupport support) => support switch
    {
        WinoProAiSupport.AttachmentsOnly => [Translator.WinoPurchase_Feature_Attachments, Translator.WinoPurchase_Feature_OnDevice],
        _ => [Translator.WinoPurchase_Feature_MailInsights, Translator.WinoPurchase_Feature_Attachments, Translator.WinoPurchase_Feature_OnDevice]
    };

    private static string GetChannelName(UnlimitedAccountsPurchaseChannel channel) => channel switch
    {
        UnlimitedAccountsPurchaseChannel.MicrosoftStore => Translator.UnlimitedAccountsPurchaseDialog_MicrosoftStoreTitle,
        UnlimitedAccountsPurchaseChannel.AppleAppStore => Translator.UnlimitedAccountsPurchaseDialog_AppleAppStoreTitle,
        _ => Translator.UnlimitedAccountsPurchaseDialog_WinoAccountTitle
    };

    public void Dispose() => _closed.Cancel();
}

/// <summary>The texts of the window after a store purchase.</summary>
public sealed class WinoPurchaseCompletedViewModel
{
    private const int MaximumAccountTiles = 3;

    public WinoPurchaseCompletedViewModel(WinoPurchaseCompletion completion)
    {
        CanAddAccount = completion.Product == WinoAddOnProductType.PLUS;
        AccountTiles = [.. completion.Accounts.Take(MaximumAccountTiles)];
        LinkPendingText = completion.IsLinkPending ? Translator.WinoPurchase_Done_LinkPending : string.Empty;
    }

    public MailAccount[] AccountTiles { get; }

    /// <summary>Wino Plus continues with the account the user wanted to add; Wino Pro only closes.</summary>
    public bool CanAddAccount { get; }

    public string Title => CanAddAccount ? Translator.WinoPurchase_Done_PlusTitle : Translator.WinoPurchase_Done_ProTitle;

    public string Message => CanAddAccount ? Translator.WinoPurchase_Done_PlusMessage : Translator.WinoPurchase_Done_ProMessage;

    /// <summary>Set when the store purchase could not be added to the signed-in Wino Account yet; empty otherwise.</summary>
    public string LinkPendingText { get; }

    public bool HasLinkPendingText => LinkPendingText.Length > 0;

    public string PrimaryButtonText => CanAddAccount ? Translator.ProviderSelection_AddAccountButton : Translator.Buttons_Done;

    /// <summary>Empty for Wino Pro, whose window has one button.</summary>
    public string SecondaryButtonText => CanAddAccount ? Translator.WinoPurchase_Done_Later : string.Empty;
}

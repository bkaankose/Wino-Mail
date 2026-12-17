using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;

namespace Wino.Mail.WinUI.Dialogs;

public sealed partial class UpgradeTierItem
{
    public UpgradeTierItem(WinoUpgradeTier tier)
    {
        Plan = tier.Plan;
        Title = tier.Title;
        Kind = tier.Kind;
        Features = [.. tier.Features];
        Badge = tier.Badge ?? string.Empty;
        IsSelectable = tier.IsSelectable;
        CardOpacity = tier.IsIncluded ? 0.6 : 1;
    }

    public WinoPlan Plan { get; }
    public string Title { get; }
    public string Kind { get; }
    public List<string> Features { get; }
    public string Badge { get; }
    public bool IsSelectable { get; }
    public double CardOpacity { get; }

    public bool HasBadge => Badge.Length > 0;
    public bool IsFree => Plan == WinoPlan.Free;
    public bool IsPlus => Plan == WinoPlan.Plus;
    public bool IsPro => Plan == WinoPlan.Pro;
    public string AutomationId => $"UpgradeDialogTier{Plan}";
    public string AutomationName => HasBadge ? $"{Title}, {Badge}" : Title;
}

public sealed partial class UpgradeDialog : ContentDialog
{
    private readonly Func<Task> _learnMore;
    private int _selectedIndex = -1;

    public WinoUpgradePlans Plans { get; }

    public List<UpgradeTierItem> Tiers { get; }

    public bool CanUpgrade => !Plans.IsProOwned;

    public WinoUpgradeChoice Result { get; private set; } = WinoUpgradeChoice.None;

    public UpgradeDialog(WinoUpgradePlans plans, Func<Task> learnMore)
    {
        Plans = plans;
        _learnMore = learnMore;
        Tiers = plans.Tiers.Select(tier => new UpgradeTierItem(tier)).ToList();
        InitializeComponent();
    }

    private void TiersLoaded(object sender, RoutedEventArgs e)
    {
        if (Plans.DefaultSelection is not { } plan)
            return;

        var index = Tiers.FindIndex(tier => tier.Plan == plan);
        if (index >= 0)
            TiersView.Select(index);
    }

    private void TiersSelectionChanged(ItemsView sender, ItemsViewSelectionChangedEventArgs args)
    {
        var index = sender.SelectedItem is UpgradeTierItem item ? Tiers.IndexOf(item) : -1;

        // A tier the user already has is shown but cannot be chosen: put the selection back.
        if (index >= 0 && !Tiers[index].IsSelectable)
        {
            if (_selectedIndex >= 0)
                sender.Select(_selectedIndex);
            else
                sender.DeselectAll();
            return;
        }

        _selectedIndex = index;
        IsPrimaryButtonEnabled = index >= 0 && Plans.GetProduct(Tiers[index].Plan) is not null;
    }

    private void UpgradeClicked(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_selectedIndex >= 0)
            Result = WinoUpgradeChoice.Buy(Plans.GetProduct(Tiers[_selectedIndex].Plan));
    }

    private void GetIntelligenceClicked(object sender, RoutedEventArgs e)
    {
        Result = WinoUpgradeChoice.Intelligence;
        Hide();
    }

    private async void LearnMoreClicked(object sender, RoutedEventArgs e) => await _learnMore();
}

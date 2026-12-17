using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Mail.Controls.Linux.Common;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Dialogs;

/// <summary>
/// The Manage accounts page's Upgrade dialog (Windows UpgradeDialog): Free, Wino Plus and Wino Pro side by side as one
/// radio group, Wino Pro's Learn more, and Wino Intelligence below them. A tier the user already has is a plain card,
/// not a choice; Upgrade buys the selected tier and Get Intelligence opens the Wino Intelligence page.
/// </summary>
internal sealed class UpgradeDialog
{
    private const string PlusTint = "#F59E0B";

    private readonly WinoUpgradePlans _plans;
    private readonly Func<Task> _learnMore;
    private readonly FormDialog _form;
    private WinoPlan? _selected;
    private WinoUpgradeChoice _choice = WinoUpgradeChoice.None;

    private UpgradeDialog(WinoUpgradePlans plans, Func<Task> learnMore)
    {
        _plans = plans;
        _learnMore = learnMore;
        _form = new FormDialog(Translator.WinoUpgradeDialog_Title, null, Translator.WinoUpgradeButton)
        {
            ContentWidth = 780,
            CanConfirm = () => !_plans.IsProOwned && _selected is { } plan && _plans.GetProduct(plan) is not null,
        };
        // Following the content would size the dialog to its wrapped labels, which keeps the three cards narrow.
        _form.Dialog.SetFollowsContentSize(false);

        var earlyOwner = new WinoInfoBar(WinoInfoBarSeverity.Informational, null, Translator.WinoUpgradeDialog_EarlyOwnerNotice);
        _form.Own(earlyOwner);
        _form.Add(earlyOwner.Root);

        if (plans.IsProOwned)
        {
            var alreadyPro = new WinoInfoBar(WinoInfoBarSeverity.Success, null, Translator.WinoUpgradeDialog_AlreadyPro);
            _form.Own(alreadyPro);
            _form.Add(alreadyPro.Root);
        }
        else
        {
            var description = Gtk.Label.New(Translator.WinoUpgradeDialog_Description);
            description.SetWrap(true);
            description.SetXalign(0);
            description.AddCssClass("dim-label");
            _form.Add(description);
        }

        _form.Add(TierRow());
        _form.Add(IntelligenceCard());
    }

    /// <summary>Main thread only. Completes when the dialog closed.</summary>
    public static async Task<WinoUpgradeChoice> ShowAsync(Gtk.Widget owner, WinoUpgradePlans plans, Func<Task> learnMore)
    {
        var dialog = new UpgradeDialog(plans, learnMore);
        var confirmed = await dialog._form.PresentAsync(owner);
        return confirmed && dialog._selected is { } plan ? WinoUpgradeChoice.Buy(plans.GetProduct(plan)) : dialog._choice;
    }

    private Gtk.Box TierRow()
    {
        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        row.SetHomogeneous(true);
        WinoA11y.Label(row, Translator.WinoPlan_Title);

        Gtk.ToggleButton? group = null;
        foreach (var tier in _plans.Tiers)
        {
            var content = TierContent(tier);
            if (!tier.IsSelectable)
            {
                var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
                card.AddCssClass("card");
                content.SetMarginTop(12);
                content.SetMarginBottom(12);
                content.SetMarginStart(12);
                content.SetMarginEnd(12);
                card.Append(content);
                if (tier.IsIncluded) card.SetOpacity(0.6);
                WinoA11y.Label(card, AccessibleName(tier));
                row.Append(card);
                continue;
            }

            var toggle = Gtk.ToggleButton.New();
            toggle.AddCssClass("wino-source-card");
            toggle.SetChild(content);
            WinoA11y.Rename(toggle, AccessibleName(tier));
            if (group is null) group = toggle;
            else toggle.SetGroup(group);
            var plan = tier.Plan;
            _form.Own(GtkSignals.OnToggled(toggle, () =>
            {
                if (toggle.GetActive()) _selected = plan;
                else if (_selected == plan) _selected = null;
                _form.Refresh();
            }));
            if (_plans.DefaultSelection == plan) toggle.SetActive(true);
            row.Append(toggle);
        }
        return row;
    }

    private Gtk.Box TierContent(WinoUpgradeTier tier)
    {
        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        content.SetVexpand(true);

        var icon = new WinoIcon(tier.Icon, 28, WinoIconMode.Mono);
        if (tier.Plan == WinoPlan.Plus) icon.TintHex = PlusTint;
        else if (tier.Plan == WinoPlan.Pro) icon.Root.AddCssClass("accent");
        icon.Root.SetHalign(Gtk.Align.Start);
        content.Append(icon.Root);

        var heading = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        heading.Append(Text(tier.Title, "heading"));
        var kind = Text(tier.Kind, "caption");
        kind.AddCssClass("dim-label");
        heading.Append(kind);
        content.Append(heading);

        var features = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
        features.SetVexpand(true);
        foreach (var feature in tier.Features)
        {
            var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 12);
            check.AddCssClass("success");
            check.SetValign(Gtk.Align.Start);
            check.SetMarginTop(2);
            var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
            line.Append(check);
            line.Append(Text(feature, "caption"));
            features.Append(line);
        }
        content.Append(features);

        if (!string.IsNullOrEmpty(tier.Badge))
        {
            var badge = Text(tier.Badge, "caption-heading");
            badge.AddCssClass("success");
            content.Append(badge);
        }

        if (tier.Plan == WinoPlan.Pro)
        {
            // Inside the Pro card's toggle: the inner button claims its click, so pressing it does not select the card.
            var learnMore = Gtk.Button.NewWithLabel(Translator.WinoUpgradeDialog_LearnMore);
            learnMore.AddCssClass("suggested-action");
            learnMore.SetHexpand(true);
            learnMore.SetHalign(Gtk.Align.Fill);
            _form.Own(GtkSignals.OnClicked(learnMore, () => _ = LearnMoreAsync()));
            content.Append(learnMore);
        }
        return content;
    }

    private Gtk.Widget IntelligenceCard()
    {
        var icon = new WinoIcon(WinoIconGlyph.WinoIntelligence, 28, WinoIconMode.Colorful).Root;
        icon.SetValign(Gtk.Align.Center);

        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(Text(Translator.WinoAddOn_AI_PACK_Name, "heading"));
        var description = Text(Translator.WinoUpgradeDialog_IntelligenceDescription, "caption");
        description.AddCssClass("dim-label");
        text.Append(description);

        var get = Gtk.Button.NewWithLabel(Translator.WinoUpgradeDialog_GetIntelligence);
        get.SetValign(Gtk.Align.Center);
        _form.Own(GtkSignals.OnClicked(get, () =>
        {
            _choice = WinoUpgradeChoice.Intelligence;
            _form.Close(false);
        }));

        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 14);
        row.SetMarginTop(12);
        row.SetMarginBottom(12);
        row.SetMarginStart(16);
        row.SetMarginEnd(16);
        row.Append(icon);
        row.Append(text);
        row.Append(get);

        var card = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        card.AddCssClass("card");
        card.Append(row);
        return card;
    }

    private async Task LearnMoreAsync()
    {
        try { await _learnMore(); }
        catch (Exception exception) { Serilog.Log.Warning(exception, "The Wino Pro page could not be opened from the Upgrade dialog."); }
    }

    private static string AccessibleName(WinoUpgradeTier tier)
        => string.IsNullOrEmpty(tier.Badge) ? tier.Title : $"{tier.Title}, {tier.Badge}";

    private static Gtk.Label Text(string text, string cssClass)
    {
        var label = Gtk.Label.New(text);
        label.SetXalign(0);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        label.SetWidthChars(12);
        label.AddCssClass(cssClass);
        return label;
    }
}

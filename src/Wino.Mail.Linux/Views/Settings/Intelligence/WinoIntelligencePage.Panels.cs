using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Ai;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings.Intelligence;

/// <summary>The offer panel (not subscribed) and the subscribed panel of the Wino Intelligence page.</summary>
internal sealed partial class WinoIntelligencePage
{
    private readonly List<Gtk.Widget> _includedRows = [];
    private WinoSettingsGroup? _included;
    private Adw.ExpanderRow? _languages;
    private Gtk.LevelBar? _allowanceBar;
    private Gtk.Switch? _consent;
    private bool _applyingConsent;

    #region Offer

    private IEnumerable<WinoSettingsGroup> OfferGroups()
    {
        var header = Page.AddGroup();
        header.Add(WinoSettingsRows.Custom(OfferHeader(), Translator.WinoIntelligence_SettingsTitle));
        yield return header;

        var included = _included = Page.AddGroup(Translator.WinoIntelligence_Included_Header);
        Settings.Collection(ViewModel.IncludedFeatures, RebuildIncluded);
        yield return included;
    }

    /// <summary>Title, "One monthly allowance for all features below" and the one primary action: Subscribe signed in, Get Wino Intelligence signed out.</summary>
    private Gtk.Widget OfferHeader()
    {
        var vm = ViewModel;
        var subscribe = Settings.Button(vm.HeroSubscribeButtonText, vm.PurchaseAddOnCommand, () => vm.AiPackAddOn, suggested: true);
        Settings.Bind(vm, nameof(vm.HeroSubscribeButtonText), static s => s.HeroSubscribeButtonText, title =>
        {
            subscribe.SetLabel(title ?? string.Empty);
            WinoA11y.Rename(subscribe, title ?? string.Empty);
        });
        Settings.Visible(subscribe, vm, nameof(vm.IsSignedIn), static s => s.IsSignedIn);

        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 12);
        content.Append(HeaderTop(IntelligenceViews.Text(Translator.WinoIntelligence_Offer_Description, "dim-label"), subscribe));

        var signedOut = ButtonRow();
        signedOut.Append(WinoA11y.Rename(Settings.Button(Translator.WinoIntelligence_GetButton, vm.GetWinoIntelligenceCommand, suggested: true), Translator.WinoIntelligence_GetButton));
        signedOut.Append(WinoA11y.Rename(Settings.Button(Translator.Buttons_CreateAccount, vm.RegisterCommand), Translator.Buttons_CreateAccount));
        Settings.Visible(signedOut, vm, nameof(vm.IsSignedIn), static s => s.IsSignedOut);
        content.Append(signedOut);

        var error = IntelligenceViews.Text(null, "caption", "error");
        Settings.Bind(vm.AiPackAddOn, nameof(WinoAddOnItemViewModel.ErrorText), static a => a.ShowErrorState ? a.ErrorText : null, message =>
        {
            error.SetText(message ?? string.Empty);
            error.SetVisible(!string.IsNullOrWhiteSpace(message));
        });
        content.Append(error);

        var terms = IntelligenceViews.Text(null, "caption", "dim-label");
        Settings.Bind(vm, nameof(vm.IntelligenceHeroTermsText), static s => s.IntelligenceHeroTermsText, value =>
        {
            terms.SetText(value ?? string.Empty);
            terms.SetVisible(!string.IsNullOrWhiteSpace(value));
        });
        content.Append(terms);

        var links = ButtonRow();
        var seeItInAction = IntelligenceViews.Link(Translator.WinoIntelligence_SeeItInAction);
        var seeCommand = vm.SeeAssistantInActionCommand;
        Settings.Own(GtkSignals.OnClicked(seeItInAction, () =>
        {
            if (seeCommand.CanExecute(null)) seeCommand.Execute(null);
        }));
        links.Append(seeItInAction);
        var learnMore = IntelligenceViews.Link(Translator.Buttons_LearnMore);
        Settings.Own(GtkSignals.OnClicked(learnMore, () => Observe(_launcher.LaunchUriAsync(new Uri(IntelligenceViews.LearnMoreUrl)))));
        links.Append(learnMore);
        content.Append(links);
        return content;
    }

    // Wraps the buttons under each other in a narrow Settings window instead of widening the card past it.
    private static Adw.WrapBox ButtonRow()
    {
        var row = Adw.WrapBox.New();
        row.SetChildSpacing(8);
        row.SetLineSpacing(8);
        return row;
    }

    /// <summary>The features one allowance covers, as plain rows: nothing opens before the subscription.</summary>
    private void RebuildIncluded()
    {
        if (_included is not { } group) return;
        foreach (var row in _includedRows) group.Remove(row);
        _includedRows.Clear();
        foreach (var perk in ViewModel.IncludedFeatures.ToList())
        {
            var row = WinoSettingsRows.Action(perk.Title, perk.Description, perk.Icon);
            group.Add(row);
            _includedRows.Add(row);
        }
    }

    #endregion

    #region Subscribed

    private IEnumerable<WinoSettingsGroup> SubscribedGroups()
    {
        var vm = ViewModel;
        var header = Page.AddGroup();
        header.Add(WinoSettingsRows.Custom(SubscriptionHeader(), Translator.WinoIntelligence_SettingsTitle));
        yield return header;

        var features = Page.AddGroup(Translator.WinoIntelligence_Features_Header);
        var assistant = Settings.Command(Translator.WinoIntelligence_Voice_Title, vm.AssistantHomeDescription, WinoIconGlyph.Microphone, vm.OpenVoiceControlCommand);
        Settings.Subtitle(assistant, vm, nameof(vm.AssistantHomeDescription), static s => s.AssistantHomeDescription);
        features.Add(Settings.Visible(assistant, vm, nameof(vm.HasIntelligenceAccess), static s => s.ShowVoiceCommandsCard));
        features.Add(Settings.Command(Translator.WinoIntelligence_Feature_Labels_Title, Translator.WinoIntelligence_Feature_Labels_Description,
            WinoIconGlyph.Tag, vm.OpenMailClassificationCommand));
        var memory = Settings.Command(Translator.VoiceBrain_Title, vm.MemoryDescription, WinoIconGlyph.Lightbulb, vm.OpenVoiceBrainCommand);
        Settings.Subtitle(memory, vm, nameof(vm.MemoryDescription), static s => s.MemoryDescription);
        features.Add(Settings.Visible(memory, vm, nameof(vm.HasIntelligenceAccess), static s => s.ShowVoiceCommandsCard));
        features.Add(LanguagesExpander());
        yield return features;

        yield return Page.AddGroup(Translator.WinoIntelligence_Privacy_Header, null, ProviderAccessRow());
    }

    /// <summary>
    /// One card: the subscription line with Manage subscription and Refresh, then the monthly allowance ("38% used", one bar,
    /// "Resets on …"). Without allowance data from the server only the subscription line shows.
    /// </summary>
    private Gtk.Widget SubscriptionHeader()
    {
        var vm = ViewModel;
        var subtitle = IntelligenceViews.Text(null, "dim-label");
        Settings.Bind(vm, nameof(vm.SubscriptionRenewalLine), static s => s.SubscriptionRenewalLine, value =>
        {
            subtitle.SetText(value ?? string.Empty);
            subtitle.SetVisible(!string.IsNullOrWhiteSpace(value));
        });

        var actions = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var manage = WinoA11y.Rename(Settings.Button(Translator.WinoIntelligence_ManageSubscription, vm.ManageSubscriptionCommand), Translator.WinoIntelligence_ManageSubscription);
        Settings.Visible(manage, vm, nameof(vm.CanManageSubscription), static s => s.CanManageSubscription);
        actions.Append(manage);
        var refresh = Settings.Button(Translator.Buttons_Refresh, vm.RefreshPurchasesCommand);
        refresh.SetChild(WinoIcons.Label(WinoIconGlyph.Sync, 16));
        refresh.AddCssClass("flat");
        WinoA11y.LabelWithTooltip(refresh, Translator.Buttons_Refresh);
        actions.Append(refresh);

        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 16);
        content.Append(HeaderTop(subtitle, actions));
        content.Append(Allowance());
        return content;
    }

    private Gtk.Widget Allowance()
    {
        var vm = ViewModel;
        var title = Translator.WinoIntelligence_Allowance_Title;
        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        var name = IntelligenceViews.Text(title);
        name.SetHexpand(true);
        var used = Gtk.Label.New(string.Empty);
        used.AddCssClass("dim-label");
        used.SetXalign(1);
        line.Append(name);
        line.Append(used);

        var bar = _allowanceBar = Gtk.LevelBar.New();
        bar.SetMinValue(0);
        bar.SetMaxValue(100);
        bar.SetHexpand(true);
        // GTK's default offsets paint a low value in the warning colour and a full bar in the success colour.
        bar.RemoveOffsetValue("low");
        bar.RemoveOffsetValue("high");
        bar.RemoveOffsetValue("full");
        bar.AddCssClass("wino-allowance-bar");
        WinoA11y.Label(bar, title);

        var detail = IntelligenceViews.Text(null, "caption", "dim-label");

        Settings.Bind(vm, nameof(vm.AllowanceRightText), static s => s.AllowanceRightText, text =>
        {
            used.SetText(text ?? string.Empty);
            WinoA11y.Description(bar, text);
        });
        Settings.Bind(vm, nameof(vm.IntelligenceUsagePercentage), static s => s.IntelligenceUsagePercentage, value => bar.SetValue(Math.Clamp(value, 0, 100)));
        Settings.Bind(vm, nameof(vm.AllowanceState), static s => s.AllowanceState, state =>
        {
            SetClass(bar, "wino-bar-warning", state == IntelligenceAllowanceState.AlmostUsed);
            SetClass(bar, "wino-bar-error", state == IntelligenceAllowanceState.UsedUp);
        });
        Settings.Bind(vm, nameof(vm.AllowanceDetailText), static s => s.AllowanceDetailText, text =>
        {
            detail.SetText(text ?? string.Empty);
            detail.SetVisible(!string.IsNullOrWhiteSpace(text));
        });

        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        box.Append(line);
        box.Append(bar);
        box.Append(detail);
        return Settings.Visible(box, vm, nameof(vm.HasAllowance), static s => s.HasAllowance);
    }

    private static void SetClass(Gtk.Widget widget, string css, bool on)
    {
        if (on) widget.AddCssClass(css);
        else widget.RemoveCssClass(css);
    }

    /// <summary>The brand tile, "Wino Intelligence" and a line under it, with the actions at the right.</summary>
    private Adw.BreakpointBin HeaderTop(Gtk.Label subtitle, Gtk.Widget actions)
    {
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        var title = IntelligenceViews.Text(Translator.WinoIntelligence_SettingsTitle, "title-4");
        title.SetNaturalWrapMode(Gtk.NaturalWrapMode.None);
        text.Append(title);
        // The breakpoint bin measures its child's height at the natural width. A narrow natural width makes that the
        // tallest layout, so the line never clips when the bin is wider.
        subtitle.SetMaxWidthChars(24);
        text.Append(subtitle);

        var lead = Gtk.Box.New(Gtk.Orientation.Horizontal, 16);
        lead.SetHexpand(true);
        lead.Append(IntelligenceViews.BrandTile());
        lead.Append(text);

        actions.SetValign(Gtk.Align.Center);
        var top = Gtk.Box.New(Gtk.Orientation.Horizontal, 16);
        top.Append(lead);
        top.Append(actions);

        var bin = Adw.BreakpointBin.New();
        bin.SetSizeRequest(240, 44);
        bin.SetChild(top);
        var narrow = Adw.Breakpoint.New(Adw.BreakpointCondition.NewLength(Adw.BreakpointConditionLengthType.MaxWidth, HeaderNarrowWidth, Adw.LengthUnit.Sp));
        void Apply(bool on)
        {
            top.SetOrientation(on ? Gtk.Orientation.Vertical : Gtk.Orientation.Horizontal);
            top.SetSpacing(on ? 12 : 16);
            actions.SetHalign(on ? Gtk.Align.Start : Gtk.Align.Fill);
        }
        Settings.Own(GtkSignals.Connect<Adw.Breakpoint>(h => narrow.OnApply += h, h => narrow.OnApply -= h, (_, _) => Apply(true)));
        Settings.Own(GtkSignals.Connect<Adw.Breakpoint>(h => narrow.OnUnapply += h, h => narrow.OnUnapply -= h, (_, _) => Apply(false)));
        bin.AddBreakpoint(narrow);
        return bin;
    }

    // Below this card width the actions move under the title instead of squeezing it.
    private const double HeaderNarrowWidth = 470;

    private Adw.ExpanderRow LanguagesExpander()
    {
        var vm = ViewModel;
        var translate = Settings.ChoiceSuffix<WinoAccountManagementPageViewModel, AiTranslateLanguageOption>(vm,
            Translator.SettingsAppPreferences_AiDefaultTranslationLanguage_Title,
            static s => s.AvailableAiLanguages, static o => o.Label,
            nameof(vm.SelectedDefaultTranslationLanguage), static s => s.SelectedDefaultTranslationLanguage, static (s, v) => s.SelectedDefaultTranslationLanguage = v);
        var summarize = Settings.ChoiceSuffix<WinoAccountManagementPageViewModel, AiTranslateLanguageOption>(vm,
            Translator.SettingsAppPreferences_AiSummarizeLanguage_Title,
            static s => s.AvailableAiLanguages, static o => o.Label,
            nameof(vm.SelectedSummarizeLanguage), static s => s.SelectedSummarizeLanguage, static (s, v) => s.SelectedSummarizeLanguage = v);
        var translateRow = WinoSettingsRows.Action(Translator.SettingsAppPreferences_AiDefaultTranslationLanguage_Title, Translator.SettingsAppPreferences_AiDefaultTranslationLanguage_Description);
        WinoSettingsRows.Suffix(translateRow, translate);
        var summarizeRow = WinoSettingsRows.Action(Translator.SettingsAppPreferences_AiSummarizeLanguage_Title, Translator.SettingsAppPreferences_AiSummarizeLanguage_Description);
        WinoSettingsRows.Suffix(summarizeRow, summarize);
        return _languages = WinoSettingsRows.Expander(Translator.WinoIntelligence_Languages_Title, Translator.WinoIntelligence_Feature_Writing_Description, WinoIconGlyph.Translate,
            false, translateRow, summarizeRow);
    }

    /// <summary>AI provider access: the account-wide consent switch with its state; the policy link only while consent is missing or outdated.</summary>
    private Adw.ActionRow ProviderAccessRow()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(Translator.WinoIntelligence_Privacy_Title, Translator.WinoIntelligence_ProviderAccess_Summary, WinoIconGlyph.Shield);
        var policy = IntelligenceViews.Link(Translator.WinoIntelligence_Policy_ReviewLink);
        var policyCommand = vm.OpenConsentPolicyCommand;
        Settings.Own(GtkSignals.OnClicked(policy, () =>
        {
            if (policyCommand.CanExecute(null)) policyCommand.Execute(null);
        }));
        Settings.Visible(policy, vm, nameof(vm.IsConsentReviewNeeded), static s => s.IsConsentReviewNeeded);
        var busy = Adw.Spinner.New();
        busy.SetValign(Gtk.Align.Center);
        var state = Gtk.Label.New(string.Empty);
        state.AddCssClass("dim-label");
        var toggle = _consent = Gtk.Switch.New();
        toggle.SetValign(Gtk.Align.Center);
        WinoA11y.Label(toggle, Translator.WinoIntelligence_Privacy_Title);
        Settings.Bind(vm, nameof(vm.IsConsentBusy), static s => s.IsConsentBusy, on =>
        {
            busy.SetVisible(on);
            toggle.SetSensitive(!on);
        });
        Settings.Bind(vm, nameof(vm.IsConsentGranted), static s => s.IsConsentGranted, granted =>
        {
            state.SetText(granted ? Translator.WinoAccount_Allowed : Translator.WinoAccount_NotAllowed);
            if (_applyingConsent) return;
            _applyingConsent = true;
            try { toggle.SetActive(granted); }
            finally { _applyingConsent = false; }
        });
        Settings.Own(GtkSignals.OnNotify(toggle, "active", () => Observe(ConsentToggledAsync())));
        WinoSettingsRows.Suffix(row, policy);
        WinoSettingsRows.Suffix(row, busy);
        WinoSettingsRows.Suffix(row, state);
        WinoSettingsRows.Suffix(row, toggle);
        return row;
    }

    /// <summary>Port of the macOS ConsentToggledAsync: on asks through the policy dialog, off confirms first; the switch then shows the ViewModel again.</summary>
    private async Task ConsentToggledAsync()
    {
        var vm = ViewModel;
        if (_consent is not { } toggle || _applyingConsent || vm.IsConsentBusy || toggle.GetActive() == vm.IsConsentGranted) return;
        _applyingConsent = true;
        try
        {
            if (toggle.GetActive())
            {
                if (toggle.GetRoot() is Gtk.Window window)
                    await IntelligenceConsentDialog.PresentAsync(window, vm.ConsentPolicyUri, _launcher, () => vm.SetIntelligenceConsentAsync(true));
            }
            else if (await _dialogs.ShowConfirmationDialogAsync(Translator.WinoAccount_IntelligenceConsentDisableMessage,
                         Translator.WinoAccount_IntelligenceConsentDisableTitle, Translator.WinoAccount_DisableConsent))
            {
                await vm.SetIntelligenceConsentAsync(false);
            }
        }
        catch (Exception exception) { ReportError(exception); }
        finally
        {
            _applyingConsent = false;
            if (!IsReleased) RunOnUI(() =>
            {
                _applyingConsent = true;
                try { toggle.SetActive(vm.IsConsentGranted); }
                finally { _applyingConsent = false; }
            });
        }
    }

    #endregion
}

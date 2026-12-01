using Foundation;
using CoreGraphics;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>
/// Sender rules (design/pages.js "sender-rules"): one row per rule whose value is its policy menu, a long press deletes a
/// rule, Add opens the address and policy detail page, and the empty state uses the empty illustration.
/// </summary>
public sealed class RemoteContentRulesPageViewController(RemoteContentRulesPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<RemoteContentRulesPageViewModel>(viewModel, dispatcher, logger)
{
    private readonly WinoSettingsGroup _rules = new(null, Translator.Mobile_SenderRules_Footer);
    private WinoSettingsPageIntro? _emptyIntro;
    private BindingScope? _rowScope;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        BarButton(WinoIconGlyph.Add, Translator.RemoteContentRules_AddRule, () => PushPage(Translator.RemoteContentRules_AddDialogTitle, BuildAddRule));

        _emptyIntro = Intro(Translator.Mobile_SenderRules_EmptyTitle, Translator.Mobile_SenderRules_EmptyText, WinoSettingsIllustration.Empty);
        Bind.Visible(_emptyIntro, vm, nameof(vm.IsEmpty), s => s.IsEmpty);

        Add(_rules);
        Bind.Collection(vm.Rules, Rebuild);
    }

    private void Rebuild()
    {
        _rowScope?.Dispose();
        _rowScope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(_rowScope);
        _rules.Clear();
        foreach (var rule in ViewModel.Rules.ToList()) _rules.Add(RuleRow(rule, rows));
        _rules.Hidden = _rules.RowCount == 0;
    }

    /// <summary>A rule: its address or domain, the policy menu as its value, and a long press to delete it.</summary>
    private WinoSettingsRow RuleRow(RemoteContentRuleViewModel rule, SettingsBinder rows)
    {
        var row = rows.ChoiceRow<RemoteContentRuleViewModel, RemoteContentPolicyOption>(rule, rule.DisplayName, r => r.PolicyOptions, option => option.Title,
            nameof(rule.SelectedPolicyOption), r => r.SelectedPolicyOption, (r, v) => r.SelectedPolicyOption = v);
        row.AddInteraction(new UIContextMenuInteraction(new RuleMenuDelegate(() => rule.RemoveCommand.Execute(null))));
        return row;
    }

    /// <summary>The add page: the address or domain, its policy, and the Add action that returns to the list.</summary>
    private void BuildAddRule()
    {
        var vm = ViewModel;
        AddSection(null, Translator.Mobile_SenderRules_AddFooter,
            Bind.TextRow(vm, Translator.Mobile_SenderRules_AddressOrDomain, nameof(vm.NewPattern), s => s.NewPattern, (s, v) => s.NewPattern = v,
                Translator.RemoteContentRules_PatternPlaceholder),
            Bind.ChoiceRow<RemoteContentRulesPageViewModel, RemoteContentPolicyOption>(vm, Translator.RemoteContentRules_ColumnPolicy, s => s.PolicyOptions,
                option => option.Title, nameof(vm.NewPolicyOption), s => s.NewPolicyOption, (s, v) => s.NewPolicyOption = v));
        AddSection(null, null, ActionRowFor(Translator.RemoteContentRules_AddRule, AddRule));
    }

    private void AddRule()
    {
        var vm = ViewModel;
        if (!vm.AddRuleCommand.CanExecute(null)) return;
        vm.AddRuleCommand.Execute(null);
        NavigationController?.PopViewController(true);
    }

    /// <summary>A long press on a rule: Delete.</summary>
    private sealed class RuleMenuDelegate(Action delete) : UIContextMenuInteractionDelegate
    {
        public override UIContextMenuConfiguration? GetConfigurationForMenu(UIContextMenuInteraction interaction, CGPoint location)
            => UIContextMenuConfiguration.Create(null, null, _ =>
            {
                var deleteAction = UIAction.Create(Translator.Buttons_Delete, WinoIcons.Image(WinoIconGlyph.Delete, 17), null, _ => delete());
                deleteAction.Attributes = UIMenuElementAttributes.Destructive;
                return UIMenu.Create([deleteAction]);
            });
    }
}

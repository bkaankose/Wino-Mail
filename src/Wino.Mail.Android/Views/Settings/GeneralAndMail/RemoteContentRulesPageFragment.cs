using System.ComponentModel;
using Android.Content;
using Android.Views;
using Android.Widget;
using Google.Android.Material.Dialog;
using Google.Android.Material.TextField;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Android.Views.Settings.Accounts;
using Wino.Mail.Controls.Android.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using ActionDisposable = Wino.Mail.Android.Infrastructure.ActionDisposable;

namespace Wino.Mail.Android.Views.Settings.GeneralAndMail;

/// <summary>
/// Sender rules (Windows RemoteContentRulesPage): the add form, the search and policy filter, then one row per rule
/// with its policy as the summary line and an actions menu that changes the policy or deletes the rule. Add opens a
/// dialog with the address field and the policy choice; the policy ComboBox becomes checked menu entries.
/// </summary>
public sealed class RemoteContentRulesPageFragment : SettingsPageFragment<RemoteContentRulesPageViewModel>, ISettingsPageBarSource
{
    private WinoSettingsGroup? _rules;
    private BindingScope? _rowScope;
    private bool _rebuildQueued;

    public string? BarActionTitle => Translator.RemoteContentRules_AddRule;

    public WinoIconGlyph BarActionGlyph => WinoIconGlyph.Add;

    public void InvokeBarAction() => ShowAddDialog();

    protected override void BuildPage()
    {
        var vm = VM;
        Bindings.Own(new ActionDisposable(() => _rowScope?.Dispose()));

        var filters = Group(vm.CountText,
            StackedCard(Translator.RemoteContentRules_SearchPlaceholder, null, WinoIconGlyph.None,
                Bind.TextField(vm, nameof(vm.Filter), s => s.Filter, (s, v) => s.Filter = v, Translator.RemoteContentRules_SearchPlaceholder)),
            StackedCard(Translator.RemoteContentRules_ColumnPolicy, null, WinoIconGlyph.None,
                Bind.PopUp<RemoteContentRulesPageViewModel, RemoteContentPolicyOption>(vm, s => s.PolicyFilterOptions, option => option.Title,
                    nameof(vm.SelectedPolicyFilterOption), s => s.SelectedPolicyFilterOption, (s, v) => s.SelectedPolicyFilterOption = v)));
        Bind.Bind(vm, nameof(vm.CountText), s => s.CountText, text => filters.Title = text);
        Bind.Visible(Add(Hosted(filters)), vm, nameof(vm.HasRules), s => s.HasRules);

        var empty = new WinoSettingsPageIntro(Ctx, WinoSettingsArt.Empty, Translator.Mobile_SenderRules_EmptyTitle, Translator.Mobile_SenderRules_EmptyText, null);
        Bind.Visible(Add(empty), vm, nameof(vm.IsEmpty), s => s.IsEmpty);

        var noMatches = Group(null, Card(Translator.RemoteContentRules_NoMatches, null));
        Bind.Visible(Add(Hosted(noMatches)), vm, nameof(vm.HasNoMatches), s => s.HasNoMatches);

        _rules = Add(Group(null));
        Bind.Collection(vm.Rules, QueueRebuild);
        Bind.Bind(vm, nameof(vm.IsShowingSubset), s => s.IsShowingSubset, _ => UpdateFooter());
        Bind.Bind(vm, nameof(vm.ShowingText), s => s.ShowingText, _ => UpdateFooter());

        var showAll = Group(null, ActionCard(Translator.RemoteContentRules_ShowAll, vm.ShowAllCommand));
        Bind.Visible(Add(showAll), vm, nameof(vm.IsShowingSubset), s => s.IsShowingSubset);
    }

    /// <summary>A plain column that carries a group's visibility; the group hides itself when its rows are hidden.</summary>
    private LinearLayout Hosted(View group)
    {
        var host = new LinearLayout(Ctx) { Orientation = Orientation.Vertical };
        host.AddView(group, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return host;
    }

    private void UpdateFooter()
    {
        if (_rules is null) return;
        _rules.Footer = VM.IsShowingSubset ? VM.ShowingText : Translator.Mobile_SenderRules_Footer;
    }

    /// <summary>The address or domain field and the policy choice; Add runs the ViewModel's command with both.</summary>
    private void ShowAddDialog()
    {
        var vm = VM;
        var context = Ctx;
        var options = vm.PolicyOptions;
        if (options.Length == 0) return;
        int selected = Math.Max(0, Array.IndexOf(options, vm.NewPolicyOption));

        var body = new LinearLayout(context) { Orientation = Orientation.Vertical };
        var pattern = new TextInputLayout(context) { Hint = Translator.Mobile_SenderRules_AddressOrDomain, HelperText = Translator.Mobile_SenderRules_AddFooter };
        var input = new TextInputEditText(context) { Text = vm.NewPattern };
        pattern.AddView(input);
        body.AddView(pattern, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var choice = new RadioGroup(context);
        var ids = new int[options.Length];
        for (int index = 0; index < options.Length; index++)
        {
            ids[index] = View.GenerateViewId();
            choice.AddView(new RadioButton(context) { Id = ids[index], Text = options[index].Title, Checked = index == selected });
        }
        choice.CheckedChange += (_, args) =>
        {
            int index = Array.IndexOf(ids, args.CheckedId);
            if (index >= 0) selected = index;
        };
        body.AddView(choice, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var scroll = new ScrollView(context);
        scroll.AddView(body);
        new MaterialAlertDialogBuilder(context)
            .SetTitle(Translator.RemoteContentRules_AddDialogTitle)
            .SetView(scroll)
            .SetNegativeButton(Translator.Buttons_Cancel, (_, _) => { })
            .SetPositiveButton(Translator.RemoteContentRules_AddRule, (_, _) =>
            {
                vm.NewPattern = input.Text?.Trim() ?? string.Empty;
                vm.NewPolicyOption = options[selected];
                AccountSettingsParts.Run(vm.AddRuleCommand.ExecuteAsync(null), ReportError);
            })
            .Show();
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        Page.Post(() =>
        {
            _rebuildQueued = false;
            if (!Bindings.IsDisposed) Rebuild();
        });
    }

    private void Rebuild()
    {
        if (_rules is null) return;
        _rowScope?.Dispose();
        _rowScope = new BindingScope();
        var rows = Bind.Child(_rowScope);
        _rules.Clear();

        foreach (var rule in VM.Rules.ToList())
        {
            _rules.Add(RuleCard(rows, rule));

            // A policy change updates the row in place without touching the collection.
            PropertyChangedEventHandler changed = (_, _) => QueueRebuild();
            rule.PropertyChanged += changed;
            _rowScope.Own(new ActionDisposable(() => rule.PropertyChanged -= changed));
        }

        UpdateFooter();
        _rules.Visibility = _rules.RowCount == 0 ? ViewStates.Gone : ViewStates.Visible;
    }

    private WinoSettingsCard RuleCard(SettingsBinder rows, RemoteContentRuleViewModel rule)
    {
        var entries = new List<SettingsMenuEntry>();
        foreach (var option in rule.PolicyOptions)
        {
            if (option.Policy is not { } policy) continue;
            entries.Add(new(option.Title, () => AccountSettingsParts.Run(rule.SetPolicyCommand.ExecuteAsync(policy), ReportError),
                IsChecked: policy == rule.Policy));
        }
        entries.Add(new(Translator.Buttons_Delete, () => AccountSettingsParts.Run(VM.RemoveRuleCommand.ExecuteAsync(rule), ReportError), IsDestructive: true));

        var more = AccountSettingsParts.MoreButton(Ctx, rows, AccountSettingsParts.ActionLabel(Translator.More, rule.DisplayName), entries);

        var card = new WinoSettingsCard(Ctx, rule.DisplayName, null, WinoIconGlyph.None, more)
        {
            Value = rule.PolicyText,
            LeadingView = AccountSettingsParts.Glyph(Ctx, rule.IsDomain ? WinoIconGlyph.Globe : WinoIconGlyph.Person, Resource.Dimension.wino_glyph_m)
        };
        card.ContentDescription = $"{rule.DisplayName}, {rule.PolicyText}, {rule.KindText}";
        return card;
    }
}

using System.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Intelligence;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// What the reader's Wino Intelligence card offers for the shown message (Windows MailRenderingPage HeaderActions and the
/// embedded MailSuggestionPresenter): the lead action at the start of the card's row and, in the opened card, every fact
/// with its actions. Actions look like links. Nothing can be dismissed; the ViewModel ignores dismissals for this reader.
/// </summary>
internal sealed partial class MailReaderView
{
    private readonly Gtk.Button _leadButton = Gtk.Button.New();
    private readonly Gtk.Label _leadGlyph = WinoIcons.Label(WinoIconGlyph.None, 14);
    private readonly Gtk.Label _leadText = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _leadKind = Gtk.Label.New(string.Empty);
    private readonly Gtk.Label _leadValue = Gtk.Label.New(string.Empty);
    private readonly Gtk.Box _leadStatus = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly Gtk.Label _leadStatusText = Gtk.Label.New(string.Empty);
    private readonly Gtk.Box _factRows = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
    private readonly List<MailSuggestionViewModel> _watchedSuggestions = [];
    private readonly List<IDisposable> _factSubscriptions = [];
    private PropertyChangedEventHandler? _suggestionChanged;

    private void BuildIntelligenceActions(WinoIntelligenceHeader header)
    {
        _leadButton.AddCssClass("flat");
        _leadButton.AddCssClass("wino-intelligence-lead");
        _leadButton.SetValign(Gtk.Align.Center);
        _leadText.SetEllipsize(Pango.EllipsizeMode.End);
        _leadText.SetMaxWidthChars(32);
        _leadKind.AddCssClass("dim-label");
        _leadValue.AddCssClass("heading");
        _leadValue.SetEllipsize(Pango.EllipsizeMode.End);
        _leadValue.SetMaxWidthChars(28);
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        foreach (var part in (Gtk.Widget[])[_leadGlyph, _leadText, _leadKind, _leadValue]) content.Append(part);
        _leadButton.SetChild(content);
        Bindings.Own(GtkSignals.OnClicked(_leadButton, () =>
        {
            if (ViewModel.PrimarySuggestion is { } primary) Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(primary.PrimaryAction));
        }));

        var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 14);
        check.AddCssClass("success");
        _leadStatusText.AddCssClass("dim-label");
        _leadStatusText.AddCssClass("caption");
        _leadStatus.Append(check);
        _leadStatus.Append(_leadStatusText);
        _leadStatus.AccessibleRole = Gtk.AccessibleRole.Status;

        var lead = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        lead.Append(_leadButton);
        lead.Append(_leadStatus);
        header.LeadContent = lead;

        var title = Gtk.Label.New(Translator.MailSuggestion_Header);
        title.AddCssClass("caption-heading");
        title.AddCssClass("dim-label");
        title.SetXalign(0);
        title.SetMarginBottom(2);
        var expanded = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        expanded.Append(title);
        expanded.Append(_factRows);
        header.ExpandedContent = expanded;

        Bind.BindAny(static vm => new LeadSnapshot(vm.IsPrimaryActionButton, vm.IsPrimaryActionStatus, vm.IsPrimaryActionRequired,
                vm.IsPrimaryLabelFact, vm.IsPrimaryLabelPlain, vm.PrimaryActionLabel, vm.PrimaryActionGlyph, vm.PrimaryLineKind,
                vm.PrimaryLineValue, vm.PrimaryActionTooltip, vm.PrimaryActionAutomationName, vm.HasSuggestions, vm.HasExpandedSuggestions,
                vm.PrimaryLineDetail),
            ApplyLead);

        _suggestionChanged = (_, e) =>
        {
            if (e.PropertyName is nameof(MailSuggestionViewModel.IsChecked) or nameof(MailSuggestionViewModel.DoneText)) RunOnUI(RebuildFactRows);
        };
        Bind.BindCollection(ViewModel.Suggestions, RebuildFactRows);
        Bindings.Own(new ActionDisposable(() =>
        {
            UnwatchSuggestions();
            foreach (var subscription in _factSubscriptions) subscription.Dispose();
            _factSubscriptions.Clear();
        }));
    }

    private void ApplyLead(LeadSnapshot lead)
    {
        _leadButton.SetVisible(lead.IsButton);
        _leadStatus.SetVisible(lead.IsStatus);
        _leadStatusText.SetText(lead.Label);
        WinoA11y.Label(_leadStatus, lead.Label);

        WinoIcons.SetGlyph(_leadGlyph, WinoIcons.Glyph(lead.Glyph));
        _leadGlyph.SetVisible(lead.Glyph != WinoIconGlyph.None);
        _leadText.SetText(lead.Label);
        _leadText.SetVisible(lead.IsPlain || lead.IsRequired);
        if (lead.IsRequired) _leadText.AddCssClass("heading");
        else _leadText.RemoveCssClass("heading");
        _leadKind.SetText(lead.LineKind);
        _leadKind.SetVisible(lead.IsFact);
        _leadValue.SetText(lead.LineValue);
        _leadValue.SetVisible(lead.IsFact);
        if (lead.IsFact) _leadButton.AddCssClass("wino-intelligence-lead-fact");
        else _leadButton.RemoveCssClass("wino-intelligence-lead-fact");
        _leadButton.SetTooltipText(string.IsNullOrWhiteSpace(lead.Tooltip) ? null : lead.Tooltip);
        WinoA11y.Rename(_leadButton, lead.AutomationName);
        SyncIntelligenceHeader();
    }

    private void RebuildFactRows()
    {
        if (_intelligenceDisposed) return;
        UnwatchSuggestions();
        foreach (var subscription in _factSubscriptions) subscription.Dispose();
        _factSubscriptions.Clear();
        while (_factRows.GetFirstChild() is { } child) _factRows.Remove(child);

        var items = ViewModel.Suggestions.Where(static item => item is not null).ToArray();
        for (var index = 0; index < items.Length; index++)
        {
            var suggestion = items[index];
            suggestion.PropertyChanged += _suggestionChanged;
            _watchedSuggestions.Add(suggestion);
            var isLead = index == 0;
            // The first fact is the card's lead button; its row is shown only when it offers other actions too.
            if (isLead && suggestion.Actions.Count < 2) continue;
            _factRows.Append(FactRow(suggestion, isLead));
        }
        SyncIntelligenceHost();
    }

    private Gtk.Widget FactRow(MailSuggestionViewModel suggestion, bool isLead)
    {
        var what = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        what.SetValign(Gtk.Align.Center);
        what.SetTooltipText(suggestion.SourceText);
        var icon = WinoIcons.Label(suggestion.Glyph, 12);
        icon.AddCssClass("dim-label");
        what.Append(icon);
        var kind = Gtk.Label.New(suggestion.KindLabel);
        kind.AddCssClass("dim-label");
        what.Append(kind);
        var value = Gtk.Label.New(suggestion.Title);
        value.AddCssClass("heading");
        value.SetEllipsize(Pango.EllipsizeMode.End);
        value.SetMaxWidthChars(32);
        value.SetSelectable(true);
        what.Append(value);
        if (!string.IsNullOrWhiteSpace(suggestion.Location))
        {
            var location = Gtk.Label.New(suggestion.Location);
            location.AddCssClass("dim-label");
            location.SetEllipsize(Pango.EllipsizeMode.End);
            location.SetMaxWidthChars(24);
            what.Append(location);
        }

        var actions = Adw.WrapBox.New();
        actions.SetChildSpacing(12);
        actions.SetValign(Gtk.Align.Center);
        if (suggestion.IsChecked && !isLead)
        {
            var state = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            state.AccessibleRole = Gtk.AccessibleRole.Status;
            var check = WinoIcons.Label(WinoIconGlyph.Checkmark, 14);
            check.AddCssClass("success");
            var done = Gtk.Label.New(suggestion.DoneText ?? Translator.MailSuggestion_Copied);
            done.AddCssClass("dim-label");
            state.Append(check);
            state.Append(done);
            WinoA11y.Label(state, done.GetText() ?? string.Empty);
            actions.Append(state);
        }
        else
        {
            for (var index = isLead ? 1 : 0; index < suggestion.Actions.Count; index++)
                actions.Append(ActionLink(suggestion, suggestion.Actions[index]));
        }

        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 16);
        row.SetSizeRequest(-1, 28);
        what.SetHexpand(false);
        row.Append(what);
        row.Append(actions);
        return row;
    }

    private Gtk.Button ActionLink(MailSuggestionViewModel suggestion, MailSuggestionAction action)
    {
        var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        content.Append(WinoIcons.Label(action.Glyph, 14));
        content.Append(Gtk.Label.New(action.Label));
        var button = Gtk.Button.New();
        button.AddCssClass("flat");
        button.AddCssClass("wino-intelligence-link");
        button.SetValign(Gtk.Align.Center);
        button.SetChild(content);
        button.SetTooltipText(suggestion.SourceText);
        WinoA11y.Rename(button, $"{action.Label}, {suggestion.AccessibleName}");
        _factSubscriptions.Add(GtkSignals.OnClicked(button, () => Observe(ViewModel.InvokeSuggestionActionCommand.ExecuteAsync(action))));
        return button;
    }

    private void UnwatchSuggestions()
    {
        foreach (var suggestion in _watchedSuggestions) suggestion.PropertyChanged -= _suggestionChanged;
        _watchedSuggestions.Clear();
    }

    /// <summary>Copies the ViewModel's lead line and the presenter's visibility onto the card, and shows its slot.</summary>
    private void SyncIntelligenceHost()
    {
        if (_intelligenceDisposed || _intelligence is not { } presenter || _intelligenceHeader is not { } header) return;
        var vm = ViewModel;
        var hasRows = _factRows.GetFirstChild() is not null;
        header.SetHost(new WinoIntelligenceHostState(presenter.IsVisible, vm.HasSuggestions, vm.HasExpandedSuggestions && hasRows,
            vm.PrimaryLineKind, vm.PrimaryLineValue, vm.PrimaryLineDetail));
        _intelligenceSlot.SetVisible((presenter.IsVisible || vm.HasSuggestions) && !header.IsRowEmpty);
        _header.SetIntelligenceCorner(header.CornerRoot.GetVisible() && presenter.IsVisible);
    }

    private readonly record struct LeadSnapshot(bool IsButton, bool IsStatus, bool IsRequired, bool IsFact, bool IsPlain, string Label,
        WinoIconGlyph Glyph, string LineKind, string LineValue, string Tooltip, string AutomationName, bool HasSuggestions,
        bool HasExpandedSuggestions, string LineDetail);
}

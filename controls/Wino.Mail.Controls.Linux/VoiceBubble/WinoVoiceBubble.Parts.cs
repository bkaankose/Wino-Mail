using System.Globalization;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.VoiceBubble;
using Wino.Mail.Controls.Linux.Common;
using Wino.Presentation.Linux;

namespace Wino.Mail.Controls.Linux.VoiceBubble;

public sealed partial class WinoVoiceBubble
{
    private const int ChoiceListHeight = 216;
    private const int GroupIconSize = 24;

    private readonly List<IDisposable> _stepSubscriptions = [];
    private readonly List<IDisposable> _choiceSubscriptions = [];
    private readonly List<(VoiceBubbleStepGroup Group, Gtk.CheckButton Toggle)> _groupToggles = [];
    private readonly List<Gtk.Button?> _choiceButtons = [];

    private Gtk.Box _stepsPanel = null!;
    private Gtk.Box _stepsList = null!;
    private Gtk.Button _stepsConfirm = null!;
    private Gtk.Button _stepsDecline = null!;

    private Gtk.Box _questionPanel = null!;
    private Gtk.Label _questionHeading = null!;
    private Gtk.SearchEntry _questionSearch = null!;
    private Gtk.ScrolledWindow _choiceScroller = null!;
    private Gtk.Box _choiceList = null!;
    private Gtk.Label _questionEmpty = null!;
    private Gtk.Label _questionCaption = null!;
    private Gtk.Button _questionCancel = null!;
    private List<VoiceBubbleChoice> _choices = [];
    private int _selectedChoice = -1;
    private string _questionFilter = string.Empty;

    private enum GlyphKind
    {
        Success,
        Error,
        Warning,
        Question
    }

    /// <summary>Replaces the question's choices in one batch and selects the first one that can be picked.</summary>
    public void SetChoices(List<VoiceBubbleChoice> choices)
    {
        DisposeChoiceSubscriptions();
        while (_choiceList.GetFirstChild() is { } child) _choiceList.Remove(child);
        _choiceButtons.Clear();
        _choices = choices;
        _selectedChoice = -1;

        foreach (var choice in choices)
        {
            if (choice.IsHeader)
            {
                var header = HStack(6);
                if (choice.Account is { } account) header.Append(new WinoAccountIcon(16) { Account = account }.Root);
                var title = Gtk.Label.New(choice.Title);
                title.AddCssClass("caption-heading");
                title.AddCssClass("dim-label");
                title.SetXalign(0);
                title.SetEllipsize(Pango.EllipsizeMode.End);
                header.Append(title);
                header.SetMarginTop(8);
                header.SetMarginBottom(2);
                header.SetMarginStart(6);
                _choiceList.Append(header);
                _choiceButtons.Add(null);
                continue;
            }

            var content = HStack(8);
            if (choice.HasItemAccount && choice.Account is { } itemAccount) content.Append(new WinoAccountIcon(20) { Account = itemAccount }.Root);
            var texts = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
            texts.SetValign(Gtk.Align.Center);
            var name = Gtk.Label.New(choice.Title);
            name.SetXalign(0);
            name.SetEllipsize(Pango.EllipsizeMode.End);
            texts.Append(name);
            if (choice.HasDetail)
            {
                var detail = Gtk.Label.New(choice.Detail);
                detail.AddCssClass("caption");
                detail.AddCssClass("dim-label");
                detail.SetXalign(0);
                detail.SetEllipsize(Pango.EllipsizeMode.End);
                texts.Append(detail);
            }
            content.Append(texts);

            var button = Gtk.Button.New();
            button.SetChild(content);
            button.AddCssClass("flat");
            button.AddCssClass("wino-voice-bubble-choice");
            WinoA11y.Label(button, choice.HasDetail ? $"{choice.Title}, {choice.Detail}" : choice.Title);
            var picked = choice;
            _choiceSubscriptions.Add(GtkSignals.OnClicked(button, () => ChoiceSelected?.Invoke(this, picked)));
            _choiceList.Append(button);
            _choiceButtons.Add(button);
        }

        _questionEmpty.SetVisible(choices.Count == 0);
        SelectChoiceAt(choices.FindIndex(static choice => choice.IsItem));
    }

    /// <summary>Empties the filter box for a new question without raising <see cref="QuestionFilterChanged"/>.</summary>
    public void ClearQuestionFilter()
    {
        _questionFilter = string.Empty;
        _questionSearch.SetText(string.Empty);
    }

    private void BuildStepsPanel()
    {
        _stepsList = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        _stepsConfirm = TextButton(suggested: true, () => ConfirmRequested?.Invoke(this, EventArgs.Empty));
        _stepsDecline = TextButton(suggested: false, () => CancelRequested?.Invoke(this, EventArgs.Empty));
        var buttons = HStack(6, _stepsDecline, _stepsConfirm);
        buttons.SetHalign(Gtk.Align.End);
        _stepsPanel = Gtk.Box.New(Gtk.Orientation.Vertical, 10);
        _stepsPanel.Append(_stepsList);
        _stepsPanel.Append(buttons);
        _stepsPanel.SetSizeRequest(PanelWidth, -1);
        _stepsPanel.SetMarginTop(6);
        _stepsPanel.SetValign(Gtk.Align.Start);
    }

    /// <summary>
    /// The plan as sections per account. With more than one account that has steps, each account gets a check box and
    /// the button confirms only the checked ones.
    /// </summary>
    private void BuildSteps()
    {
        DisposeStepSubscriptions();
        while (_stepsList.GetFirstChild() is { } child) _stepsList.Remove(child);
        _groupToggles.Clear();
        SetButtonText(_stepsConfirm, ConfirmText);
        SetButtonText(_stepsDecline, DeclineText);
        _stepsConfirm.SetSensitive(true);

        if (ConfirmationGroups is { Count: > 0 } groups)
        {
            var perAccount = groups.Count(static group => group.CanSelect) > 1;
            if (perAccount) SetButtonText(_stepsConfirm, ConfirmSelectedText);

            foreach (var group in groups)
            {
                var section = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
                if (group.Kind != VoiceBubbleStepGroupKind.None)
                {
                    Gtk.CheckButton? toggle = null;
                    if (perAccount && group.CanSelect)
                    {
                        toggle = Gtk.CheckButton.New();
                        toggle.SetActive(group.IsSelected);
                        toggle.SetValign(Gtk.Align.Center);
                        WinoA11y.Label(toggle, group.Title);
                        var target = group;
                        var box = toggle;
                        _stepSubscriptions.Add(GtkSignals.OnToggled(toggle, () =>
                        {
                            target.IsSelected = box.GetActive();
                            UpdateSelectedConfirm();
                        }));
                        _groupToggles.Add((group, toggle));
                    }
                    section.Append(GroupHeader(group, toggle));
                }

                AddStepRows(section, group.Steps, numbered: group.Steps.Count > 1, useStepNumbers: false);
                foreach (var notice in group.Notices) section.Append(Notice(notice));
                _stepsList.Append(section);
            }
        }
        else if (ConfirmationSteps is { Count: > 0 } steps)
        {
            var section = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
            AddStepRows(section, steps, numbered: true, useStepNumbers: true);
            _stepsList.Append(section);
        }

        UpdateSelectedConfirm();
    }

    private void UpdateSelectedConfirm()
    {
        if (_groupToggles.Count > 0) _stepsConfirm.SetSensitive(_groupToggles.Any(static entry => entry.Group.IsSelected));
    }

    private static Gtk.Widget GroupHeader(VoiceBubbleStepGroup group, Gtk.CheckButton? toggle)
    {
        Gtk.Widget icon;
        if (group.Kind == VoiceBubbleStepGroupKind.Unresolved)
        {
            var warning = Glyph(GlyphKind.Warning);
            warning.SetSizeRequest(GroupIconSize, GroupIconSize);
            icon = warning;
        }
        else
        {
            var stack = new WinoAccountIconStack(GroupIconSize, group.Kind == VoiceBubbleStepGroupKind.Accounts ? 3 : 1);
            stack.SetAccounts([.. group.Accounts]);
            icon = stack.Root;
        }

        var texts = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        texts.SetHexpand(true);
        texts.SetValign(Gtk.Align.Center);
        if (!string.IsNullOrWhiteSpace(group.Title))
        {
            var title = Gtk.Label.New(group.Title);
            title.AddCssClass("heading");
            title.SetXalign(0);
            title.SetEllipsize(Pango.EllipsizeMode.End);
            texts.Append(title);
        }
        if (!string.IsNullOrWhiteSpace(group.Subtitle))
        {
            var subtitle = Gtk.Label.New(group.Subtitle);
            subtitle.AddCssClass("caption");
            subtitle.AddCssClass("dim-label");
            subtitle.SetXalign(0);
            subtitle.SetEllipsize(Pango.EllipsizeMode.End);
            texts.Append(subtitle);
        }

        var row = HStack(8, icon, texts);
        if (toggle is not null) row.Append(toggle);
        WinoA11y.Description(row, string.Join(", ", new[] { group.Title, group.Subtitle }.Where(static text => !string.IsNullOrWhiteSpace(text))));
        return row;
    }

    private static void AddStepRows(Gtk.Box section, IReadOnlyList<VoiceBubbleStep> steps, bool numbered, bool useStepNumbers)
    {
        for (var index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var bodyWidth = numbered ? PanelWidth - 20 : PanelWidth;
            var body = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
            var text = CardLabel(bodyWidth);
            text.SetMarkup(Markup(step.Text));
            body.Append(text);
            if (!string.IsNullOrWhiteSpace(step.Detail))
            {
                var detail = CardLabel(bodyWidth);
                detail.SetText(step.Detail);
                detail.AddCssClass("caption");
                detail.AddCssClass("dim-label");
                body.Append(detail);
            }

            if (!numbered)
            {
                section.Append(body);
                continue;
            }

            var number = Gtk.Label.New((useStepNumbers ? step.Number ?? index + 1 : index + 1).ToString(CultureInfo.CurrentCulture));
            number.AddCssClass("caption-heading");
            number.AddCssClass("dim-label");
            number.SetSizeRequest(14, -1);
            number.SetValign(Gtk.Align.Start);
            section.Append(HStack(6, number, body));
        }
    }

    private Gtk.Widget Notice(string message)
    {
        var text = CardLabel(PanelWidth - 16 - 24);
        text.AddCssClass("caption");
        text.SetMarkup("<span weight=\"600\">" + Escape(NoticeTitle) + "</span> " + Escape(message));
        var glyph = Glyph(GlyphKind.Warning);
        glyph.SetValign(Gtk.Align.Start);
        var row = HStack(8, glyph, text);
        row.AddCssClass("wino-voice-bubble-notice");
        WinoA11y.Description(row, $"{NoticeTitle}. {message}");
        return row;
    }

    private void BuildQuestionPanel()
    {
        _questionHeading = CardLabel(PanelWidth - 24);
        _questionHeading.AddCssClass("heading");
        var questionGlyph = Glyph(GlyphKind.Question);
        questionGlyph.SetValign(Gtk.Align.Start);
        var heading = HStack(8, questionGlyph, _questionHeading);

        _questionSearch = Gtk.SearchEntry.New();
        _questionSearch.SetHexpand(true);
        var search = _questionSearch;
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => search.OnSearchChanged += h, h => search.OnSearchChanged -= h, (_, _) => OnQuestionFilterChanged(search.GetText())));
        _subscriptions.Add(GtkSignals.Connect<Gtk.SearchEntry>(h => search.OnActivate += h, h => search.OnActivate -= h, (_, _) => PickChoice(_selectedChoice)));
        var keys = Gtk.EventControllerKey.New();
        _questionSearch.AddController(keys);
        _subscriptions.Add(GtkSignals.ConnectReturning<Gtk.EventControllerKey, Gtk.EventControllerKey.KeyPressedSignalArgs, bool>(
            h => keys.OnKeyPressed += h, h => keys.OnKeyPressed -= h, (_, args) =>
            {
                if (args.Keyval is Gdk.Constants.KEY_Down or Gdk.Constants.KEY_KP_Down) return MoveChoice(1);
                if (args.Keyval is Gdk.Constants.KEY_Up or Gdk.Constants.KEY_KP_Up) return MoveChoice(-1);
                return false;
            }, false));

        _choiceList = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        _choiceScroller = Gtk.ScrolledWindow.New();
        _choiceScroller.SetPolicy(Gtk.PolicyType.Never, Gtk.PolicyType.Automatic);
        _choiceScroller.SetSizeRequest(PanelWidth, ChoiceListHeight);
        _choiceScroller.SetChild(_choiceList);

        _questionEmpty = Gtk.Label.New(string.Empty);
        _questionEmpty.AddCssClass("caption");
        _questionEmpty.AddCssClass("dim-label");
        _questionEmpty.SetWrap(true);
        _questionEmpty.SetJustify(Gtk.Justification.Center);
        _questionEmpty.SetHalign(Gtk.Align.Center);
        _questionEmpty.SetValign(Gtk.Align.Center);
        _questionEmpty.SetCanTarget(false);
        var list = Gtk.Overlay.New();
        list.SetChild(_choiceScroller);
        list.AddOverlay(_questionEmpty);
        list.AddCssClass("wino-voice-bubble-choices");

        _questionCaption = CardLabel(PanelWidth - 90);
        _questionCaption.AddCssClass("caption");
        _questionCaption.AddCssClass("dim-label");
        _questionCaption.SetHexpand(true);
        _questionCaption.SetValign(Gtk.Align.Center);
        _questionCancel = TextButton(suggested: false, () => CancelRequested?.Invoke(this, EventArgs.Empty));
        var footer = HStack(8, _questionCaption, _questionCancel);

        _questionPanel = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        _questionPanel.Append(heading);
        _questionPanel.Append(_questionSearch);
        _questionPanel.Append(list);
        _questionPanel.Append(footer);
        _questionPanel.SetSizeRequest(PanelWidth, -1);
        _questionPanel.SetMarginTop(6);
        _questionPanel.SetValign(Gtk.Align.Start);
    }

    private void ApplyQuestion()
    {
        _questionHeading.SetText(QuestionText ?? string.Empty);
        WinoA11y.Label(_choiceList, QuestionText);
        _questionSearch.SetVisible(IsQuestionSearchable);
        _questionSearch.SetPlaceholderText(QuestionSearchPlaceholder);
        WinoA11y.Label(_questionSearch, QuestionSearchPlaceholder);
        _questionEmpty.SetText(QuestionEmptyText);
        _questionEmpty.SetVisible(_choices.Count == 0);
        _questionCaption.SetText(QuestionCaption ?? string.Empty);
        _questionCaption.SetVisible(!string.IsNullOrWhiteSpace(QuestionCaption));
        SetButtonText(_questionCancel, QuestionCancelText);
    }

    private void OnQuestionFilterChanged(string filter)
    {
        if (string.Equals(filter, _questionFilter, StringComparison.Ordinal)) return;
        _questionFilter = filter;
        QuestionFilterChanged?.Invoke(this, filter);
    }

    /// <summary>Moves the selection one item up or down, skipping account headers; it stops at either end.</summary>
    private bool MoveChoice(int direction)
    {
        for (var next = _selectedChoice + direction; next >= 0 && next < _choices.Count; next += direction)
        {
            if (!_choices[next].IsItem) continue;
            SelectChoiceAt(next);
            return true;
        }
        return true;
    }

    private void SelectChoiceAt(int index)
    {
        if (_selectedChoice >= 0 && _selectedChoice < _choiceButtons.Count) _choiceButtons[_selectedChoice]?.RemoveCssClass("wino-voice-bubble-choice-selected");
        _selectedChoice = index >= 0 && index < _choiceButtons.Count && _choiceButtons[index] is not null ? index : -1;
        if (_selectedChoice < 0 || _choiceButtons[_selectedChoice] is not { } button) return;
        button.AddCssClass("wino-voice-bubble-choice-selected");
        if (!button.ComputeBounds(_choiceList, out var bounds)) return;
        var adjustment = _choiceScroller.GetVadjustment();
        var top = bounds.GetY();
        var bottom = top + bounds.GetHeight();
        if (top < adjustment.GetValue()) adjustment.SetValue(top);
        else if (bottom > adjustment.GetValue() + adjustment.GetPageSize()) adjustment.SetValue(bottom - adjustment.GetPageSize());
    }

    private void PickChoice(int index)
    {
        if (index >= 0 && index < _choices.Count && _choices[index].IsItem) ChoiceSelected?.Invoke(this, _choices[index]);
    }

    private Gtk.Button? FirstChoiceButton() => _choiceButtons.FirstOrDefault(static button => button is not null);

    private void DisposeStepSubscriptions()
    {
        foreach (var subscription in _stepSubscriptions) subscription.Dispose();
        _stepSubscriptions.Clear();
    }

    private void DisposeChoiceSubscriptions()
    {
        foreach (var subscription in _choiceSubscriptions) subscription.Dispose();
        _choiceSubscriptions.Clear();
    }

    private static Gtk.Box HStack(int spacing, params Gtk.Widget[] children)
    {
        var box = Gtk.Box.New(Gtk.Orientation.Horizontal, spacing);
        foreach (var child in children) box.Append(child);
        return box;
    }

    /// <summary>A wrapping label at its natural width up to about the panel width, for the one-line states.</summary>
    private static Gtk.Label InlineLabel()
    {
        var label = Gtk.Label.New(string.Empty);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        label.SetMaxWidthChars(40);
        label.SetXalign(0);
        label.SetValign(Gtk.Align.Center);
        return label;
    }

    /// <summary>A wrapping label of exactly <paramref name="width"/>, for the card states.</summary>
    private static Gtk.Label CardLabel(int width)
    {
        var label = Gtk.Label.New(string.Empty);
        label.SetWrap(true);
        label.SetWrapMode(Pango.WrapMode.WordChar);
        label.SetMaxWidthChars(1);
        label.SetSizeRequest(width, -1);
        label.SetXalign(0);
        return label;
    }

    private Gtk.Button TextButton(bool suggested, Action clicked)
    {
        var button = Gtk.Button.NewWithLabel(string.Empty);
        if (suggested) button.AddCssClass("suggested-action");
        button.SetValign(Gtk.Align.Center);
        _subscriptions.Add(GtkSignals.OnClicked(button, clicked));
        return button;
    }

    private static void SetButtonText(Gtk.Button button, string text)
    {
        button.SetLabel(text);
        WinoA11y.Label(button, text);
    }

    private static Gtk.Label Glyph(GlyphKind kind)
    {
        var label = WinoIcons.Label(WinoIconGlyph.None, 16);
        label.SetValign(Gtk.Align.Center);
        label.AccessibleRole = Gtk.AccessibleRole.Presentation;
        ApplyGlyph(label, kind);
        return label;
    }

    private static void ApplyGlyph(Gtk.Label label, GlyphKind kind)
    {
        var (glyph, css) = kind switch
        {
            GlyphKind.Success => (WinoIconGlyph.CheckmarkCircleFilled, "wino-voice-bubble-success"),
            GlyphKind.Error => (WinoIconGlyph.DismissCircle, "wino-voice-bubble-error"),
            GlyphKind.Warning => (WinoIconGlyph.Warning, "wino-voice-bubble-warning"),
            _ => (WinoIconGlyph.QuestionCircle, "wino-voice-bubble-question"),
        };
        foreach (var name in (string[])["wino-voice-bubble-success", "wino-voice-bubble-error", "wino-voice-bubble-warning", "wino-voice-bubble-question"])
            label.RemoveCssClass(name);
        label.AddCssClass(css);
        WinoIcons.SetGlyph(label, WinoIcons.Glyph(glyph));
    }

    private static string Escape(string? text) => string.IsNullOrEmpty(text) ? string.Empty : GLib.Functions.MarkupEscapeText(text, -1);

    private static string Markup(VoiceBubbleText? text)
    {
        if (text is null) return string.Empty;
        return string.Concat(text.Spans.Select(static span => span.IsStrong ? "<span weight=\"600\">" + Escape(span.Text) + "</span>" : Escape(span.Text)));
    }
}

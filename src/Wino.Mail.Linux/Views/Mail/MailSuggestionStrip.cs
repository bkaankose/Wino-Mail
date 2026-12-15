using System.Collections.ObjectModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Suggestions;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Bindings;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// The suggestion strip of a message or a draft (Windows <c>MailSuggestionPresenter</c>): a card with "Suggestions", one
/// row of chips and Dismiss all. The whole chip is the click target: a menu chip opens its actions with Dismiss last,
/// any other chip acts at once and offers Dismiss in its context menu. The page runs the actions through the callbacks.
/// </summary>
internal sealed class MailSuggestionStrip : IDisposable
{
    private readonly ObservableCollection<MailSuggestionViewModel> _source;
    private readonly IDispatcher _dispatcher;
    private readonly Action<Exception> _error;
    private readonly Action<MailSuggestionAction> _invoke;
    private readonly Action<MailSuggestionViewModel> _dismiss;
    private readonly BindingScope _bindings = new();
    private readonly Gtk.Box _root = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
    private readonly Gtk.Box _chips = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
    private readonly List<Chip> _chipViews = [];
    private bool _disposed;

    public MailSuggestionStrip(ObservableCollection<MailSuggestionViewModel> source, IDispatcher dispatcher, Action<Exception> error,
        Action<MailSuggestionAction> invoke, Action<MailSuggestionViewModel> dismiss, Action dismissAll)
    {
        WinoLiveObjects.Track(this);
        _source = source;
        _dispatcher = dispatcher;
        _error = error;
        _invoke = invoke;
        _dismiss = dismiss;

        _root.AddCssClass("card");
        _root.AddCssClass(WinoCssClass.SuggestionStrip);
        _root.AccessibleRole = Gtk.AccessibleRole.Group;
        WinoA11y.Label(_root, Translator.MailSuggestion_Header);
        _root.SetVisible(false);

        var sparkle = WinoIcons.Label(WinoIconGlyph.Sparkle, 14);
        sparkle.AddCssClass("accent");
        var header = Gtk.Label.New(Translator.MailSuggestion_Header);
        header.AddCssClass("caption");
        header.AddCssClass("dim-label");
        var title = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
        title.SetValign(Gtk.Align.Center);
        title.SetTooltipText(Translator.MailSuggestion_HeaderTooltip);
        title.Append(sparkle);
        title.Append(header);

        _chips.SetValign(Gtk.Align.Center);
        var scroll = Gtk.ScrolledWindow.New();
        scroll.SetPolicy(Gtk.PolicyType.External, Gtk.PolicyType.Never);
        scroll.SetPropagateNaturalHeight(true);
        scroll.SetHexpand(true);
        scroll.SetValign(Gtk.Align.Center);
        scroll.SetChild(_chips);

        var dismissAllButton = WinoIcons.Button(WinoIconGlyph.Dismiss, Translator.MailSuggestion_DismissAll, 10);
        dismissAllButton.SetValign(Gtk.Align.Center);
        _bindings.Own(GtkSignals.OnClicked(dismissAllButton, dismissAll));

        _root.Append(title);
        _root.Append(scroll);
        _root.Append(dismissAllButton);

        new GtkBinder<ObservableCollection<MailSuggestionViewModel>>(source, _bindings, dispatcher, error).BindCollection(source, Sync);
    }

    public Gtk.Widget Root => _root;

    // At most three chips: rebuilding the row is cheaper than tracking moves.
    private void Sync()
    {
        if (_disposed) return;
        ClearChips();
        foreach (var suggestion in _source)
        {
            var chip = new Chip(this, suggestion);
            _chipViews.Add(chip);
            _chips.Append(chip.Button);
        }

        _root.SetVisible(_chipViews.Count > 0);
    }

    private void ClearChips()
    {
        foreach (var chip in _chipViews)
        {
            _chips.Remove(chip.Button);
            chip.Dispose();
        }

        _chipViews.Clear();
    }

    private void Populate(WinoMenuBuilder menu, MailSuggestionViewModel suggestion, bool withActions)
    {
        if (withActions)
        {
            foreach (var action in suggestion.Actions)
                menu.Item(action.Label, () => _invoke(action), icon: action.IsChosen ? WinoIconGlyph.Checkmark : action.Glyph);

            menu.Separator();
        }

        menu.Item(Translator.MailSuggestion_Dismiss, () => _dismiss(suggestion), icon: WinoIconGlyph.Dismiss);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bindings.Dispose();
        ClearChips();
    }

#if DEBUG
    internal string Describe()
        => $"visible={_root.GetVisible()} " + string.Join(" | ", _source.Select((item, i) => $"{i}:{item.KindLabel} '{item.Title}' kind={item.ChipKind} checked={item.IsChecked}"));
#endif

    /// <summary>One chip: the kind's glyph, the kind, the detail and the icon that says what a click does.</summary>
    private sealed class Chip : IDisposable
    {
        private readonly BindingScope _scope = new();
        private readonly ContextMenuAttachment _contextMenu;

        public Chip(MailSuggestionStrip owner, MailSuggestionViewModel suggestion)
        {
            Button.AddCssClass(WinoCssClass.SuggestionChip);
            Button.SetValign(Gtk.Align.Center);
            Button.SetFocusOnClick(false);
            Button.SetTooltipText(suggestion.AccessibleName);

            var glyph = WinoIcons.Label(suggestion.Glyph, 12);
            glyph.AddCssClass("accent");
            var kind = Gtk.Label.New(suggestion.KindLabel);
            kind.AddCssClass("dim-label");
            var title = Gtk.Label.New(suggestion.Title);
            title.AddCssClass(WinoCssClass.SuggestionChipTitle);
            var end = WinoIcons.Label(suggestion.EndGlyph, 11);
            end.AddCssClass("dim-label");
            end.SetMarginStart(2);

            var content = Gtk.Box.New(Gtk.Orientation.Horizontal, 6);
            content.SetValign(Gtk.Align.Center);
            content.Append(glyph);
            content.Append(kind);
            content.Append(title);
            content.Append(end);
            Button.SetChild(content);
            WinoA11y.Rename(Button, suggestion.AccessibleName);
            if (suggestion.ChipKind == MailSuggestionChipKind.Menu) WinoA11y.HasPopup(Button);

            var menuChip = suggestion.ChipKind == MailSuggestionChipKind.Menu;
            _scope.Own(GtkSignals.OnClicked(Button, () =>
            {
                if (menuChip)
                {
                    var menu = WinoMenus.Create();
                    owner.Populate(menu, suggestion, withActions: true);
                    ContextMenu.Show(Button, menu.Build(), 0, Button.GetHeight());
                }
                else
                {
                    owner._invoke(suggestion.Actions[0]);
                }
            }));
            _contextMenu = ContextMenu.Attach(Button, menu => owner.Populate(menu, suggestion, withActions: menuChip));

            new GtkBinder<MailSuggestionViewModel>(suggestion, _scope, owner._dispatcher, owner._error)
                .Bind(nameof(MailSuggestionViewModel.EndGlyph), static item => item.EndGlyph, value => WinoIcons.SetGlyph(end, WinoIcons.Glyph(value)));
        }

        public Gtk.Button Button { get; } = Gtk.Button.New();

        public void Dispose()
        {
            _contextMenu.Dispose();
            _scope.Dispose();
        }
    }
}

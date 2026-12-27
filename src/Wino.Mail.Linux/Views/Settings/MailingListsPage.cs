using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.Linux.Views.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › Mailing lists (Windows MailingListsPage): Receiving and Unsubscribed, and in Receiving the select all
/// check button with Unsubscribe for the selected senders. Each sender is one row with its state and its actions.
/// </summary>
internal sealed class MailingListsPage(MailingListsPageViewModel viewModel, WinoViewServices services, LinuxSenderPictureProvider pictures)
    : SettingsPageView<MailingListsPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    // As on the sender rules page: a screenful of rows per main-loop turn, so a long list does not block the page.
    private const int RowsPerTurn = 24;

    private readonly List<RowList> _lists = [];

    private sealed record Row(SettingsBinder Binder, Gtk.ListBoxRow Widget, WinoContactPicture Picture);

    // A sender that moves to the other tab keeps its view model, so each list has rows of its own.
    private sealed class RowList(Gtk.ListBox widget)
    {
        public Gtk.ListBox Widget { get; } = widget;
        public List<MailingListRowViewModel> Shown { get; } = [];
        public Dictionary<MailingListRowViewModel, Row> Rows { get; } = new(ReferenceEqualityComparer.Instance);
    }

#if DEBUG
    internal static MailingListsPage? DebugCurrent { get; private set; }

    internal MailingListsPageViewModel DebugViewModel => ViewModel;
#endif

    public string? PageTitle => Translator.MailingLists_Title;

    public string? PageDescription => Translator.MailingLists_PageDescription;

    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var notice = WinoSettingsRows.Action(Translator.MailingLists_NotDownloadedTitle, null, WinoIconGlyph.Info);
        Settings.Bind(vm, nameof(vm.DownloadNotice), static s => s.DownloadNotice, value =>
        {
            if (value.Length > 0) notice.SetSubtitle(value);
            notice.SetVisible(value.Length > 0);
        });
        AddGroup(null, notice, ScanRow());

        var top = Adw.PreferencesGroup.New();
        top.Add(Tabs());
        Page.Page.Add(top);

        var receiving = Adw.PreferencesGroup.New();
        receiving.Add(Header());
        receiving.Add(List(vm.Receiving, Translator.MailingLists_TabReceiving));
        Settings.Visible(receiving, vm, nameof(vm.IsReceivingVisible), static s => s.IsReceivingVisible);
        Page.Page.Add(receiving);

        var unsubscribed = Adw.PreferencesGroup.New();
        unsubscribed.Add(List(vm.Unsubscribed, Translator.MailingLists_TabUnsubscribed));
        Settings.Visible(unsubscribed, vm, nameof(vm.IsUnsubscribedVisible), static s => s.IsUnsubscribedVisible);
        Page.Page.Add(unsubscribed);

        Settings.Visible(EmptyGroup(WinoIconGlyph.News, Translator.MailingLists_NotScanned, Translator.MailingLists_NotScannedDescription),
            vm, nameof(vm.IsNotScanned), static s => s.IsNotScanned);
        Settings.Visible(EmptyGroup(WinoIconGlyph.News, Translator.MailingLists_Empty, Translator.MailingLists_EmptyDescription),
            vm, nameof(vm.IsNothingFound), static s => s.IsNothingFound);
        Settings.Visible(EmptyGroup(WinoIconGlyph.CheckmarkCircle, Translator.MailingLists_UnsubscribedEmpty, Translator.MailingLists_UnsubscribedEmptyDescription),
            vm, nameof(vm.IsUnsubscribedEmpty), static s => s.IsUnsubscribedEmpty);

        EventHandler<string?> pictureChanged = (_, address) => PictureChanged(address);
        pictures.PictureChanged += pictureChanged;
        Settings.Own(new ActionDisposable(() => pictures.PictureChanged -= pictureChanged));
#if DEBUG
        DebugCurrent = this;
#endif
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        foreach (var row in _lists.SelectMany(static list => list.Rows.Values)) row.Binder.Scope.Dispose();
        _lists.Clear();
        return base.DeactivateAsync();
    }

    private Adw.ActionRow ScanRow()
    {
        var vm = ViewModel;
        var row = WinoSettingsRows.Action(Translator.MailingLists_ScanTitle, null, WinoIconGlyph.Find);
        Settings.Bind(vm, nameof(vm.ScanText), static s => s.ScanText, value => row.SetSubtitle(value));

        var bar = Gtk.ProgressBar.New();
        bar.SetValign(Gtk.Align.Center);
        bar.SetSizeRequest(80, -1);
        WinoA11y.Label(bar, Translator.MailingLists_ScanTitle);
        Settings.Visible(bar, vm, nameof(vm.IsScanning), static s => s.IsScanning);
        Settings.Bind(vm, nameof(vm.ScanProgress), static s => s.ScanProgress, value => bar.SetFraction(value / 100d));
        WinoSettingsRows.Suffix(row, bar);

        var button = Settings.Button(Translator.MailingLists_Scan, vm.ToggleScanCommand);
        Settings.Bind(vm, nameof(vm.ScanButtonText), static s => s.ScanButtonText, value => button.SetLabel(value));
        WinoSettingsRows.Suffix(row, button);
        return row;
    }

    private Adw.ToggleGroup Tabs()
    {
        var vm = ViewModel;
        var tabs = Adw.ToggleGroup.New();
        foreach (var label in new[] { Translator.MailingLists_TabReceiving, Translator.MailingLists_TabUnsubscribed })
        {
            var toggle = Adw.Toggle.New();
            toggle.SetLabel(label);
            tabs.Add(toggle);
        }
        tabs.SetHalign(Gtk.Align.Start);
        WinoA11y.Label(tabs, Translator.MailingLists_TabsName);
        Settings.Bind(vm, nameof(vm.IsUnsubscribedTab), static s => s.IsUnsubscribedTab, value => tabs.SetActive(value ? 1u : 0u));
        Settings.Own(GtkSignals.OnNotify(tabs, "active", () => vm.IsUnsubscribedTab = tabs.GetActive() == 1));
        return tabs;
    }

    private Gtk.Box Header()
    {
        var vm = ViewModel;
        var all = Gtk.CheckButton.New();
        all.SetValign(Gtk.Align.Center);
        WinoA11y.LabelWithTooltip(all, Translator.MailingLists_SelectAll);
        var showing = false;
        void ShowState(bool? selected)
        {
            showing = true;
            try
            {
                all.SetInconsistent(selected is null);
                all.SetActive(selected == true);
            }
            finally { showing = false; }
        }
        Settings.Bind(vm, nameof(vm.AllSelected), static s => s.AllSelected, ShowState);
        Settings.Own(GtkSignals.OnToggled(all, () =>
        {
            if (showing) return;
            vm.ToggleSelectAll();
            // A click moves the check button to its own next state first, which is not always the page's.
            ShowState(vm.AllSelected);
        }));
        Settings.Enabled(all, vm, nameof(vm.CanChooseRows), static s => s.CanChooseRows);

        var text = Gtk.Label.New(string.Empty);
        text.AddCssClass("dim-label");
        text.SetXalign(0);
        text.SetHexpand(true);
        text.SetEllipsize(Pango.EllipsizeMode.End);
        Settings.Bind(vm, nameof(vm.HeaderText), static s => s.HeaderText, value => text.SetText(value));

        var header = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);
        header.SetMarginStart(12);
        header.SetMarginEnd(12);
        header.SetMarginBottom(6);
        header.Append(all);
        header.Append(text);
        header.Append(Settings.Button(Translator.Unsubscribe, vm.UnsubscribeSelectedCommand, suggested: true));
        return header;
    }

    private Adw.PreferencesGroup EmptyGroup(WinoIconGlyph glyph, string heading, string description)
    {
        var content = Gtk.Box.New(Gtk.Orientation.Vertical, 8);
        content.SetMarginTop(24);
        content.SetMarginBottom(24);
        var icon = new WinoIcon(glyph, 32).Root;
        icon.AddCssClass("dim-label");
        content.Append(icon);
        var title = Gtk.Label.New(heading);
        title.AddCssClass("heading");
        content.Append(title);
        var text = WinoSettingsRows.Caption(description);
        text.SetXalign(0.5f);
        text.SetJustify(Gtk.Justification.Center);
        content.Append(text);
        return AddGroup(null, WinoSettingsRows.Custom(content, heading)).Root;
    }

    private Gtk.ListBox List(System.Collections.ObjectModel.ObservableCollection<MailingListRowViewModel> items, string label)
    {
        var widget = Gtk.ListBox.New();
        widget.AddCssClass("boxed-list");
        widget.SetSelectionMode(Gtk.SelectionMode.None);
        WinoA11y.Label(widget, label);
        var list = new RowList(widget);
        _lists.Add(list);
        MainLoop.Coalescer? rest = null;
        void Refresh() => Rebuild(list, items, () => rest?.Request());
        rest = new MainLoop.Coalescer(Refresh);
        Settings.Own(rest);
        Settings.Collection(items, Refresh);
        return widget;
    }

    /// <summary>Takes out the rows that left, adds new ones and moves the rest into the list's order, so a row that stays keeps the focus.</summary>
    private void Rebuild(RowList list, IReadOnlyCollection<MailingListRowViewModel> items, Action continueLater)
    {
        if (IsReleased) return;
        var shown = list.Shown;
        var target = items.ToList();
        var keep = new HashSet<MailingListRowViewModel>(target, ReferenceEqualityComparer.Instance);
        for (var index = shown.Count - 1; index >= 0; index--)
        {
            if (keep.Contains(shown[index])) continue;
            if (list.Rows.Remove(shown[index], out var gone))
            {
                list.Widget.Remove(gone.Widget);
                gone.Binder.Scope.Dispose();
            }
            shown.RemoveAt(index);
        }

        var created = 0;
        for (var index = 0; index < target.Count; index++)
        {
            var item = target[index];
            if (index < shown.Count && ReferenceEquals(shown[index], item)) continue;
            if (shown.Remove(item)) list.Widget.Remove(list.Rows[item].Widget);
            else
            {
                if (created++ == RowsPerTurn)
                {
                    continueLater();
                    return;
                }
                list.Rows[item] = BuildRow(item);
            }
            list.Widget.Insert(list.Rows[item].Widget, index);
            shown.Insert(index, item);
        }
    }

    private void PictureChanged(string? address)
    {
        foreach (var (item, row) in _lists.SelectMany(static list => list.Rows))
        {
            if (address is null || address == LinuxSenderPictureProvider.Normalize(item.Address)) row.Picture.Picture = pictures.Get(item.Address);
        }
    }

    private Row BuildRow(MailingListRowViewModel item)
    {
        var rows = Settings.Child();
        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 12);

        var select = Gtk.CheckButton.New();
        select.SetValign(Gtk.Align.Center);
        rows.Bind(item, nameof(item.SelectAutomationName), static s => s.SelectAutomationName, value => WinoA11y.Label(select, value));
        rows.Bind(item, nameof(item.IsSelected), static s => s.IsSelected, value => select.SetActive(value));
        rows.Own(GtkSignals.OnToggled(select, () => item.IsSelected = select.GetActive()));
        rows.Enabled(select, item, nameof(item.CanSelect), static s => s.CanSelect);
        rows.Visible(select, item, nameof(item.IsReceiving), static s => s.IsReceiving);
        line.Append(select);

        var picture = new WinoContactPicture(32) { Picture = pictures.Get(item.Address) };
        rows.Bind(item, nameof(item.Name), static s => s.Name, value => picture.SetIdentity(value, item.Address));
        picture.Root.SetValign(Gtk.Align.Center);
        line.Append(picture.Root);

        var name = Text();
        rows.Bind(item, nameof(item.Name), static s => s.Name, value => name.SetText(value));
        var caption = Text("caption", "dim-label");
        rows.Bind(item, nameof(item.Caption), static s => s.Caption, value =>
        {
            caption.SetText(value);
            caption.SetTooltipText(value);
        });
        var status = new StatusLabel();
        status.Root.SetMarginStart(0);
        rows.Bind(item, nameof(item.StatusText), static s => s, s =>
        {
            status.Root.SetVisible(s.HasStatus);
            status.Apply(s.StatusText, s.IsWarning ? StatusTone.Caution : StatusTone.Neutral, s.IsWorking);
        });
        var text = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        text.SetHexpand(true);
        text.SetValign(Gtk.Align.Center);
        text.Append(name);
        text.Append(caption);
        text.Append(status.Root);
        line.Append(text);

        var secondary = ActionButton(rows, item, nameof(item.SecondaryAction), static s => (s.SecondaryText, s.SecondaryAutomationName, s.HasSecondary), static s => s.SecondaryAction);
        secondary.AddCssClass("flat");
        // Two buttons do not fit next to the text in a narrow window; there the second one goes on its own line.
        var actions = Adw.WrapBox.New();
        actions.SetChildSpacing(6);
        actions.SetLineSpacing(6);
        actions.SetAlign(1);
        actions.SetValign(Gtk.Align.Center);
        actions.Append(secondary);
        actions.Append(ActionButton(rows, item, nameof(item.PrimaryAction), static s => (s.PrimaryText, s.PrimaryAutomationName, s.HasPrimary), static s => s.PrimaryAction));
        line.Append(actions);

        var row = WinoSettingsRows.Custom(line, item.Name);
        rows.Bind(item, nameof(item.Name), static s => s.Name, value => WinoA11y.Rename(row, value));
        return new Row(rows, row, picture);
    }

    private static Gtk.Label Text(params string[] classes)
    {
        var label = Gtk.Label.New(string.Empty);
        label.SetXalign(0);
        label.SetEllipsize(Pango.EllipsizeMode.End);
        foreach (var name in classes) label.AddCssClass(name);
        return label;
    }

    private Gtk.Button ActionButton(SettingsBinder rows, MailingListRowViewModel item, string property,
        Func<MailingListRowViewModel, (string Text, string Label, bool Visible)> read, Func<MailingListRowViewModel, MailingListRowAction> action)
    {
        var button = Gtk.Button.New();
        button.SetValign(Gtk.Align.Center);
        rows.Own(GtkSignals.OnClicked(button, () => Observe(ViewModel.ExecuteAsync(item, action(item)))));
        rows.Bind(item, property, read, value =>
        {
            button.SetVisible(value.Visible);
            if (!value.Visible) return;
            button.SetLabel(value.Text);
            WinoA11y.Label(button, value.Label);
        });
        return button;
    }
}

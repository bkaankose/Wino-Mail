using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › Mail › Mailing lists (Windows MailingListsPage): Receiving and Unsubscribed, and in Receiving the select
/// all checkbox with Unsubscribe for the selected senders. Each sender is one card with its state and its actions.
/// </summary>
public sealed class MailingListsPageViewController(MailingListsPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, MacSenderPictureProvider pictures)
    : SettingsPageViewController<MailingListsPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double RowHeight = 56;
    private const double RowSpacing = 4;
    private readonly Dictionary<MailingListRowViewModel, SenderRow> _rows = new(ReferenceEqualityComparer.Instance);

    public string? PageTitle => Translator.MailingLists_Title;
    public string? PageDescription => Translator.MailingLists_PageDescription;
    public event EventHandler? PageTitleChanged { add { } remove { } }

    private sealed record SenderRow(BindingScope Scope, NSView View, WinoContactPicture Picture);

    protected override void BuildPage()
    {
        var vm = ViewModel;

        var notice = InfoBar(WinoInfoBarSeverity.Informational, Translator.MailingLists_NotDownloadedTitle, null);
        notice.IsClosable = false;
        Bind.Bind(vm, nameof(vm.DownloadNotice), s => s.DownloadNotice, value =>
        {
            if (value.Length > 0) notice.Message = value;
            notice.Hidden = value.Length == 0;
        });
        Add(notice);
        Add(ScanCard());

        var tabs = Bind.Segmented(vm, [Translator.MailingLists_TabReceiving, Translator.MailingLists_TabUnsubscribed],
            nameof(vm.IsUnsubscribedTab), s => s.IsUnsubscribedTab ? 1 : 0, (s, index) => s.IsUnsubscribedTab = index == 1);
        tabs.ControlSize = NSControlSize.Regular;
        WinoAccessibility.Label(tabs, Translator.MailingLists_TabsName);
        var tabLine = WinoLayout.HStack(0, tabs, WinoLayout.Spacer());
        tabLine.EdgeInsets = new NSEdgeInsets(0, 0, 4, 0);
        Add(tabLine);

        Bind.Visible(Add(Header()), vm, nameof(vm.IsReceivingVisible), s => s.IsReceivingVisible);

        var receiving = new RowTable(vm.Receiving, SenderCard, Translator.MailingLists_TabReceiving);
        Bind.Visible(Add(receiving), vm, nameof(vm.IsReceivingVisible), s => s.IsReceivingVisible);
        Bind.Collection(vm.Receiving, () => Refresh(receiving));
        var unsubscribed = new RowTable(vm.Unsubscribed, SenderCard, Translator.MailingLists_TabUnsubscribed);
        Bind.Visible(Add(unsubscribed), vm, nameof(vm.IsUnsubscribedVisible), s => s.IsUnsubscribedVisible);
        Bind.Collection(vm.Unsubscribed, () => Refresh(unsubscribed));

        Bind.Visible(Add(EmptyState(WinoIconGlyph.News, Translator.MailingLists_NotScanned, Translator.MailingLists_NotScannedDescription)),
            vm, nameof(vm.IsNotScanned), s => s.IsNotScanned);
        Bind.Visible(Add(EmptyState(WinoIconGlyph.News, Translator.MailingLists_Empty, Translator.MailingLists_EmptyDescription)),
            vm, nameof(vm.IsNothingFound), s => s.IsNothingFound);
        Bind.Visible(Add(EmptyState(WinoIconGlyph.CheckmarkCircle, Translator.MailingLists_UnsubscribedEmpty, Translator.MailingLists_UnsubscribedEmptyDescription)),
            vm, nameof(vm.IsUnsubscribedEmpty), s => s.IsUnsubscribedEmpty);

        EventHandler<string?> pictureChanged = (_, address) => PictureChanged(address);
        pictures.PictureChanged += pictureChanged;
        Bindings.Own(new ActionDisposable(() => pictures.PictureChanged -= pictureChanged));
#if DEBUG
        MailingListsDebug.Current = new WeakReference<MailingListsPageViewModel>(vm);
#endif
    }

    private WinoSettingsCard ScanCard()
    {
        var vm = ViewModel;
        var bar = new NSProgressIndicator
        {
            Style = NSProgressIndicatorStyle.Bar, Indeterminate = false, MinValue = 0, MaxValue = 100,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        bar.WidthAnchor.ConstraintEqualTo(120).Active = true;
        WinoAccessibility.Label(bar, Translator.MailingLists_ScanTitle);
        Bind.Visible(bar, vm, nameof(vm.IsScanning), s => s.IsScanning);
        Bind.Bind(vm, nameof(vm.ScanProgress), s => s.ScanProgress, value => bar.DoubleValue = value);

        var button = Bind.Button(Translator.MailingLists_Scan, vm.ToggleScanCommand);
        Bind.Bind(vm, nameof(vm.ScanButtonText), s => s.ScanButtonText, value => button.Title = value);

        var content = WinoLayout.HStack(WinoSettingsStyle.IconGap, bar, button);
        content.Alignment = NSLayoutAttribute.CenterY;
        var card = new WinoSettingsCard(Translator.MailingLists_ScanTitle, vm.ScanText, WinoIconGlyph.Find, content);
        Bind.Bind(vm, nameof(vm.ScanText), s => s.ScanText, value => card.Description = value);
        return card;
    }

    private NSView Header()
    {
        var vm = ViewModel;
        var all = WinoCheckbox.Create(string.Empty);
        all.AllowsMixedState = true;
        WinoAccessibility.Label(all, Translator.MailingLists_SelectAll);
        all.ToolTip = Translator.MailingLists_SelectAll;
        void ShowState(bool? selected) => all.State = selected switch
        {
            true => NSCellStateValue.On,
            false => NSCellStateValue.Off,
            _ => NSCellStateValue.Mixed
        };
        Bind.Bind(vm, nameof(vm.AllSelected), s => s.AllSelected, ShowState);
        Bind.OnActivated(all, () =>
        {
            vm.ToggleSelectAll();
            // A click moves the checkbox to its own next state first, which is not always the page's.
            ShowState(vm.AllSelected);
        });
        Bind.Enabled(all, vm, nameof(vm.CanChooseRows), s => s.CanChooseRows);

        var text = Bind.Label(vm, nameof(vm.HeaderText), s => s.HeaderText, WinoStyle.Body, WinoStyle.SecondaryText);
        var unsubscribe = Bind.Button(Translator.Unsubscribe, vm.UnsubscribeSelectedCommand, primary: true);
        var header = WinoLayout.HStack(WinoSettingsStyle.IconGap, all, text, WinoLayout.Spacer(), unsubscribe);
        header.Alignment = NSLayoutAttribute.CenterY;
        header.EdgeInsets = new NSEdgeInsets(0, (nfloat)WinoSettingsStyle.CardPadding, 4, (nfloat)WinoSettingsStyle.CardPadding);
        return header;
    }

    private static NSView EmptyState(WinoIconGlyph glyph, string heading, string description)
    {
        var icon = new WinoIconView(glyph, 36, WinoStyle.SecondaryText);
        WinoLayout.Size(icon, 36, 36);
        var title = WinoStyle.Label(heading, NSFont.SystemFontOfSize(15, NSFontWeight.Semibold), WinoStyle.PrimaryText);
        var text = WinoStyle.Label(description, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        text.Alignment = NSTextAlignment.Center;
        text.PreferredMaxLayoutWidth = 360;
        var stack = WinoLayout.VStack(WinoStyle.Space2, icon, title, text);
        stack.Alignment = NSLayoutAttribute.CenterX;
        var surface = Card();
        surface.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints(
        [
            stack.TopAnchor.ConstraintEqualTo(surface.TopAnchor, 48),
            stack.BottomAnchor.ConstraintEqualTo(surface.BottomAnchor, -48),
            stack.CenterXAnchor.ConstraintEqualTo(surface.CenterXAnchor),
            stack.LeadingAnchor.ConstraintGreaterThanOrEqualTo(surface.LeadingAnchor, 24)
        ]);
        WinoAccessibility.Label(surface, heading);
        return surface;
    }

    private static WinoSurfaceView Card() => new()
    {
        Fill = WinoSettingsStyle.CardFill,
        Stroke = WinoSettingsStyle.CardStroke,
        StrokeWidth = 1,
        CornerRadius = WinoSettingsStyle.CardRadius,
        TranslatesAutoresizingMaskIntoConstraints = false
    };

    private void Refresh(RowTable table)
    {
        if (Bindings.IsDisposed) return;
        table.Reload();
        var present = new HashSet<MailingListRowViewModel>(ViewModel.Receiving.Concat(ViewModel.Unsubscribed), ReferenceEqualityComparer.Instance);
        foreach (var gone in _rows.Keys.Where(item => !present.Contains(item)).ToList())
        {
            _rows[gone].Scope.Dispose();
            _rows.Remove(gone);
        }
    }

    private void PictureChanged(string? address)
    {
        foreach (var (item, row) in _rows)
        {
            if (address is null || string.Equals(item.Address, address, StringComparison.OrdinalIgnoreCase))
                row.Picture.Image = pictures.Get(item.Address);
        }
    }

    /// <summary>A card stays with its sender, so a reload keeps its state and the table asks only for the rows on screen.</summary>
    private NSView SenderCard(MailingListRowViewModel item)
    {
        if (!_rows.TryGetValue(item, out var row)) _rows[item] = row = BuildRow(item);
        return row.View;
    }

    private SenderRow BuildRow(MailingListRowViewModel item)
    {
        var scope = Bindings.Own(new BindingScope());
        var rows = Bind.Child(scope);

        var select = rows.Checkbox(item, string.Empty, nameof(item.IsSelected), s => s.IsSelected, (s, value) => s.IsSelected = value);
        rows.Enabled(select, item, nameof(item.CanSelect), s => s.CanSelect);
        rows.Visible(select, item, nameof(item.IsReceiving), s => s.IsReceiving);
        rows.Bind(item, nameof(item.SelectAutomationName), s => s.SelectAutomationName, value => WinoAccessibility.Label(select, value));

        var picture = new WinoContactPicture(32) { Image = pictures.Get(item.Address) };
        rows.Bind(item, nameof(item.Name), s => s.Name, value => picture.SetIdentity(value, item.Address));

        var name = rows.Label(item, nameof(item.Name), s => s.Name, WinoSettingsStyle.CardTitle, WinoStyle.PrimaryText);
        var caption = rows.Label(item, nameof(item.Caption), s => s.Caption, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);
        rows.Bind(item, nameof(item.Caption), s => s.Caption, value => caption.ToolTip = value);
        var text = WinoLayout.VStack(1, name, caption);
        text.Alignment = NSLayoutAttribute.Leading;
        foreach (var view in new NSView[] { name, caption, text })
        {
            view.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
            view.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        }

        var status = new StatusLabelView();
        rows.Bind(item, nameof(item.StatusText), s => s, s =>
        {
            status.Hidden = !s.HasStatus;
            status.Apply(s.StatusText, s.IsWarning ? StatusTone.Caution : StatusTone.Neutral, s.IsWorking);
        });

        var secondary = ActionButton(rows, item, nameof(item.SecondaryAction), s => (s.SecondaryText, s.SecondaryAutomationName, s.HasSecondary), s => s.SecondaryAction);
        var primary = ActionButton(rows, item, nameof(item.PrimaryAction), s => (s.PrimaryText, s.PrimaryAutomationName, s.HasPrimary), s => s.PrimaryAction);
        var trailing = WinoLayout.HStack(WinoStyle.Space2, status, secondary, primary);
        trailing.Alignment = NSLayoutAttribute.CenterY;
        trailing.SetHuggingPriority(751, NSLayoutConstraintOrientation.Horizontal);
        trailing.SetContentCompressionResistancePriority(751, NSLayoutConstraintOrientation.Horizontal);

        var content = WinoLayout.HStack(WinoSettingsStyle.IconGap, select, picture, text, trailing);
        content.Alignment = NSLayoutAttribute.CenterY;
        var card = Card();
        card.AddSubview(content);
        NSLayoutConstraint.ActivateConstraints(
        [
            content.LeadingAnchor.ConstraintEqualTo(card.LeadingAnchor, (nfloat)WinoSettingsStyle.CardPadding),
            content.TrailingAnchor.ConstraintEqualTo(card.TrailingAnchor, -(nfloat)WinoSettingsStyle.CardPadding),
            content.CenterYAnchor.ConstraintEqualTo(card.CenterYAnchor)
        ]);
        card.AccessibilityElement = true;
        card.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        rows.Bind(item, nameof(item.Name), s => s.Name, value => WinoAccessibility.Label(card, value));
        rows.Bind(item, nameof(item.Caption), s => s.Caption, value => WinoAccessibility.Help(card, value));
        return new SenderRow(scope, card, picture);
    }

    private NSButton ActionButton(SettingsBinder rows, MailingListRowViewModel item, string property,
        Func<MailingListRowViewModel, (string Text, string Label, bool Visible)> read, Func<MailingListRowViewModel, MailingListRowAction> action)
    {
        var button = rows.Button(string.Empty, () => Run(ViewModel.ExecuteAsync(item, action(item))));
        rows.Bind(item, property, read, value =>
        {
            button.Hidden = !value.Visible;
            if (!value.Visible) return;
            button.Title = value.Text;
            WinoAccessibility.Label(button, value.Label);
        });
        return button;
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }

    /// <summary>A mailbox can have hundreds of senders; a table builds the cards on screen, a stack builds them all.</summary>
    private sealed class RowTable : NSView
    {
        private readonly NSTableView _table;
        private readonly NSLayoutConstraint _height;
        private readonly Source _source;

        public RowTable(IList<MailingListRowViewModel> items, Func<MailingListRowViewModel, NSView> view, string label)
        {
            TranslatesAutoresizingMaskIntoConstraints = false;
            _source = new Source(items, view);
            _table = new NSTableView
            {
                HeaderView = null,
                RowHeight = (nfloat)RowHeight,
                IntercellSpacing = new CGSize(0, RowSpacing),
                Style = NSTableViewStyle.Plain,
                SelectionHighlightStyle = NSTableViewSelectionHighlightStyle.None,
                BackgroundColor = NSColor.Clear,
                GridStyleMask = NSTableViewGridStyle.None,
                FocusRingType = NSFocusRingType.None,
                UsesAutomaticRowHeights = false,
                ColumnAutoresizingStyle = NSTableViewColumnAutoresizingStyle.FirstColumnOnly
            };
            _table.AddColumn(new NSTableColumn("row") { ResizingMask = NSTableColumnResizing.Autoresizing });
            _table.DataSource = _source;
            _table.Delegate = _source;
            WinoAccessibility.Label(_table, label);

            var scroll = new PassThroughScrollView
            {
                DocumentView = _table,
                HasVerticalScroller = false,
                HasHorizontalScroller = false,
                DrawsBackground = false,
                BorderType = NSBorderType.NoBorder,
                AutomaticallyAdjustsContentInsets = false,
                VerticalScrollElasticity = NSScrollElasticity.None,
                HorizontalScrollElasticity = NSScrollElasticity.None,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            scroll.ContentView.DrawsBackground = false;
            WinoLayout.Fill(scroll, this);
            _height = HeightAnchor.ConstraintEqualTo(1);
            _height.Active = true;
        }

        public void Reload()
        {
            _table.ReloadData();
            _height.Constant = (nfloat)Math.Max(_source.Count * (RowHeight + RowSpacing), 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _table.DataSource = null;
                _table.Delegate = null;
                _source.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class Source(IList<MailingListRowViewModel> items, Func<MailingListRowViewModel, NSView> makeView) : NSTableViewDataSource, INSTableViewDelegate
        {
            public int Count => items.Count;

            public override nint GetRowCount(NSTableView tableView) => items.Count;

            [Export("tableView:viewForTableColumn:row:")]
            public NSView GetViewForItem(NSTableView tableView, NSTableColumn? tableColumn, nint row)
            {
                var index = (int)row;
                var view = index >= 0 && index < items.Count ? makeView(items[index]) : new NSView();
                // The table sizes cell views by frame; their contents use Auto Layout inside.
                view.TranslatesAutoresizingMaskIntoConstraints = true;
                view.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
                return view;
            }

            [Export("tableView:shouldSelectRow:")]
            public bool ShouldSelectRow(NSTableView tableView, nint row) => false;
        }

        /// <summary>The page scroll view keeps wheel scrolling while the pointer is over the list.</summary>
        private sealed class PassThroughScrollView : NSScrollView
        {
            public override void ScrollWheel(NSEvent theEvent) => NextResponder?.ScrollWheel(theEvent);
        }
    }
}

#if DEBUG
/// <summary>
/// mailing-lists (state) · mailing-lists scan · mailing-lists tab receiving|unsubscribed · mailing-lists all · mailing-lists select NAME ·
/// mailing-lists run · mailing-lists primary|secondary NAME.
/// </summary>
internal static class MailingListsDebug
{
    internal static WeakReference<MailingListsPageViewModel>? Current { get; set; }

    public static void Register() => MacDebugBridge.Register("mailing-lists", args =>
    {
        if (Current is null || !Current.TryGetTarget(out var vm)) return Task.FromResult("no page");
        var row = vm.Receiving.Concat(vm.Unsubscribed).FirstOrDefault(item => item.Name == string.Join(' ', args.Skip(1)));
        switch (args)
        {
            case ["tab", var tab]: vm.IsUnsubscribedTab = tab == "unsubscribed"; break;
            case ["scan"]: vm.ToggleScanCommand.Execute(null); break;
            case ["all"]: vm.ToggleSelectAll(); break;
            case ["run"]: _ = vm.UnsubscribeSelectedCommand.ExecuteAsync(null); break;
            case ["select", ..] when row is not null: row.IsSelected = !row.IsSelected; break;
            case ["primary", ..] when row is not null: _ = vm.ExecuteAsync(row, row.PrimaryAction); break;
            case ["secondary", ..] when row is not null: _ = vm.ExecuteAsync(row, row.SecondaryAction); break;
            case []: break;
            default: return Task.FromResult("unknown verb or sender");
        }
        return Task.FromResult($"unsubscribedTab={vm.IsUnsubscribedTab} selected={vm.SelectedCount} all={vm.AllSelected} bulk={vm.IsBulkRunning} scan={vm.ScanText} notice={vm.DownloadNotice} "
            + string.Join(" | ", vm.Receiving.Concat(vm.Unsubscribed).Select(item => $"{item.Name} [{item.Caption}] {item.StatusText} {item.PrimaryText}/{item.SecondaryText}")));
    });
}
#endif

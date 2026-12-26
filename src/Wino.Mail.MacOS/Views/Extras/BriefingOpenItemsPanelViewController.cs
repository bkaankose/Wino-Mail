using System.Collections.Specialized;
using System.ComponentModel;
using AppKit;
using CoreGraphics;
using Foundation;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Extras;

/// <summary>
/// The daily briefing of the Mac (Windows BriefingOpenItemsPanel) over the shared <see cref="BriefingOpenItemsPanelViewModel"/>:
/// a 48pt header, the sign-in code card while a code is valid, the four categories (To do, Waiting, Good to know, Done),
/// then the time sections of the selected category with their one-row cards, and the Undo bar. It floats over the right
/// edge like the agenda; it loads when it becomes visible and tells the ViewModel when it is hidden, so the shell can toggle
/// <see cref="NSView.Hidden"/>. Nothing depends on hover: every action is a visible control or in the card's menu.
/// </summary>
public sealed class BriefingOpenItemsPanelViewController : NSViewController, IBriefingCardHost
{
    public const double PanelWidth = 400;

    private readonly BriefingOpenItemsPanelViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly Action _close;
    private readonly List<BriefingOpenItemSectionViewModel> _observedSections = [];
    private readonly List<BriefingCategoryTile> _tiles = [];

    private NSStackView _list = null!;
    private NSScrollView _scroll = null!;
    private NSTextField _empty = null!;
    private NSView _codeCard = null!;
    private NSTextField _codeDetails = null!;
    private NSTextField _code = null!;
    private NSView _undoBar = null!;
    private NSTextField _undoMessage = null!;
    private WinoIconView? _headerIcon;
    private bool _rebuildQueued;
    private bool _visible;
    private bool _disposed;

    public BriefingOpenItemsPanelViewController(BriefingOpenItemsPanelViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger, Action close)
    {
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        _logger = logger;
        _close = close;
        _viewModel.PropertyChanged += ViewModelPropertyChanged;
        _viewModel.Sections.CollectionChanged += SectionsChanged;
        _viewModel.CloseRequested += ViewModelCloseRequested;
    }

    public BriefingOpenItemsPanelViewModel ViewModel => _viewModel;

    public override void LoadView()
    {
        var root = new PanelRootView(this);
        root.WidthAnchor.ConstraintEqualTo((nfloat)PanelWidth).Active = true;
        WinoAccessibility.Label(root, Translator.DailyBriefing_Title);
        var surface = new SidePanelSurfaceView();
        WinoLayout.Fill(surface, root);

        var icon = _headerIcon = new WinoIconView(WinoIconGlyph.DailyBriefing, 18, WinoStyle.Accent);
        var title = WinoStyle.Label(Translator.DailyBriefing_Title, WinoStyle.BodyStrong);
        title.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        title.AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
        var close = IconButton(WinoIconGlyph.Dismiss, 14, Translator.DailyBriefing_ClosePane);
        close.Activated += (_, _) => _close();
        var header = WinoLayout.HStack(8, icon, title, close);
        header.Alignment = NSLayoutAttribute.CenterY;
        header.EdgeInsets = new NSEdgeInsets(0, 16, 0, 8);
        header.HeightAnchor.ConstraintEqualTo(48).Active = true;

        _codeCard = BuildCodeCard();
        var categories = BuildCategories();

        var content = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        _list = WinoLayout.VStack(6);
        _list.Alignment = NSLayoutAttribute.Leading;
        _list.EdgeInsets = new NSEdgeInsets(4, 12, 12, 12);
        var document = new FlippedView();
        document.AddSubview(_list);
        _scroll = new NSScrollView
        {
            DocumentView = document,
            HasVerticalScroller = true,
            AutohidesScrollers = true,
            DrawsBackground = false,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        NSLayoutConstraint.ActivateConstraints(
        [
            _list.LeadingAnchor.ConstraintEqualTo(document.LeadingAnchor),
            _list.TrailingAnchor.ConstraintEqualTo(document.TrailingAnchor),
            _list.TopAnchor.ConstraintEqualTo(document.TopAnchor),
            document.WidthAnchor.ConstraintEqualTo(_scroll.ContentView.WidthAnchor),
            document.HeightAnchor.ConstraintGreaterThanOrEqualTo(_list.HeightAnchor)
        ]);
        WinoLayout.Fill(_scroll, content);

        _empty = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        _empty.Alignment = NSTextAlignment.Center;
        _empty.PreferredMaxLayoutWidth = (nfloat)(PanelWidth - 64);
        _empty.TranslatesAutoresizingMaskIntoConstraints = false;
        content.AddSubview(_empty);
        NSLayoutConstraint.ActivateConstraints(
        [
            _empty.CenterXAnchor.ConstraintEqualTo(content.CenterXAnchor),
            _empty.TopAnchor.ConstraintEqualTo(content.TopAnchor, 48),
            _empty.WidthAnchor.ConstraintLessThanOrEqualTo(content.WidthAnchor, 1, -64)
        ]);

        _undoBar = BuildUndoBar();

        var column = WinoLayout.VStack(0, header, _codeCard, categories, content, _undoBar);
        foreach (var row in new NSView[] { header, categories, content })
        {
            row.LeadingAnchor.ConstraintEqualTo(column.LeadingAnchor).Active = true;
            row.TrailingAnchor.ConstraintEqualTo(column.TrailingAnchor).Active = true;
        }
        foreach (var row in new NSView[] { _codeCard, _undoBar })
        {
            row.LeadingAnchor.ConstraintEqualTo(column.LeadingAnchor, 12).Active = true;
            row.TrailingAnchor.ConstraintEqualTo(column.TrailingAnchor, -12).Active = true;
        }
        column.SetCustomSpacing(8, _codeCard);
        column.SetCustomSpacing(8, content);
        content.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Vertical);
        column.EdgeInsets = new NSEdgeInsets(0, 0, 12, 0);
        WinoLayout.Fill(column, surface, 1, 1, 0, 0);
        View = root;

        WinoStyle.AccentChanged += AccentChanged;
        ApplyAll();
        Rebuild();
    }

    private NSView BuildCodeCard()
    {
        _codeDetails = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        _codeDetails.LineBreakMode = NSLineBreakMode.TruncatingTail;
        _code = WinoStyle.Label(string.Empty, NSFont.MonospacedSystemFont(20, NSFontWeight.Semibold), WinoStyle.PrimaryText);
        _code.Selectable = true;
        var text = WinoLayout.VStack(2, _codeDetails, _code);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        var copy = new NSButton { Title = Translator.BriefingOpenItems_Copy, BezelStyle = NSBezelStyle.Rounded, ControlSize = NSControlSize.Small, TranslatesAutoresizingMaskIntoConstraints = false };
        copy.Font = NSFont.SystemFontOfSize(NSFont.SmallSystemFontSize);
        copy.Image = WinoIcons.Image(WinoIconGlyph.Copy, 12);
        copy.ImagePosition = NSCellImagePosition.ImageLeading;
        WinoAccessibility.Label(copy, Translator.BriefingOpenItems_CopyCode);
        copy.Activated += (_, _) => Observe(_viewModel.CopyCodeCommand.ExecuteAsync(null));
        var hide = IconButton(WinoIconGlyph.Dismiss, 11, Translator.BriefingOpenItems_HideCode);
        WinoLayout.Size(hide, 24, 24);
        hide.Activated += (_, _) => Observe(_viewModel.DismissCodeCommand.ExecuteAsync(null));
        var row = WinoLayout.HStack(8, new WinoIconView(WinoIconGlyph.LockClosed, 16, WinoStyle.Accent), text, copy, hide);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.Distribution = NSStackViewDistribution.Fill;
        var card = new WinoSurfaceView
        {
            CornerRadius = 8,
            Fill = WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF, 0.8), WinoStyle.Hex(0xFFFFFF, 0.07)),
            Stroke = WinoStyle.ZoneStroke,
            TranslatesAutoresizingMaskIntoConstraints = false,
            AccessibilityElement = true,
            AccessibilityRole = NSAccessibilityRoles.GroupRole,
            AccessibilityLabel = Translator.BriefingOpenItems_CopyCode
        };
        WinoLayout.Fill(row, card, 10, 12, 10, 6);
        return card;
    }

    private NSView BuildCategories()
    {
        _tiles.Add(new BriefingCategoryTile(BriefingLineGroup.ToDo, WinoIconGlyph.TaskList, Translator.BriefingOpenItems_GroupToDo));
        _tiles.Add(new BriefingCategoryTile(BriefingLineGroup.Waiting, WinoIconGlyph.Clock, Translator.BriefingOpenItems_GroupWaiting));
        _tiles.Add(new BriefingCategoryTile(BriefingLineGroup.GoodToKnow, WinoIconGlyph.Lightbulb, Translator.BriefingOpenItems_GroupGoodToKnow));
        _tiles.Add(new BriefingCategoryTile(BriefingLineGroup.Done, WinoIconGlyph.Checkmark, Translator.BriefingOpenItems_GroupDone));
        foreach (var tile in _tiles)
        {
            var group = tile.Group;
            tile.Clicked += (_, _) => SelectGroup(group);
        }
        var bar = WinoLayout.HStack(4, [.. _tiles]);
        bar.Distribution = NSStackViewDistribution.FillEqually;
        bar.EdgeInsets = new NSEdgeInsets(0, 12, 0, 12);
        bar.AccessibilityElement = true;
        bar.AccessibilityRole = NSAccessibilityRoles.RadioGroupRole;
        bar.AccessibilityLabel = Translator.BriefingOpenItems_Categories;
        var separator = new WinoSeparator { Fill = WinoStyle.ZoneStroke };
        var host = WinoLayout.VStack(6, bar, separator);
        bar.LeadingAnchor.ConstraintEqualTo(host.LeadingAnchor).Active = true;
        bar.TrailingAnchor.ConstraintEqualTo(host.TrailingAnchor).Active = true;
        separator.LeadingAnchor.ConstraintEqualTo(host.LeadingAnchor).Active = true;
        separator.TrailingAnchor.ConstraintEqualTo(host.TrailingAnchor).Active = true;
        return host;
    }

    private NSView BuildUndoBar()
    {
        _undoMessage = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText);
        _undoMessage.LineBreakMode = NSLineBreakMode.TruncatingTail;
        _undoMessage.SetContentHuggingPriorityForOrientation(1, NSLayoutConstraintOrientation.Horizontal);
        _undoMessage.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var undo = new NSButton { Title = Translator.BriefingOpenItems_Undo, BezelStyle = NSBezelStyle.Rounded, TranslatesAutoresizingMaskIntoConstraints = false };
        undo.Activated += (_, _) => Observe(_viewModel.UndoCommand.ExecuteAsync(null));
        var row = WinoLayout.HStack(8, new WinoIconView(WinoIconGlyph.Checkmark, 14, BriefingCategoryColors.Done), _undoMessage, undo);
        row.Alignment = NSLayoutAttribute.CenterY;
        row.Distribution = NSStackViewDistribution.Fill;
        var bar = new WinoSurfaceView
        {
            CornerRadius = 8,
            Fill = WinoStyle.Dynamic(WinoStyle.Hex(0xFFFFFF, 0.92), WinoStyle.Hex(0x3A3A3E, 0.95)),
            Stroke = WinoStyle.ZoneStroke,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false,
            AccessibilityElement = true,
            AccessibilityRole = NSAccessibilityRoles.GroupRole
        };
        WinoLayout.Fill(row, bar, 6, 12, 6, 6);
        return bar;
    }

    private static NSButton IconButton(WinoIconGlyph glyph, double size, string tooltip)
    {
        var button = new NSButton
        {
            Bordered = false,
            Image = WinoIcons.Image(glyph, size),
            ImagePosition = NSCellImagePosition.ImageOnly,
            ToolTip = tooltip,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoAccessibility.Label(button, tooltip);
        WinoLayout.Size(button, 34, 32);
        return button;
    }

    private void SelectGroup(BriefingLineGroup group)
    {
        if (_viewModel.SelectedGroup == group) return;
        _viewModel.SelectedGroup = group;
        _scroll.ContentView.ScrollToPoint(CGPoint.Empty);
        _scroll.ReflectScrolledClipView(_scroll.ContentView);
    }

    private void AccentChanged(object? sender, EventArgs args)
    {
        if (_headerIcon is not null) _headerIcon.Tint = WinoStyle.Accent;
        foreach (var tile in _tiles) tile.RefreshAccent();
    }

    // ---- ViewModel ------------------------------------------------------------------------------------------------

    private void VisibilityChanged(bool visible)
    {
        if (_disposed || visible == _visible) return;
        _visible = visible;
        if (visible) Observe(_viewModel.InitializeAsync());
        else _viewModel.OnClosed();
    }

    private void Observe(Task task) => _ = ObserveAsync(task);

    private async Task ObserveAsync(Task task)
    {
        try { await task; }
        catch (Exception exception) { _logger.CaptureException(exception, nameof(BriefingOpenItemsPanelViewController)); }
    }

    private void ViewModelCloseRequested(object? sender, EventArgs args) => Ui(_close);

    private void Ui(Action action)
    {
        if (NSThread.IsMain) { if (!_disposed) action(); }
        else NSApplication.SharedApplication.BeginInvokeOnMainThread(() => { if (!_disposed) action(); });
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args) => Ui(ApplyAll);

    private void ApplyAll()
    {
        if (!ViewLoaded) return;
        var vm = _viewModel;
        foreach (var tile in _tiles) tile.IsSelected = tile.Group == vm.SelectedGroup;
        _tiles[0].SetState(vm.ToDoName, vm.HasNewToDo);
        _tiles[1].SetState(vm.WaitingName, vm.HasNewWaiting, vm.WaitingCount, vm.WaitingCountText);
        _tiles[2].SetState(vm.GoodToKnowName, vm.HasNewGoodToKnow);
        _tiles[3].SetState(Translator.BriefingOpenItems_GroupDone, false);

        _codeCard.Hidden = !vm.HasCode;
        _code.StringValue = vm.Code;
        _codeDetails.StringValue = vm.CodeDetails;

        _empty.StringValue = vm.EmptyText;
        _empty.Hidden = !vm.IsEmpty;
        _scroll.Hidden = vm.IsEmpty;

        _undoMessage.StringValue = vm.UndoMessage;
        _undoBar.AccessibilityLabel = vm.UndoMessage;
        if (_undoBar.Hidden == vm.IsUndoVisible)
        {
            _undoBar.Hidden = !vm.IsUndoVisible;
            if (vm.IsUndoVisible)
                NSAccessibility.PostNotification(_undoBar, new NSString("AXAnnouncementRequested"),
                    NSDictionary.FromObjectAndKey(new NSString(vm.UndoMessage), NSAccessibilityNotificationUserInfoKeys.AnnouncementKey));
        }
    }

    private void SectionsChanged(object? sender, NotifyCollectionChangedEventArgs args) => QueueRebuild();

    private void SectionItemsChanged(object? sender, NotifyCollectionChangedEventArgs args) => QueueRebuild();

    private void SectionPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(BriefingOpenItemSectionViewModel.IsExpanded)) QueueRebuild();
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued) return;
        _rebuildQueued = true;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            if (!_disposed) Rebuild();
        });
    }

    /// <summary>A section is a few cards, so the list is built again on a change; the scroll position stays.</summary>
    private void Rebuild()
    {
        if (!ViewLoaded) return;
        foreach (var section in _observedSections)
        {
            section.CollectionChanged -= SectionItemsChanged;
            ((INotifyPropertyChanged)section).PropertyChanged -= SectionPropertyChanged;
        }
        _observedSections.Clear();

        var offset = _scroll.ContentView.Bounds.Location;
        foreach (var view in _list.ArrangedSubviews)
        {
            _list.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
            view.Dispose();
        }

        foreach (var section in _viewModel.Sections.ToList())
        {
            section.CollectionChanged += SectionItemsChanged;
            ((INotifyPropertyChanged)section).PropertyChanged += SectionPropertyChanged;
            _observedSections.Add(section);

            if (SectionHeader(section) is { } header) AddRow(header, section == _viewModel.Sections.FirstOrDefault() ? 0 : 8);
            foreach (var item in section.ToList()) AddRow(new BriefingOpenItemCardView(item, this), 0);
        }

        _list.LayoutSubtreeIfNeeded();
        _scroll.ContentView.ScrollToPoint(offset);
        _scroll.ReflectScrolledClipView(_scroll.ContentView);
    }

    private void AddRow(NSView row, double gapBefore)
    {
        row.TranslatesAutoresizingMaskIntoConstraints = false;
        if (gapBefore > 0 && _list.ArrangedSubviews.Length > 0) _list.SetCustomSpacing((nfloat)(6 + gapBefore), _list.ArrangedSubviews[^1]);
        _list.AddArrangedSubview(row);
        row.WidthAnchor.ConstraintEqualTo(_list.WidthAnchor, 1, -24).Active = true;
    }

    /// <summary>
    /// The section's title (Overdue in the critical colour) and Mark all as done; the Older section's title is a disclosure
    /// button. Good to know and Done have untitled sections; Done has no Mark all as done.
    /// </summary>
    private NSView? SectionHeader(BriefingOpenItemSectionViewModel section)
    {
        var hasOpen = section.CanMarkAllDone && (section.IsCollapsible ? section.IsExpanded && section.Count > 0 : section.Count > 0);
        if (!section.HasTitle && !hasOpen) return null;

        NSView title;
        if (section.IsCollapsible)
        {
            var toggle = new NSButton
            {
                Bordered = false,
                Title = section.Title,
                Image = WinoIcons.Image(section.IsExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight, 10, WinoStyle.SecondaryText),
                ImagePosition = NSCellImagePosition.ImageLeading,
                Font = WinoStyle.CaptionStrong,
                ContentTintColor = WinoStyle.SecondaryText,
                TranslatesAutoresizingMaskIntoConstraints = false
            };
            toggle.AttributedTitle = new NSAttributedString(section.Title, new NSStringAttributes { Font = WinoStyle.CaptionStrong, ForegroundColor = WinoStyle.SecondaryText });
            toggle.AccessibilityValue = NSNumber.FromBoolean(section.IsExpanded);
            WinoAccessibility.Label(toggle, section.Title);
            toggle.Activated += (_, _) => _viewModel.ToggleSectionCommand.Execute(section);
            title = toggle;
        }
        else
        {
            var label = WinoStyle.Label(section.Title, WinoStyle.CaptionStrong, section.IsOverdue ? WinoStyle.Critical : WinoStyle.SecondaryText);
            label.AccessibilityRole = NSAccessibilityRoles.StaticTextRole;
            label.Hidden = !section.HasTitle;
            title = label;
        }

        var row = WinoLayout.HStack(8, title, WinoLayout.Spacer());
        row.Alignment = NSLayoutAttribute.CenterY;
        if (hasOpen)
        {
            var markAll = new NSButton { Bordered = false, TranslatesAutoresizingMaskIntoConstraints = false };
            markAll.SetButtonType(NSButtonType.MomentaryChange);
            markAll.AttributedTitle = new NSAttributedString(Translator.BriefingOpenItems_MarkAllDone, new NSStringAttributes { ForegroundColor = WinoStyle.Accent, Font = WinoStyle.Caption });
            markAll.Image = WinoIcons.Image(WinoIconGlyph.CheckmarkCircle, 12, WinoStyle.Accent);
            markAll.ImagePosition = NSCellImagePosition.ImageLeading;
            var name = section.HasTitle ? $"{Translator.BriefingOpenItems_MarkAllDone}, {section.Title}" : Translator.BriefingOpenItems_MarkAllDone;
            WinoAccessibility.Label(markAll, name);
            markAll.Activated += (_, _) => Observe(_viewModel.MarkSectionDoneCommand.ExecuteAsync(section));
            row.AddArrangedSubview(markAll);
        }
        row.HeightAnchor.ConstraintGreaterThanOrEqualTo(22).Active = true;
        return row;
    }

    // ---- cards -----------------------------------------------------------------------------------------------------

    public void OpenMail(BriefingOpenItemViewModel item) => Observe(_viewModel.OpenMailCommand.ExecuteAsync(item));

    public void ExecuteAction(BriefingOpenItemViewModel item) => Observe(_viewModel.ExecuteActionCommand.ExecuteAsync(item));

    public void ToggleDone(BriefingOpenItemViewModel item) => Observe(_viewModel.ToggleDoneCommand.ExecuteAsync(item));

    public NSMenu CreateMenu(BriefingOpenItemViewModel item)
    {
        var menu = new NSMenu { AutoEnablesItems = false };
        menu.AddItem(new NSMenuItem(Translator.DailyBriefing_ActionOpen, (_, _) => OpenMail(item)) { Image = WinoIcons.Image(WinoIconGlyph.Mail, 14) });
        if (item.HasAction)
            menu.AddItem(new NSMenuItem(item.ActionLabel, (_, _) => ExecuteAction(item)) { Image = WinoIcons.Image(item.ActionGlyph, 14) });
        menu.AddItem(new NSMenuItem(item.ToggleLabel, (_, _) => ToggleDone(item)) { Image = WinoIcons.Image(WinoIconGlyph.CheckmarkCircle, 14) });
        if (item.Values.Length > 0)
        {
            menu.AddItem(NSMenuItem.SeparatorItem);
            foreach (var value in item.Values)
                menu.AddItem(new NSMenuItem(value.MenuText, (_, _) => Observe(_viewModel.CopyValueCommand.ExecuteAsync(value))) { Image = WinoIcons.Image(WinoIconGlyph.Copy, 14) });
        }
        return menu;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            WinoStyle.AccentChanged -= AccentChanged;
            _viewModel.PropertyChanged -= ViewModelPropertyChanged;
            _viewModel.Sections.CollectionChanged -= SectionsChanged;
            _viewModel.CloseRequested -= ViewModelCloseRequested;
            foreach (var section in _observedSections)
            {
                section.CollectionChanged -= SectionItemsChanged;
                ((INotifyPropertyChanged)section).PropertyChanged -= SectionPropertyChanged;
            }
            _observedSections.Clear();
            _viewModel.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class FlippedView : NSView
    {
        public FlippedView() => TranslatesAutoresizingMaskIntoConstraints = false;
        public override bool IsFlipped => true;
    }

    /// <summary>Reports window attachment and hidden changes so the controller knows when it is on screen.</summary>
    private sealed class PanelRootView : NSView
    {
        private readonly BriefingOpenItemsPanelViewController _owner;

        public PanelRootView(BriefingOpenItemsPanelViewController owner)
        {
            _owner = owner;
            TranslatesAutoresizingMaskIntoConstraints = false;
            WantsLayer = true;
            Shadow = new NSShadow { ShadowBlurRadius = 24, ShadowOffset = new CGSize(-6, 0), ShadowColor = NSColor.Black.ColorWithAlphaComponent(0.18f) };
        }

        private void Report() => _owner.VisibilityChanged(Window is not null && !IsHiddenOrHasHiddenAncestor);
        public override void ViewDidMoveToWindow() { base.ViewDidMoveToWindow(); Report(); }
        public override void ViewDidHide() { base.ViewDidHide(); Report(); }
        public override void ViewDidUnhide() { base.ViewDidUnhide(); Report(); }
    }
}

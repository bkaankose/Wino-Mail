using System.Collections.Specialized;
using System.ComponentModel;
using UIKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.UIKit;

namespace Wino.Mail.UIKit.Views.Extras;

/// <summary>
/// The daily briefing of iPhone and iPad (Windows BriefingOpenItemsPanel, Mac BriefingOpenItemsPanelViewController) over
/// the shared <see cref="BriefingOpenItemsPanelViewModel"/>: the header with Close, the sign-in code card while a code is
/// valid, the four categories (To do, Waiting, Good to know, Done), the time sections of the selected category with their
/// one-row cards, and the Undo bar above the bottom edge. It loads when it appears and tells the ViewModel when it is
/// gone, so a shell can present it as a sheet or host it as a panel.
/// </summary>
public sealed class BriefingOpenItemsPanelViewController : UIViewController, IBriefingCardHost
{
    /// <summary>The width of the panel when a wide window hosts it beside the content (Windows 400).</summary>
    public const double PanelWidth = 400;

    private readonly BriefingOpenItemsPanelViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly IWinoLogger _logger;
    private readonly Action _close;
    private readonly List<BriefingOpenItemSectionViewModel> _observedSections = [];
    private readonly List<BriefingCategoryTile> _tiles = [];
    private readonly UIStackView _list = WinoLayout.VStack(8);
    private readonly UIScrollView _scroll = new() { TranslatesAutoresizingMaskIntoConstraints = false, AlwaysBounceVertical = true };

    private UILabel _empty = null!;
    private UIView _codeCard = null!;
    private UILabel _codeDetails = null!;
    private UILabel _code = null!;
    private UIView _codeText = null!;
    private UIView _undoBar = null!;
    private UILabel _undoMessage = null!;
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
        var root = new PanelRootView(this) { BackgroundColor = UIColor.SystemGroupedBackground };
        WinoAccessibility.Label(root, Translator.DailyBriefing_Title);

        var icon = _headerIcon = new WinoIconView(WinoIconGlyph.DailyBriefing, 20, WinoStyle.Accent);
        WinoLayout.Size(icon, 20, 20);
        var title = WinoStyle.Label(Translator.DailyBriefing_Title, WinoStyle.Scaled(17, UIFontWeight.Semibold));
        title.AccessibilityTraits = UIAccessibilityTrait.Header;
        title.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        var close = IconButton(WinoIconGlyph.Dismiss, Translator.DailyBriefing_ClosePane);
        close.PrimaryActionTriggered += (_, _) => _close();
        var header = WinoLayout.Insets(WinoLayout.HStack(10, icon, title, close), 0, 16, 0, 8);
        header.Alignment = UIStackViewAlignment.Center;
        header.HeightAnchor.ConstraintEqualTo(52).Active = true;

        _codeCard = BuildCodeCard();
        var categories = BuildCategories();

        _list.Alignment = UIStackViewAlignment.Fill;
        _list.TranslatesAutoresizingMaskIntoConstraints = false;
        _scroll.AddSubview(_list);
        NSLayoutConstraint.ActivateConstraints(
        [
            _list.TopAnchor.ConstraintEqualTo(_scroll.ContentLayoutGuide.TopAnchor, 8),
            _list.BottomAnchor.ConstraintEqualTo(_scroll.ContentLayoutGuide.BottomAnchor, -88),
            _list.LeadingAnchor.ConstraintEqualTo(_scroll.FrameLayoutGuide.LeadingAnchor, 16),
            _list.TrailingAnchor.ConstraintEqualTo(_scroll.FrameLayoutGuide.TrailingAnchor, -16)
        ]);

        _empty = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.SecondaryText, 0);
        _empty.TextAlignment = UITextAlignment.Center;
        _empty.TranslatesAutoresizingMaskIntoConstraints = false;

        _undoBar = BuildUndoBar();

        var column = WinoLayout.VStack(0, header, _codeCard, categories);
        column.Alignment = UIStackViewAlignment.Fill;
        column.SetCustomSpacing(10, _codeCard);
        column.TranslatesAutoresizingMaskIntoConstraints = false;
        foreach (var view in new UIView[] { column, _scroll, _empty, _undoBar }) root.AddSubview(view);
        var guide = root.SafeAreaLayoutGuide;
        NSLayoutConstraint.ActivateConstraints(
        [
            column.TopAnchor.ConstraintEqualTo(guide.TopAnchor, 6),
            column.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor),
            column.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor),
            _scroll.TopAnchor.ConstraintEqualTo(column.BottomAnchor),
            _scroll.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor),
            _scroll.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor),
            _scroll.BottomAnchor.ConstraintEqualTo(root.BottomAnchor),
            _empty.TopAnchor.ConstraintEqualTo(column.BottomAnchor, 48),
            _empty.CenterXAnchor.ConstraintEqualTo(root.CenterXAnchor),
            _empty.WidthAnchor.ConstraintLessThanOrEqualTo(guide.WidthAnchor, 1, -64),
            _undoBar.LeadingAnchor.ConstraintEqualTo(guide.LeadingAnchor, 16),
            _undoBar.TrailingAnchor.ConstraintEqualTo(guide.TrailingAnchor, -16),
            _undoBar.BottomAnchor.ConstraintEqualTo(guide.BottomAnchor, -12)
        ]);
        View = root;

        WinoStyle.AccentChanged += AccentChanged;
        ApplyAll();
        Rebuild();
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        VisibilityChanged(View?.Hidden != true);
    }

    public override void ViewDidDisappear(bool animated)
    {
        base.ViewDidDisappear(animated);
        VisibilityChanged(false);
    }

    private UIView BuildCodeCard()
    {
        _codeDetails = WinoStyle.Label(string.Empty, WinoStyle.Description, WinoStyle.SecondaryText);
        _codeDetails.LineBreakMode = UILineBreakMode.TailTruncation;
        _code = WinoStyle.Label(string.Empty, UIFont.GetMonospacedSystemFont(22, UIFontWeight.Semibold), WinoStyle.PrimaryText);
        var text = WinoLayout.VStack(2, _codeDetails, _code);
        text.Alignment = UIStackViewAlignment.Leading;
        text.SetContentHuggingPriority(1, UILayoutConstraintAxis.Horizontal);
        text.IsAccessibilityElement = true;
        _codeText = text;

        var configuration = UIButtonConfiguration.GrayButtonConfiguration;
        configuration.Title = Translator.BriefingOpenItems_Copy;
        configuration.Image = WinoIcons.Image(WinoIconGlyph.Copy, 14, WinoStyle.Accent);
        configuration.ImagePadding = 4;
        configuration.CornerStyle = UIButtonConfigurationCornerStyle.Capsule;
        configuration.BaseForegroundColor = WinoStyle.Accent;
        var copy = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        copy.AccessibilityLabel = Translator.BriefingOpenItems_CopyCode;
        copy.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
        WinoLayout.Priorities(copy, UILayoutConstraintAxis.Horizontal, 760, 760);
        copy.PrimaryActionTriggered += (_, _) => Observe(_viewModel.CopyCodeCommand.ExecuteAsync(null));
        var hide = IconButton(WinoIconGlyph.Dismiss, Translator.BriefingOpenItems_HideCode);
        hide.PrimaryActionTriggered += (_, _) => Observe(_viewModel.DismissCodeCommand.ExecuteAsync(null));

        var row = WinoLayout.HStack(10, new WinoIconView(WinoIconGlyph.LockClosed, 18, WinoStyle.Accent), text, copy, hide);
        row.Alignment = UIStackViewAlignment.Center;
        row.SetCustomSpacing(2, copy);
        var card = new WinoSurfaceView { CornerRadius = 12, Fill = UIColor.SecondarySystemGroupedBackground, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(row, card, 8, 14, 8, 4);
        var host = new UIView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(card, host, 0, 16, 0, 16);
        return host;
    }

    private UIView BuildCategories()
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
        bar.Distribution = UIStackViewDistribution.FillEqually;
        bar.AccessibilityLabel = Translator.BriefingOpenItems_Categories;
        var separator = new WinoSeparator();
        var host = WinoLayout.VStack(6, bar, separator);
        host.Alignment = UIStackViewAlignment.Fill;
        return WinoLayout.Insets(host, 0, 12, 0, 12);
    }

    private UIView BuildUndoBar()
    {
        _undoMessage = WinoStyle.Label(string.Empty, WinoStyle.Body, WinoStyle.PrimaryText);
        _undoMessage.LineBreakMode = UILineBreakMode.TailTruncation;
        WinoLayout.Priorities(_undoMessage, UILayoutConstraintAxis.Horizontal, 1, 250);
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Title = Translator.BriefingOpenItems_Undo;
        configuration.BaseForegroundColor = WinoStyle.Accent;
        var undo = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        undo.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
        WinoLayout.Priorities(undo, UILayoutConstraintAxis.Horizontal, 760, 760);
        undo.PrimaryActionTriggered += (_, _) => Observe(_viewModel.UndoCommand.ExecuteAsync(null));
        var row = WinoLayout.HStack(10, new WinoIconView(WinoIconGlyph.Checkmark, 16, BriefingCategoryColors.Done), _undoMessage, undo);
        row.Alignment = UIStackViewAlignment.Center;
        var bar = new WinoSurfaceView
        {
            CornerRadius = 14,
            Fill = UIColor.TertiarySystemGroupedBackground,
            Stroke = WinoStyle.ZoneStroke,
            Hidden = true,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        bar.Layer.ShadowColor = UIColor.Black.CGColor;
        bar.Layer.ShadowOpacity = 0.16f;
        bar.Layer.ShadowRadius = 12;
        bar.Layer.ShadowOffset = new CoreGraphics.CGSize(0, 4);
        WinoLayout.Fill(row, bar, 4, 16, 4, 8);
        return bar;
    }

    private static UIButton IconButton(WinoIconGlyph glyph, string label)
    {
        var configuration = UIButtonConfiguration.PlainButtonConfiguration;
        configuration.Image = WinoIcons.Image(glyph, 16, WinoStyle.SecondaryText, label);
        var button = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoAccessibility.Label(button, label);
        WinoLayout.Size(button, 44, 44);
        return button;
    }

    private void SelectGroup(BriefingLineGroup group)
    {
        if (_viewModel.SelectedGroup == group) return;
        _viewModel.SelectedGroup = group;
        _scroll.SetContentOffset(new CoreGraphics.CGPoint(0, -_scroll.AdjustedContentInset.Top), false);
    }

    private void AccentChanged(object? sender, EventArgs args)
    {
        if (_headerIcon is not null) _headerIcon.Tint = WinoStyle.Accent;
        foreach (var tile in _tiles) tile.RefreshAccent();
    }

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
        if (Foundation.NSThread.IsMain) { if (!_disposed) action(); }
        else BeginInvokeOnMainThread(() => { if (!_disposed) action(); });
    }

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args) => Ui(ApplyAll);

    private void ApplyAll()
    {
        if (!IsViewLoaded) return;
        var vm = _viewModel;
        foreach (var tile in _tiles) tile.IsSelected = tile.Group == vm.SelectedGroup;
        _tiles[0].SetState(vm.ToDoName, vm.HasNewToDo);
        _tiles[1].SetState(vm.WaitingName, vm.HasNewWaiting, vm.WaitingCount, vm.WaitingCountText);
        _tiles[2].SetState(vm.GoodToKnowName, vm.HasNewGoodToKnow);
        _tiles[3].SetState(Translator.BriefingOpenItems_GroupDone, false);

        _codeCard.Hidden = !vm.HasCode;
        _code.Text = vm.Code;
        _codeDetails.Text = vm.CodeDetails;
        _codeText.AccessibilityLabel = $"{vm.CodeDetails}, {vm.Code}";

        _empty.Text = vm.EmptyText;
        _empty.Hidden = !vm.IsEmpty;
        _scroll.Hidden = vm.IsEmpty;

        _undoMessage.Text = vm.UndoMessage;
        if (_undoBar.Hidden == vm.IsUndoVisible)
        {
            _undoBar.Hidden = !vm.IsUndoVisible;
            if (vm.IsUndoVisible)
                UIAccessibility.PostNotification(UIAccessibilityPostNotification.Announcement, new Foundation.NSString(vm.UndoMessage));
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
        BeginInvokeOnMainThread(() =>
        {
            _rebuildQueued = false;
            if (!_disposed) Rebuild();
        });
    }

    /// <summary>A section is a few cards, so the list is built again on a change; the scroll position stays.</summary>
    private void Rebuild()
    {
        if (!IsViewLoaded) return;
        foreach (var section in _observedSections)
        {
            section.CollectionChanged -= SectionItemsChanged;
            ((INotifyPropertyChanged)section).PropertyChanged -= SectionPropertyChanged;
        }
        _observedSections.Clear();

        var offset = _scroll.ContentOffset;
        foreach (var view in _list.ArrangedSubviews)
        {
            _list.RemoveArrangedSubview(view);
            view.RemoveFromSuperview();
        }

        var first = true;
        foreach (var section in _viewModel.Sections.ToList())
        {
            section.CollectionChanged += SectionItemsChanged;
            ((INotifyPropertyChanged)section).PropertyChanged += SectionPropertyChanged;
            _observedSections.Add(section);

            if (SectionHeader(section) is { } header)
            {
                if (!first && _list.ArrangedSubviews.Length > 0) _list.SetCustomSpacing(16, _list.ArrangedSubviews[^1]);
                _list.AddArrangedSubview(header);
            }
            foreach (var item in section.ToList()) _list.AddArrangedSubview(new BriefingOpenItemCardView(item, this));
            first = false;
        }

        _list.LayoutIfNeeded();
        _scroll.LayoutIfNeeded();
        var maxY = Math.Max(-_scroll.AdjustedContentInset.Top, _scroll.ContentSize.Height - _scroll.Bounds.Height + _scroll.AdjustedContentInset.Bottom);
        _scroll.SetContentOffset(new CoreGraphics.CGPoint(0, Math.Min(offset.Y, maxY)), false);
    }

    /// <summary>
    /// The section's title (Overdue in the critical colour) and Mark all as done; the Older section's title is a disclosure
    /// button. Good to know and Done have untitled sections; Done has no Mark all as done.
    /// </summary>
    private UIView? SectionHeader(BriefingOpenItemSectionViewModel section)
    {
        var hasOpen = section.CanMarkAllDone && (section.IsCollapsible ? section.IsExpanded && section.Count > 0 : section.Count > 0);
        if (!section.HasTitle && !hasOpen) return null;

        UIView title;
        if (section.IsCollapsible)
        {
            var configuration = UIButtonConfiguration.PlainButtonConfiguration;
            configuration.Title = section.Title;
            configuration.Image = WinoIcons.Image(section.IsExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight, 11, WinoStyle.SecondaryText);
            configuration.ImagePadding = 6;
            configuration.BaseForegroundColor = WinoStyle.SecondaryText;
            configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 0, 0, 0);
            configuration.TitleTextAttributesTransformer = attributes =>
            {
                attributes[UIStringAttributeKey.Font] = WinoStyle.Scaled(13, UIFontWeight.Semibold);
                return attributes;
            };
            var toggle = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
            toggle.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
            toggle.AccessibilityLabel = section.Title;
            toggle.PrimaryActionTriggered += (_, _) => _viewModel.ToggleSectionCommand.Execute(section);
            title = toggle;
        }
        else
        {
            var label = WinoStyle.Label(section.Title, WinoStyle.Scaled(13, UIFontWeight.Semibold), section.IsOverdue ? WinoStyle.Critical : WinoStyle.SecondaryText);
            label.AccessibilityTraits = UIAccessibilityTrait.Header;
            label.Hidden = !section.HasTitle;
            title = label;
        }

        var row = WinoLayout.HStack(8, title, WinoLayout.Spacer());
        row.Alignment = UIStackViewAlignment.Center;
        if (hasOpen)
        {
            var configuration = UIButtonConfiguration.PlainButtonConfiguration;
            configuration.Title = Translator.BriefingOpenItems_MarkAllDone;
            configuration.Image = WinoIcons.Image(WinoIconGlyph.CheckmarkCircle, 14, WinoStyle.Accent);
            configuration.ImagePadding = 4;
            configuration.BaseForegroundColor = WinoStyle.Accent;
            configuration.ContentInsets = new NSDirectionalEdgeInsets(0, 8, 0, 0);
            configuration.TitleTextAttributesTransformer = attributes =>
            {
                attributes[UIStringAttributeKey.Font] = WinoStyle.Scaled(13, UIFontWeight.Medium);
                return attributes;
            };
            var markAll = new UIButton(UIButtonType.System) { Configuration = configuration, TranslatesAutoresizingMaskIntoConstraints = false };
            markAll.HeightAnchor.ConstraintGreaterThanOrEqualTo(44).Active = true;
            markAll.AccessibilityLabel = section.HasTitle ? $"{Translator.BriefingOpenItems_MarkAllDone}, {section.Title}" : Translator.BriefingOpenItems_MarkAllDone;
            markAll.PrimaryActionTriggered += (_, _) => Observe(_viewModel.MarkSectionDoneCommand.ExecuteAsync(section));
            row.AddArrangedSubview(markAll);
        }
        row.HeightAnchor.ConstraintGreaterThanOrEqualTo(32).Active = true;
        return row;
    }

    public void OpenMail(BriefingOpenItemViewModel item) => Observe(_viewModel.OpenMailCommand.ExecuteAsync(item));

    public void ExecuteAction(BriefingOpenItemViewModel item) => Observe(_viewModel.ExecuteActionCommand.ExecuteAsync(item));

    public void ToggleDone(BriefingOpenItemViewModel item) => Observe(_viewModel.ToggleDoneCommand.ExecuteAsync(item));

    public UIMenu CreateMenu(BriefingOpenItemViewModel item)
    {
        var main = new List<UIMenuElement>
        {
            UIAction.Create(Translator.DailyBriefing_ActionOpen, WinoIcons.TemplateImage(WinoIconGlyph.Mail, 18), null, _ => OpenMail(item))
        };
        if (item.HasAction)
            main.Add(UIAction.Create(item.ActionLabel, WinoIcons.Image(item.ActionGlyph, 18).ImageWithRenderingMode(UIImageRenderingMode.AlwaysTemplate), null, _ => ExecuteAction(item)));
        main.Add(UIAction.Create(item.ToggleLabel, WinoIcons.TemplateImage(WinoIconGlyph.CheckmarkCircle, 18), null, _ => ToggleDone(item)));
        var groups = new List<UIMenuElement> { UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline, [.. main]) };
        if (item.Values.Length > 0)
        {
            var copies = item.Values.Select(value => (UIMenuElement)UIAction.Create(value.MenuText, WinoIcons.TemplateImage(WinoIconGlyph.Copy, 18), null,
                _ => Observe(_viewModel.CopyValueCommand.ExecuteAsync(value)))).ToArray();
            groups.Add(UIMenu.Create(string.Empty, null, UIMenuIdentifier.None, UIMenuOptions.DisplayInline, copies));
        }
        return UIMenu.Create([.. groups]);
    }

#if DEBUG
    internal string Dump()
        => $"group {_viewModel.SelectedGroup}, sections {string.Join(" | ", _viewModel.Sections.Select(s => $"{s.Kind}:{s.Count}"))}, code {_viewModel.HasCode}, undo {_viewModel.IsUndoVisible}, empty {_viewModel.IsEmpty}";
#endif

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

    /// <summary>Reports Hidden changes while in a window, so a shell that hides the panel ends the visit.</summary>
    private sealed class PanelRootView(BriefingOpenItemsPanelViewController owner) : UIView
    {
        public override bool Hidden
        {
            get => base.Hidden;
            set
            {
                base.Hidden = value;
                if (Window is not null) owner.VisibilityChanged(!value);
            }
        }
    }
}

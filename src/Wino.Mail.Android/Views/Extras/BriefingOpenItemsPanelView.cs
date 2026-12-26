using System.Collections.Specialized;
using System.ComponentModel;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using AndroidX.Core.View;
using AndroidX.Core.Widget;
using Google.Android.Material.BottomSheet;
using Google.Android.Material.Button;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Intelligence;
using Wino.Mail.Controls.Android.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Android;

namespace Wino.Mail.Android.Views.Extras;

/// <summary>
/// The daily briefing on Android (Windows BriefingOpenItemsPanel, Mac BriefingOpenItemsPanelViewController) over the shared
/// <see cref="BriefingOpenItemsPanelViewModel"/>: the drag handle (bottom sheet only), the header, the sign-in code card while
/// a code is valid, the four categories (To do, Waiting, Good to know, Done), the time sections of the selected category
/// with their one-row cards, and the Undo bar. A tap on a card opens the mail; a long press opens its menu (Open mail, the
/// action, Mark as done and the values to copy). Every control is at least 48 dp tall. It loads when attached and tells the
/// ViewModel when it is detached.
/// </summary>
public sealed class BriefingOpenItemsPanelView : LinearLayout
{
    private readonly BriefingOpenItemsPanelViewModel _viewModel;
    private readonly IDispatcher _dispatcher;
    private readonly List<BriefingOpenItemSectionViewModel> _observedSections = [];
    private readonly List<CategoryTile> _tiles = [];
    private readonly LinearLayout _list;
    private readonly NestedScrollView _scroll;
    private readonly TextView _empty;
    private readonly View _codeCard;
    private readonly TextView _codeDetails;
    private readonly TextView _code;
    private readonly View _undoBar;
    private readonly TextView _undoMessage;
    private bool _attached;
    private bool _rebuildQueued;

    public BriefingOpenItemsPanelView(Context context, BriefingOpenItemsPanelViewModel viewModel, IDispatcher dispatcher, bool showHandle) : base(context)
    {
        _viewModel = viewModel;
        _dispatcher = dispatcher;
        Orientation = global::Android.Widget.Orientation.Vertical;
        ContentDescription = Translator.DailyBriefing_Title;

        if (showHandle) AddView(new BottomSheetDragHandleView(context), new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var header = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetMinimumHeight(WinoTokens.Px(context, Resource.Dimension.wino_m3_briefing_header_height));
        WinoTokens.Pad(header, Resource.Dimension.wino_m3_briefing_header_padding_start, 0, Resource.Dimension.wino_m3_briefing_header_padding_end, 0);
        var glyph = new WinoIconView(context) { Icon = WinoIconGlyph.DailyBriefing, GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_m3_briefing_header_glyph), Gravity = GravityFlags.Center };
        glyph.SetTextColor(WinoColors.Accent(context));
        header.AddView(glyph, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = WinoTokens.Px(context, Resource.Dimension.wino_m3_briefing_header_gap) });
        var title = WinoTokens.Style(new TextView(context) { Text = Translator.DailyBriefing_Title }, WinoTextStyle.TopAppBarTitle);
        title.SetMaxLines(1);
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        ViewCompat.SetAccessibilityHeading(title, true);
        header.AddView(title, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        var close = IconButton(context, WinoIconGlyph.Dismiss, Translator.DailyBriefing_ClosePane);
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        header.AddView(close);
        AddView(header, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _codeCard = BuildCodeCard(context, out _codeDetails, out _code);
        AddView(_codeCard, Margins(context, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent), bottom: true));

        AddView(BuildCategories(context), new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        AddView(Divider(context));

        var content = new FrameLayout(context);
        _list = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical };
        WinoTokens.Pad(_list, Resource.Dimension.wino_m3_briefing_list_padding_horizontal, Resource.Dimension.wino_space_s,
            Resource.Dimension.wino_m3_briefing_list_padding_horizontal, Resource.Dimension.wino_m3_briefing_list_padding_vertical);
        _scroll = new NestedScrollView(context) { FillViewport = true };
        _scroll.AddView(_list, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        content.AddView(_scroll, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        _empty = WinoTokens.Style(new TextView(context) { Gravity = GravityFlags.Center }, WinoTextStyle.BodySecondary);
        int emptyPadding = WinoTokens.Px(context, Resource.Dimension.wino_space_3xl);
        _empty.SetPadding(emptyPadding, emptyPadding, emptyPadding, emptyPadding);
        content.AddView(_empty, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top));
        AddView(content, new LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));

        _undoBar = BuildUndoBar(context, out _undoMessage);
        AddView(_undoBar, Margins(context, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent), bottom: true));
    }

    /// <summary>Close was tapped, or the ViewModel asked to close (opening a mail or starting a reply).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Starts observing the ViewModel and loads the briefing (the panel was shown).</summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _viewModel.PropertyChanged += ViewModelPropertyChanged;
        _viewModel.Sections.CollectionChanged += SectionsChanged;
        _viewModel.CloseRequested += ViewModelCloseRequested;
        ApplyAll();
        Rebuild();
        _ = Observe(_viewModel.InitializeAsync());
    }

    /// <summary>Stops observing; the ViewModel keeps new lines in place until the panel opens again.</summary>
    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _viewModel.PropertyChanged -= ViewModelPropertyChanged;
        _viewModel.Sections.CollectionChanged -= SectionsChanged;
        _viewModel.CloseRequested -= ViewModelCloseRequested;
        UnobserveSections();
        _viewModel.OnClosed();
    }

    /// <summary>One-line labels get a second line when the system text is large, so they keep more than a few letters.</summary>
    private static int LineLimit(Context context) => (context.Resources?.Configuration?.FontScale ?? 1f) > 1.3f ? 2 : 1;

    // ---- chrome ---------------------------------------------------------------------------------------------------

    private View BuildCodeCard(Context context, out TextView details, out TextView code)
    {
        details = WinoTokens.Style(new TextView(context), WinoTextStyle.Caption);
        details.SetMaxLines(LineLimit(context));
        details.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        code = WinoTokens.Style(new TextView(context), WinoTextStyle.Title);
        code.Typeface = Typeface.Monospace;
        code.SetTextIsSelectable(true);
        var text = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical };
        text.AddView(details);
        text.AddView(code);

        var copy = new MaterialButton(context, null, Resource.Attribute.materialButtonOutlinedStyle) { Text = Translator.BriefingOpenItems_Copy, ContentDescription = Translator.BriefingOpenItems_CopyCode };
        copy.SetAllCaps(false);
        copy.Icon = new WinoGlyphDrawable(context, WinoIcons.Glyph(WinoIconGlyph.Copy), WinoTokens.Dp(context, Resource.Dimension.wino_glyph_s), WinoColors.Accent(context));
        copy.Click += (_, _) => _ = Observe(_viewModel.CopyCodeCommand.ExecuteAsync(null));
        var hide = IconButton(context, WinoIconGlyph.Dismiss, Translator.BriefingOpenItems_HideCode);
        hide.Click += (_, _) => _ = Observe(_viewModel.DismissCodeCommand.ExecuteAsync(null));

        var row = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var lockGlyph = new WinoIconView(context) { Icon = WinoIconGlyph.LockClosed, GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_m), Gravity = GravityFlags.Center };
        lockGlyph.SetTextColor(WinoColors.Accent(context));
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_m);
        row.AddView(lockGlyph, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = gap });
        row.AddView(text, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        row.AddView(copy, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginStart = gap });
        row.AddView(hide);
        row.Background = Rounded(context, WinoColors.CardFill(context), WinoColors.CardStroke(context));
        WinoTokens.Pad(row, Resource.Dimension.wino_space_l, Resource.Dimension.wino_space_xs, Resource.Dimension.wino_space_2xs, Resource.Dimension.wino_space_xs);
        return row;
    }

    private View BuildCategories(Context context)
    {
        _tiles.Add(new CategoryTile(context, BriefingLineGroup.ToDo, WinoIconGlyph.TaskList, Translator.BriefingOpenItems_GroupToDo));
        _tiles.Add(new CategoryTile(context, BriefingLineGroup.Waiting, WinoIconGlyph.Clock, Translator.BriefingOpenItems_GroupWaiting));
        _tiles.Add(new CategoryTile(context, BriefingLineGroup.GoodToKnow, WinoIconGlyph.Lightbulb, Translator.BriefingOpenItems_GroupGoodToKnow));
        _tiles.Add(new CategoryTile(context, BriefingLineGroup.Done, WinoIconGlyph.Checkmark, Translator.BriefingOpenItems_GroupDone));
        var bar = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal, ContentDescription = Translator.BriefingOpenItems_Categories };
        WinoTokens.Pad(bar, Resource.Dimension.wino_space_s, 0, Resource.Dimension.wino_space_s, 0);
        foreach (var tile in _tiles)
        {
            var group = tile.Group;
            tile.Click += (_, _) => SelectGroup(group);
            bar.AddView(tile, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        }
        return bar;
    }

    private View BuildUndoBar(Context context, out TextView message)
    {
        message = WinoTokens.Style(new TextView(context), WinoTextStyle.Body);
        message.SetMaxLines(2);
        message.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        var undo = new MaterialButton(context, null, Resource.Attribute.borderlessButtonStyle) { Text = Translator.BriefingOpenItems_Undo };
        undo.SetAllCaps(false);
        undo.SetTextColor(WinoColors.Accent(context));
        undo.Click += (_, _) => _ = Observe(_viewModel.UndoCommand.ExecuteAsync(null));
        var check = new WinoIconView(context) { Icon = WinoIconGlyph.Checkmark, GlyphSize = WinoTokens.Dp(context, Resource.Dimension.wino_glyph_s), Gravity = GravityFlags.Center };
        check.SetTextColor(CategoryColors.Of(context, BriefingLineGroup.Done));
        var bar = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal, Visibility = ViewStates.Gone };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetMinimumHeight(WinoUnits.Dp(context, 48));
        int gap = WinoTokens.Px(context, Resource.Dimension.wino_space_m);
        bar.AddView(check, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { MarginEnd = gap });
        bar.AddView(message, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));
        bar.AddView(undo);
        bar.Background = Rounded(context, WinoColors.SecondaryContainer(context), WinoColors.CardStroke(context));
        WinoTokens.Pad(bar, Resource.Dimension.wino_space_l, 0, Resource.Dimension.wino_space_2xs, 0);
        bar.AccessibilityLiveRegion = AccessibilityLiveRegion.Polite;
        return bar;
    }

    private void SelectGroup(BriefingLineGroup group)
    {
        if (_viewModel.SelectedGroup == group) return;
        _viewModel.SelectedGroup = group;
        _scroll.ScrollTo(0, 0);
    }

    // ---- ViewModel ------------------------------------------------------------------------------------------------

    private void ViewModelCloseRequested(object? sender, EventArgs args) => Ui(() => CloseRequested?.Invoke(this, EventArgs.Empty));

    private void ViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args) => Ui(ApplyAll);

    private void Ui(Action action) => _ = _dispatcher.ExecuteOnUIThread(() => { if (_attached) action(); });

    private void ApplyAll()
    {
        var vm = _viewModel;
        foreach (var tile in _tiles) tile.IsSelected = tile.Group == vm.SelectedGroup;
        _tiles[0].SetState(vm.ToDoName, vm.HasNewToDo);
        _tiles[1].SetState(vm.WaitingName, vm.HasNewWaiting, vm.WaitingCount, vm.WaitingCountText);
        _tiles[2].SetState(vm.GoodToKnowName, vm.HasNewGoodToKnow);
        _tiles[3].SetState(Translator.BriefingOpenItems_GroupDone, false);

        _codeCard.Visibility = vm.HasCode ? ViewStates.Visible : ViewStates.Gone;
        _code.Text = vm.Code;
        _codeDetails.Text = vm.CodeDetails;

        _empty.Text = vm.EmptyText;
        _empty.Visibility = vm.IsEmpty ? ViewStates.Visible : ViewStates.Gone;
        _scroll.Visibility = vm.IsEmpty ? ViewStates.Gone : ViewStates.Visible;

        _undoMessage.Text = vm.UndoMessage;
        _undoBar.Visibility = vm.IsUndoVisible ? ViewStates.Visible : ViewStates.Gone;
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
        Post(() =>
        {
            _rebuildQueued = false;
            if (_attached) Rebuild();
        });
    }

    private void UnobserveSections()
    {
        foreach (var section in _observedSections)
        {
            section.CollectionChanged -= SectionItemsChanged;
            ((INotifyPropertyChanged)section).PropertyChanged -= SectionPropertyChanged;
        }
        _observedSections.Clear();
    }

    /// <summary>A section is a few cards, so the list is built again on a change; the scroll position stays.</summary>
    private void Rebuild()
    {
        if (Context is not { } context) return;
        UnobserveSections();
        int offset = _scroll.ScrollY;
        _list.RemoveAllViews();
        var sections = _viewModel.Sections.ToList();
        foreach (var section in sections)
        {
            section.CollectionChanged += SectionItemsChanged;
            ((INotifyPropertyChanged)section).PropertyChanged += SectionPropertyChanged;
            _observedSections.Add(section);

            if (SectionHeader(context, section) is { } header)
                _list.AddView(header, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = ReferenceEquals(section, sections[0]) ? 0 : WinoTokens.Px(context, Resource.Dimension.wino_space_s)
                });
            foreach (var item in section.ToList())
                _list.AddView(Card(context, item), new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_xs)
                });
        }
        _scroll.Post(() => _scroll.ScrollTo(0, offset));
    }

    /// <summary>
    /// The section's title (Overdue in the critical colour) and Mark all as done; the Older section's title is a toggle.
    /// Good to know and Done have untitled sections; Done has no Mark all as done.
    /// </summary>
    private View? SectionHeader(Context context, BriefingOpenItemSectionViewModel section)
    {
        bool hasOpen = section.CanMarkAllDone && (section.IsCollapsible ? section.IsExpanded && section.Count > 0 : section.Count > 0);
        if (!section.HasTitle && !hasOpen) return null;

        var row = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(WinoUnits.Dp(context, 48));
        View title;
        if (section.IsCollapsible)
        {
            var toggle = new MaterialButton(context, null, Resource.Attribute.borderlessButtonStyle) { Text = section.Title };
            toggle.SetAllCaps(false);
            toggle.SetTextColor(WinoColors.SecondaryText(context));
            toggle.Icon = new WinoGlyphDrawable(context, WinoIcons.Glyph(section.IsExpanded ? WinoIconGlyph.ChevronDown : WinoIconGlyph.ChevronRight),
                WinoTokens.Dp(context, Resource.Dimension.wino_glyph_xs), WinoColors.SecondaryText(context));
            toggle.SetPadding(0, toggle.PaddingTop, WinoTokens.Px(context, Resource.Dimension.wino_space_s), toggle.PaddingBottom);
            ViewCompat.SetStateDescription(toggle, section.IsExpanded ? Translator.WinoIntelligence_Expanded : Translator.WinoIntelligence_Collapsed);
            toggle.Gravity = GravityFlags.Start | GravityFlags.CenterVertical;
            toggle.IconGravity = MaterialButton.IconGravityTextStart;
            toggle.Click += (_, _) => _viewModel.ToggleSectionCommand.Execute(section);
            row.AddView(toggle, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            title = new View(context);
        }
        else
        {
            var label = WinoTokens.Style(new TextView(context) { Text = section.Title }, WinoTextStyle.CaptionStrong);
            label.SetTextColor(section.IsOverdue ? WinoColors.Critical(context) : WinoColors.SecondaryText(context));
            ViewCompat.SetAccessibilityHeading(label, true);
            label.Visibility = section.HasTitle ? ViewStates.Visible : ViewStates.Invisible;
            title = label;
        }
        row.AddView(title, new LayoutParams(0, section.IsCollapsible ? 1 : ViewGroup.LayoutParams.WrapContent, 1));

        if (hasOpen)
        {
            var markAll = new MaterialButton(context, null, Resource.Attribute.borderlessButtonStyle) { Text = Translator.BriefingOpenItems_MarkAllDone };
            markAll.SetAllCaps(false);
            markAll.SetTextColor(WinoColors.Accent(context));
            markAll.Icon = new WinoGlyphDrawable(context, WinoIcons.Glyph(WinoIconGlyph.CheckmarkCircle), WinoTokens.Dp(context, Resource.Dimension.wino_glyph_s), WinoColors.Accent(context));
            markAll.ContentDescription = section.HasTitle ? $"{Translator.BriefingOpenItems_MarkAllDone}, {section.Title}" : Translator.BriefingOpenItems_MarkAllDone;
            markAll.Click += (_, _) => _ = Observe(_viewModel.MarkSectionDoneCommand.ExecuteAsync(section));
            row.AddView(markAll);
        }
        return row;
    }

    /// <summary>
    /// One item: the sender's picture, the title, "sender · date", the action button when the item has one and the Done
    /// circle at the end. A tap opens the mail; a long press opens the menu.
    /// </summary>
    private View Card(Context context, BriefingOpenItemViewModel item)
    {
        var card = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Horizontal, ContentDescription = item.AutomationName };
        card.SetGravity(GravityFlags.CenterVertical);
        card.SetMinimumHeight(WinoUnits.Dp(context, 56));
        var shape = Rounded(context, WinoColors.CardFill(context), WinoColors.CardStroke(context));
        card.Background = new RippleDrawable(ColorStateList.ValueOf(WinoColors.SubtleFill(context)), shape, null);
        WinoTokens.Pad(card, Resource.Dimension.wino_space_m, Resource.Dimension.wino_space_xs, Resource.Dimension.wino_space_3xs, Resource.Dimension.wino_space_xs);

        var picture = new WinoContactPicture(context) { Size = 32, ImportantForAccessibility = ImportantForAccessibility.No };
        picture.SetIdentity(item.HasSender ? item.SenderName : item.Title, string.IsNullOrEmpty(item.SenderAddress) ? item.SenderName : item.SenderAddress);
        int pictureSize = WinoUnits.Dp(context, 32);
        card.AddView(picture, new LayoutParams(pictureSize, pictureSize) { MarginEnd = WinoTokens.Px(context, Resource.Dimension.wino_space_m) });

        var title = WinoTokens.Style(new TextView(context) { Text = item.Title }, WinoTextStyle.Body);
        title.SetTextColor(item.IsDone ? WinoColors.SecondaryText(context) : WinoColors.PrimaryText(context));
        title.SetMaxLines(LineLimit(context));
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        var subtitle = WinoTokens.Style(new TextView(context), WinoTextStyle.Caption);
        subtitle.SetMaxLines(1);
        subtitle.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        subtitle.TextFormatted = Subtitle(context, item);
        subtitle.Visibility = item.HasSender || item.HasDate ? ViewStates.Visible : ViewStates.Gone;
        var text = new LinearLayout(context) { Orientation = global::Android.Widget.Orientation.Vertical, ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants };
        text.AddView(title);
        text.AddView(subtitle);
        card.AddView(text, new LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1));

        if (item.HasAction)
        {
            // An icon button keeps the title readable on a phone; TalkBack and the tooltip name the action and its site.
            var action = new MaterialButton(context, null, Resource.Attribute.materialIconButtonOutlinedStyle)
            {
                ContentDescription = item.ActionToolTip,
                Icon = new WinoGlyphDrawable(context, item.ActionGlyph, WinoTokens.Dp(context, Resource.Dimension.wino_glyph_m), WinoColors.Accent(context)),
                IconGravity = MaterialButton.IconGravityTextStart,
                IconPadding = 0,
                IconTint = ColorStateList.ValueOf(WinoColors.Accent(context))
            };
            AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(action, item.ActionToolTip);
            action.Click += (_, _) => _ = Observe(_viewModel.ExecuteActionCommand.ExecuteAsync(item));
            int actionSize = WinoUnits.Dp(context, 48);
            card.AddView(action, new LayoutParams(actionSize, actionSize) { MarginStart = WinoTokens.Px(context, Resource.Dimension.wino_space_xs) });
        }

        var done = new DoneButton(context, item.IsDone, item.ToggleLabel);
        done.Click += (_, _) => _ = Observe(_viewModel.ToggleDoneCommand.ExecuteAsync(item));
        int doneSize = WinoUnits.Dp(context, 48);
        card.AddView(done, new LayoutParams(doneSize, doneSize));

        card.Click += (_, _) => _ = Observe(_viewModel.OpenMailCommand.ExecuteAsync(item));
        card.LongClick += (_, _) => ShowMenu(card, item);
        ViewCompat.ReplaceAccessibilityAction(card, AndroidX.Core.View.Accessibility.AccessibilityNodeInfoCompat.AccessibilityActionCompat.ActionClick,
            Translator.DailyBriefing_ActionOpen, null);
        return card;
    }

    private static Java.Lang.ICharSequence Subtitle(Context context, BriefingOpenItemViewModel item)
    {
        var builder = new global::Android.Text.SpannableStringBuilder();
        if (item.HasSender) builder.Append(item.SenderName);
        if (item.HasSenderAndDate) builder.Append(" · ");
        if (item.HasDate)
        {
            int start = builder.Length();
            builder.Append(item.DateText);
            if (item.IsDateOverdue)
                builder.SetSpan(new global::Android.Text.Style.ForegroundColorSpan(WinoColors.Critical(context)), start, builder.Length(), global::Android.Text.SpanTypes.ExclusiveExclusive);
        }
        return builder;
    }

    private void ShowMenu(View anchor, BriefingOpenItemViewModel item)
    {
        if (anchor.Context is not { } context) return;
        var popup = new PopupMenu(context, anchor);
        var actions = new List<Action>();
        void AddItem(string title, Action run)
        {
            popup.Menu.Add(0, actions.Count, actions.Count, title);
            actions.Add(run);
        }
        AddItem(Translator.DailyBriefing_ActionOpen, () => _ = Observe(_viewModel.OpenMailCommand.ExecuteAsync(item)));
        if (item.HasAction) AddItem(item.ActionLabel, () => _ = Observe(_viewModel.ExecuteActionCommand.ExecuteAsync(item)));
        AddItem(item.ToggleLabel, () => _ = Observe(_viewModel.ToggleDoneCommand.ExecuteAsync(item)));
        foreach (var value in item.Values) AddItem(value.MenuText, () => _ = Observe(_viewModel.CopyValueCommand.ExecuteAsync(value)));
        popup.MenuItemClick += (_, args) =>
        {
            if (args.Item is { ItemId: var id } && id >= 0 && id < actions.Count) actions[id]();
        };
        popup.Show();
    }

    // ---- helpers --------------------------------------------------------------------------------------------------

    private static async Task Observe(Task task)
    {
        try { await task; }
        catch (Exception exception) { Serilog.Log.Warning(exception, "A daily briefing action failed."); }
    }

    private static LayoutParams Margins(Context context, LayoutParams layout, bool bottom)
    {
        int side = WinoTokens.Px(context, Resource.Dimension.wino_m3_briefing_list_padding_horizontal);
        layout.LeftMargin = side;
        layout.RightMargin = side;
        if (bottom) layout.BottomMargin = WinoTokens.Px(context, Resource.Dimension.wino_space_s);
        return layout;
    }

    private static GradientDrawable Rounded(Context context, Color fill, Color stroke)
    {
        var shape = new GradientDrawable();
        shape.SetColor(fill);
        shape.SetCornerRadius(WinoTokens.PxF(context, Resource.Dimension.wino_radius_medium));
        shape.SetStroke(Math.Max(1, WinoTokens.Px(context, Resource.Dimension.wino_space_hairline)), stroke);
        return shape;
    }

    private static ImageButton IconButton(Context context, WinoIconGlyph glyph, string description)
    {
        var button = new ImageButton(context) { ContentDescription = description };
        AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(button, description);
        button.SetImageDrawable(new WinoGlyphDrawable(context, WinoIcons.Glyph(glyph), WinoTokens.Dp(context, Resource.Dimension.wino_m3_glyph), WinoColors.SecondaryText(context)));
        var circle = new GradientDrawable();
        circle.SetShape(ShapeType.Oval);
        circle.SetColor(Color.White);
        button.Background = new RippleDrawable(ColorStateList.ValueOf(WinoColors.SubtleFill(context)), null, circle);
        int size = WinoTokens.Px(context, Resource.Dimension.wino_m3_icon_button);
        button.LayoutParameters = new LayoutParams(size, size);
        return button;
    }

    private static View Divider(Context context)
    {
        var divider = new View(context);
        divider.SetBackgroundColor(WinoColors.Divider(context));
        divider.LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, WinoTokens.Px(context, Resource.Dimension.wino_space_hairline)));
        return divider;
    }

    /// <summary>The tint of each category (Windows: terracotta, ochre, slate, sage), lighter in dark mode.</summary>
    private static class CategoryColors
    {
        public static Color Of(Context context, BriefingLineGroup group)
        {
            bool dark = WinoColors.IsDark(context);
            return group switch
            {
                BriefingLineGroup.Waiting => WinoColors.Hex(dark ? 0xDDBF73u : 0x8A6A14u),
                BriefingLineGroup.GoodToKnow => WinoColors.Hex(dark ? 0xA9BEDAu : 0x4B6584u),
                BriefingLineGroup.Done => WinoColors.Hex(dark ? 0xA3CDA9u : 0x4C7A54u),
                _ => WinoColors.Hex(dark ? 0xE8A08Au : 0xA14A32u),
            };
        }

        public static Color DoneFill(Context context) => WinoColors.Hex(WinoColors.IsDark(context) ? 0x3F6E48u : 0x4C7A54u);
    }

    /// <summary>
    /// One category: its icon on a tinted circle with the name below, a dot while it has new items, and on Waiting the open
    /// count instead of the dot. The selected one has a stronger tint, a ring and the accent underline. TalkBack reads it as
    /// a selectable tab whose name says when it has new items.
    /// </summary>
    private sealed class CategoryTile : LinearLayout
    {
        private readonly Color _color;
        private readonly GradientDrawable _circle = new();
        private readonly TextView _label;
        private readonly View _dot;
        private readonly TextView _count;
        private readonly GradientDrawable _countFill = new();
        private readonly View _underline;
        private bool _selected;

        public CategoryTile(Context context, BriefingLineGroup group, WinoIconGlyph glyph, string label) : base(context)
        {
            Group = group;
            _color = CategoryColors.Of(context, group);
            Orientation = global::Android.Widget.Orientation.Vertical;
            SetGravity(GravityFlags.CenterHorizontal);
            Clickable = true;
            Focusable = true;
            SetMinimumHeight(WinoUnits.Dp(context, 72));
            Background = new RippleDrawable(ColorStateList.ValueOf(WinoColors.SubtleFill(context)), null, new ColorDrawable(Color.White));
            SetPadding(0, WinoUnits.Dp(context, 6), 0, 0);

            int circleSize = WinoUnits.Dp(context, 40);
            var circleHost = new FrameLayout(context) { ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants };
            _circle.SetShape(ShapeType.Oval);
            var circle = new FrameLayout(context) { Background = _circle };
            var icon = new WinoIconView(context) { Icon = glyph, GlyphSize = 20, Gravity = GravityFlags.Center };
            icon.SetTextColor(_color);
            circle.AddView(icon, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            circleHost.AddView(circle, new FrameLayout.LayoutParams(circleSize, circleSize, GravityFlags.Center));

            var dotShape = new GradientDrawable();
            dotShape.SetShape(ShapeType.Oval);
            dotShape.SetColor(WinoColors.Accent(context));
            _dot = new View(context) { Background = dotShape, Visibility = ViewStates.Gone };
            int dotSize = WinoUnits.Dp(context, 10);
            circleHost.AddView(_dot, new FrameLayout.LayoutParams(dotSize, dotSize, GravityFlags.Top | GravityFlags.End));

            _countFill.SetCornerRadius(WinoUnits.DpF(context, 9));
            _count = WinoTokens.Style(new TextView(context) { Gravity = GravityFlags.Center, Visibility = ViewStates.Gone, Background = _countFill }, WinoTextStyle.Tiny);
            _count.SetMinWidth(WinoUnits.Dp(context, 18));
            _count.SetMinHeight(WinoUnits.Dp(context, 18));
            _count.SetPadding(WinoUnits.Dp(context, 5), 0, WinoUnits.Dp(context, 5), 0);
            circleHost.AddView(_count, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.End));
            int hostWidth = circleSize + WinoUnits.Dp(context, 20);
            AddView(circleHost, new LayoutParams(hostWidth, circleSize + WinoUnits.Dp(context, 4)));

            _label = WinoTokens.Style(new TextView(context) { Text = label, Gravity = GravityFlags.Center, ImportantForAccessibility = ImportantForAccessibility.No }, WinoTextStyle.Caption);
            _label.SetMaxLines(LineLimit(context));
            _label.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
            AddView(_label, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = WinoUnits.Dp(context, 4) });

            var underlineShape = new GradientDrawable();
            underlineShape.SetColor(WinoColors.Accent(context));
            underlineShape.SetCornerRadius(WinoUnits.DpF(context, 1.5f));
            _underline = new View(context) { Background = underlineShape, Visibility = ViewStates.Invisible };
            AddView(_underline, new LayoutParams(WinoUnits.Dp(context, 36), WinoUnits.Dp(context, 3)) { Gravity = GravityFlags.CenterHorizontal, TopMargin = WinoUnits.Dp(context, 6) });

            ViewCompat.SetAccessibilityDelegate(this, new TabDelegate(this));
            ContentDescription = label;
            Apply();
        }

        public BriefingLineGroup Group { get; }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                Apply();
            }
        }

        /// <summary>The dot for new items; Waiting passes its count instead.</summary>
        public void SetState(string accessibleName, bool hasNew, int count = 0, string countText = "")
        {
            ContentDescription = accessibleName;
            bool showCount = count > 0;
            _dot.Visibility = showCount || !hasNew ? ViewStates.Gone : ViewStates.Visible;
            _count.Visibility = showCount ? ViewStates.Visible : ViewStates.Gone;
            _count.Text = countText;
            if (Context is { } context)
            {
                _countFill.SetColor(hasNew ? WinoColors.Accent(context) : WinoColors.SubtleFill(context));
                _count.SetTextColor(hasNew ? WinoColors.OnAccent(context) : WinoColors.SecondaryText(context));
            }
        }

        private void Apply()
        {
            if (Context is not { } context) return;
            _circle.SetColor(WinoColors.WithAlpha(_color, _selected ? 0.24 : 0.13));
            _circle.SetStroke(_selected ? WinoUnits.Dp(context, 1.5f) : 0, _color);
            _label.SetTextColor(_selected ? WinoColors.PrimaryText(context) : WinoColors.SecondaryText(context));
            _label.SetTypeface(null, _selected ? TypefaceStyle.Bold : TypefaceStyle.Normal);
            _underline.Visibility = _selected ? ViewStates.Visible : ViewStates.Invisible;
        }

        private sealed class TabDelegate(CategoryTile tile) : AccessibilityDelegateCompat
        {
            public override void OnInitializeAccessibilityNodeInfo(View? host, AndroidX.Core.View.Accessibility.AccessibilityNodeInfoCompat? info)
            {
                base.OnInitializeAccessibilityNodeInfo(host, info);
                if (info is null) return;
                info.ClassName = "android.widget.RadioButton";
                info.Selected = tile._selected;
            }
        }
    }

    /// <summary>The Done circle: an empty ring on an open item, a filled check in Done (which opens the item again). 48 dp to touch.</summary>
    private sealed class DoneButton : FrameLayout
    {
        public DoneButton(Context context, bool isDone, string label) : base(context)
        {
            ContentDescription = label;
            AndroidX.AppCompat.Widget.TooltipCompat.SetTooltipText(this, label);
            Clickable = true;
            Focusable = true;
            var circle = new GradientDrawable();
            circle.SetShape(ShapeType.Oval);
            circle.SetColor(Color.White);
            Background = new RippleDrawable(ColorStateList.ValueOf(WinoColors.SubtleFill(context)), null, circle);
            var ring = new GradientDrawable();
            ring.SetShape(ShapeType.Oval);
            if (isDone) ring.SetColor(CategoryColors.DoneFill(context));
            else ring.SetStroke(WinoUnits.Dp(context, 1.5f), WinoColors.SecondaryText(context));
            var mark = new FrameLayout(context) { Background = ring };
            if (isDone)
            {
                var check = new WinoIconView(context) { Icon = WinoIconGlyph.Checkmark, GlyphSize = 14, Gravity = GravityFlags.Center };
                check.SetTextColor(Color.White);
                mark.AddView(check, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            }
            int size = WinoUnits.Dp(context, 24);
            AddView(mark, new LayoutParams(size, size, GravityFlags.Center));
            ViewCompat.SetAccessibilityDelegate(this, new ButtonDelegate());
        }

        private sealed class ButtonDelegate : AccessibilityDelegateCompat
        {
            public override void OnInitializeAccessibilityNodeInfo(View? host, AndroidX.Core.View.Accessibility.AccessibilityNodeInfoCompat? info)
            {
                base.OnInitializeAccessibilityNodeInfo(host, info);
                if (info is not null) info.ClassName = "android.widget.Button";
            }
        }
    }
}

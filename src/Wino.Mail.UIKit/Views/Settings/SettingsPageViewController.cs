using System.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Messaging;
using UIKit;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.Controls.UIKit.Common;
using Wino.Mail.Controls.UIKit.Settings;
using Wino.Mail.UIKit.Infrastructure;
using Wino.Mail.UIKit.Views.Contacts;
using Wino.Presentation.Bindings;
using Wino.Presentation.UIKit;
using Wino.Core.Domain.Models.Settings;
using Wino.Core.Domain.Messaging.Client.Navigation;
using Wino.Mail.ViewModels.Common;

namespace Wino.Mail.UIKit.Views.Settings;

/// <summary>Implemented by settings pages whose title follows their content (an account name).</summary>
public interface ISettingsPageTitleSource
{
    string? PageTitle { get; }

    event EventHandler? PageTitleChanged;
}

/// <summary>
/// Base for Settings sheet pages (the Mac SettingsPageViewController): the page fill holding a vertical scroll view, whose content stack follows the readable width (max 836pt), and a <see cref="SettingsBinder"/>
/// owned by the page's binding scope. Pages describe their cards in <see cref="BuildPage"/> in Windows order; every card
/// and expander renders as a settings row on an inset-grouped surface (<see cref="WinoSettingsCard.IsListRow"/>), and
/// anything that is not a switch pushes the generic <see cref="WinoSettingDetailViewController"/>. The compact
/// navigation title comes from <see cref="SettingsCatalog"/>; the Windows page description is not shown on iOS (the
/// root list and the card texts already say what the page holds).
/// </summary>
public abstract class SettingsPageViewController<TViewModel>(TViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : WinoViewController<TViewModel>(viewModel, dispatcher, logger) where TViewModel : CoreBaseViewModel
{
    /// <summary>Windows: MaxWidth 900 with 32pt padding inside the zone.</summary>
    public const double ContentMaxWidth = 836;

    /// <summary>Phone-width padding from the screen edge; wider sheets centre the content at <see cref="ContentMaxWidth"/>.</summary>
    public const double SidePadding = 16;

    private SettingsBinder? _binder;
    private UIStackView? _page;
    private UIScrollView? _scroll;
    private readonly List<UIBarButtonItem> _barItems = [];
    private readonly HashSet<UIBarButtonItem> _hiddenBarItems = [];

    protected SettingsBinder Bind => _binder ??= new SettingsBinder(Bindings, Dispatcher, ReportError);

    /// <summary>The page's vertical content stack. Children stretch to the content width.</summary>
    protected UIStackView Page => _page ?? throw new InvalidOperationException("The page view has not been loaded.");

    /// <summary>The page's scroll view (for pages that scroll to a card).</summary>
    protected UIScrollView ScrollView => _scroll ?? throw new InvalidOperationException("The page view has not been loaded.");

    /// <summary>The Windows page this controller shows; it names the title and the description.</summary>
    protected virtual WinoPage? SettingsPage => SettingsPageRoutes.PageFor(GetType());

    /// <summary>Space between two cards that follow each other.</summary>
    public const double CardGap = 8;

    public override void LoadView()
    {
        _page = WinoLayout.VStack(WinoSettingsStyle.GroupSpacing);
        _page.Alignment = UIStackViewAlignment.Fill;
        _page.Distribution = UIStackViewDistribution.Fill;
        (View, _scroll) = SettingsPageScrollView.Create(_page);

        if (this is ISettingsPageTitleSource { PageTitle: { Length: > 0 } custom }) Title = custom;
        else if (SettingsPage is { } known) Title = SettingsCatalog.Title(known);
        if (this is ISettingsPageTitleSource source)
        {
            EventHandler changed = (_, _) => { if (source.PageTitle is { Length: > 0 } title) Title = title; };
            source.PageTitleChanged += changed;
            Bindings.Own(new ActionDisposable(() => source.PageTitleChanged -= changed));
        }
        NavigationItem.LargeTitleDisplayMode = UINavigationItemLargeTitleDisplayMode.Never;
        WinoSettingDetailViewController.Appearing ??= static detail => SettingsSheetChrome.Install(detail.NavigationController);
        BuildPage();
        ConvertRows(Page);
    }

    /// <summary>Cards that a page placed inside its own containers render as rows too (with their own surface).</summary>
    protected static void ConvertRows(UIView root)
    {
        foreach (var child in root.Subviews)
        {
            switch (child)
            {
                case WinoSettingsCard card:
                    card.IsListRow = true;
                    break;
                case WinoSettingsExpander expander:
                    expander.IsListRow = true;
                    break;
                default:
                    ConvertRows(child);
                    break;
            }
        }
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        SettingsSheetChrome.Install(NavigationController);
    }

    protected abstract void BuildPage();

    /// <summary>
    /// Adds a section to the page; it stretches to the content width. Cards and expanders added one after another share
    /// one inset-grouped surface; everything else gets the group spacing.
    /// </summary>
    protected T Add<T>(T view) where T : UIView
    {
        view.TranslatesAutoresizingMaskIntoConstraints = false;
        if (view is WinoSettingsCard or WinoSettingsExpander)
        {
            if (Page.ArrangedSubviews.LastOrDefault() is not AutoGroup group)
            {
                group = new AutoGroup();
                Page.AddArrangedSubview(group);
            }
            group.Add(view);
            return view;
        }
        if (view is WinoSettingsGroup { Title.Length: > 0 } && Page.ArrangedSubviews.LastOrDefault() is { } previous)
            Page.SetCustomSpacing((nfloat)WinoSettingsStyle.GroupSpacingBeforeHeader, previous);
        Page.AddArrangedSubview(view);
        return view;
    }

    /// <summary>The untitled group that collects cards added straight to the page.</summary>
    private sealed class AutoGroup : WinoSettingsGroup;

    /// <summary>A settings group. A null row is a setting this platform does not offer (see SettingAvailability).</summary>
    protected WinoSettingsGroup Group(string? title, params UIView?[] rows)
    {
        var group = new WinoSettingsGroup(title);
        group.AddRange(rows.OfType<UIView>().ToArray());
        return group;
    }

    protected WinoSettingsGroup AddGroup(string? title, params UIView?[] rows) => Add(Group(title, rows));

    /// <summary>A group with a section header and a footer under its rows (either may be null).</summary>
    protected WinoSettingsGroup AddSection(string? title, string? footer, params UIView?[] rows)
    {
        var group = Group(title, rows);
        group.Footer = footer;
        return Add(group);
    }

    /// <summary>
    /// Pushes a detail page of this page with its own content: <paramref name="build"/> adds the sections with the same
    /// helpers and bindings as <see cref="BuildPage"/>, and the bindings it creates are released when the page is popped.
    /// </summary>
    protected void PushPage(string title, Action build)
    {
        var navigation = NavigationController ?? throw new InvalidOperationException("The settings page is not in a navigation stack.");
        var scope = new BindingScope();
        var stack = WinoLayout.VStack(WinoSettingsStyle.GroupSpacing);
        stack.Alignment = UIStackViewAlignment.Fill;
        stack.Distribution = UIStackViewDistribution.Fill;

        var (previousPage, previousBinder) = (_page, _binder);
        _page = stack;
        _binder = new SettingsBinder(scope, Dispatcher, ReportError);
        try { build(); }
        finally { (_page, _binder) = (previousPage, previousBinder); }

        ConvertRows(stack);
        navigation.PushViewController(new SettingsSubPageViewController(title, stack, scope), true);
    }

    /// <summary>A row that opens a detail page built by <see cref="PushPage"/>, with its value at the trailing edge.</summary>
    protected WinoSettingsRow SubPageRow(string title, string? value, Action build)
        => NavigationRow(title, () => PushPage(title, build), value);

    /// <summary>A row that opens another page or runs an action; the value sits at the trailing edge.</summary>
    protected WinoSettingsRow NavigationRow(string title, Action activated, string? value = null)
    {
        var row = new WinoSettingsRow(title) { Value = value, Accessory = WinoSettingsAccessory.Chevron, Activates = true };
        row.Activated += (_, _) =>
        {
            try { activated(); }
            catch (Exception exception) { ReportError(exception); }
        };
        return row;
    }

    /// <summary>A read-only row: a title and its value, with no action.</summary>
    protected static WinoSettingsRow InfoRow(string title, string? value) => new(title) { Value = value };

    /// <summary>One option of a choice shown inline on a page: a checkmark on the selected row, and the second line when it needs one.</summary>
    protected static WinoSettingsRow OptionRow(string title, string? subtitle, bool selected, Action chosen)
    {
        var row = new WinoSettingsRow(title) { Subtitle = subtitle, IsChecked = selected, Activates = true };
        row.Activated += (_, _) => chosen();
        return row;
    }

    /// <summary>An action row that runs a command, accent text (red when destructive), dimmed while CanExecute is false.</summary>
    protected WinoSettingsRow CommandRow(string title, ICommand command, bool destructive = false)
        => Bind.ActionRow(title, command, null, destructive);

    /// <summary>An action row that runs an action, accent text (red when destructive).</summary>
    protected static WinoSettingsRow ActionRowFor(string title, Action action, bool destructive = false)
    {
        var row = new WinoSettingsRow(title) { Activates = true, IsAction = !destructive, IsDestructive = destructive };
        row.Activated += (_, _) => action();
        return row;
    }

    /// <summary>The page intro card of a feature (illustration or tile, title, sentence, chips and buttons).</summary>
    protected WinoSettingsPageIntro Intro(string title, string text, WinoSettingsIllustration? illustration = null,
        (WinoIconGlyph Glyph, string Family)? tile = null)
        => Add(new WinoSettingsPageIntro(title, text, illustration, tile));

    /// <summary>A banner above the first group: one sentence, at most one action.</summary>
    protected WinoSettingsBanner Banner(WinoSettingsBannerTone tone, string? message, string? actionTitle = null, Action? action = null)
        => Add(new WinoSettingsBanner(tone, message, actionTitle, action));

    /// <summary>
    /// The banner that says the user's organization manages settings on this page: the non-empty texts of
    /// <paramref name="texts"/>, read again whenever one of <paramref name="properties"/> changes. Hidden while all are empty.
    /// </summary>
    protected WinoSettingsBanner ManagedBanner<T>(T source, Func<T, IEnumerable<string?>> texts, params string[] properties)
        where T : System.ComponentModel.INotifyPropertyChanged
    {
        var banner = Banner(WinoSettingsBannerTone.Info, null);
        banner.AccessibilityIdentifier = "OrganizationManagedBanner";
        void Update(int _) => banner.Message = string.Join(" ", texts(source).Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());
        foreach (var property in properties) Bind.Bind(source, property, _ => 0, Update);
        Update(0);
        return banner;
    }

    protected WinoSettingsCard Card(string header, string? description, WinoIconGlyph icon = WinoIconGlyph.None, UIView? content = null)
        => new(header, string.IsNullOrWhiteSpace(description) ? null : description, icon, content);

    /// <summary>
    /// A card whose control sits under the text (wide pop-ups, text fields, steppers with a value on narrow widths).
    /// Same order as Windows; only the control's row changes on a phone.
    /// </summary>
    protected WinoSettingsCard StackedCard(string header, string? description, WinoIconGlyph icon, UIView content)
    {
        var card = Card(header, description, icon);
        card.ContentPlacement = WinoSettingsContentPlacement.Below;
        card.Content = content;
        return card;
    }

    /// <summary>A navigation card: chevron, tap or VoiceOver activate runs <paramref name="activated"/>.</summary>
    protected WinoSettingsCard NavigationCard(string header, string? description, WinoIconGlyph icon, Action activated, UIView? content = null)
    {
        var card = Card(header, description, icon, content);
        card.IsClickable = true;
        EventHandler handler = (_, _) =>
        {
            try { activated(); }
            catch (Exception exception) { ReportError(exception); }
        };
        card.Activated += handler;
        Bindings.Own(new ActionDisposable(() => card.Activated -= handler));
        return card;
    }

    /// <summary>A navigation card that executes a command, enabled from CanExecute.</summary>
    protected WinoSettingsCard CommandCard(string header, string? description, WinoIconGlyph icon, ICommand command, Func<object?>? parameter = null)
    {
        var card = Card(header, description, icon);
        card.IsClickable = true;
        var binding = Bindings.Own(new CommandBinding(command, parameter ?? (() => null), enabled => card.IsEnabled = enabled, Dispatcher, ReportError));
        EventHandler handler = (_, _) => binding.Execute();
        card.Activated += handler;
        Bindings.Own(new ActionDisposable(() => card.Activated -= handler));
        return card;
    }

    /// <summary>
    /// A glyph button in the navigation bar (18 Oct 2026: a page's Add and Refresh actions are bar buttons, not rows).
    /// Buttons sit right to left in the order they are added, so add the primary "+" first.
    /// </summary>
    protected UIBarButtonItem BarButton(WinoIconGlyph glyph, string label, Action action)
    {
        var item = ModeBarItems.Button(glyph, label, () =>
        {
            try { action(); }
            catch (Exception exception) { ReportError(exception); }
        });
        AppendBarItem(item);
        return item;
    }

    /// <summary>A navigation bar glyph button that executes a command, enabled from CanExecute.</summary>
    protected UIBarButtonItem BarButton(WinoIconGlyph glyph, string label, ICommand command, Func<object?>? parameter = null)
    {
        CommandBinding? binding = null;
        var item = ModeBarItems.Button(glyph, label, () => binding?.Execute());
        binding = Bindings.Own(new CommandBinding(command, parameter ?? (() => null), enabled => item.Enabled = enabled, Dispatcher, ReportError));
        AppendBarItem(item);
        return item;
    }

    /// <summary>A navigation bar text button ("Edit", "Done") that runs an action; the item is returned so its title can change.</summary>
    protected UIBarButtonItem TextBarButton(string title, Action action)
    {
        var item = new UIBarButtonItem(title, UIBarButtonItemStyle.Plain, (_, _) =>
        {
            try { action(); }
            catch (Exception exception) { ReportError(exception); }
        });
        AppendBarItem(item);
        return item;
    }

    /// <summary>A custom view (a busy spinner) in the navigation bar, placed like <see cref="BarButton(WinoIconGlyph, string, Action)"/>.</summary>
    protected UIBarButtonItem BarItem(UIView view, string label)
    {
        var item = new UIBarButtonItem(view) { AccessibilityLabel = label };
        AppendBarItem(item);
        return item;
    }

    /// <summary>Shows or removes a bar item; the remaining items keep their order.</summary>
    protected void SetBarItemVisible(UIBarButtonItem item, bool visible)
    {
        if (visible) _hiddenBarItems.Remove(item);
        else _hiddenBarItems.Add(item);
        ApplyBarItems();
    }

    private void AppendBarItem(UIBarButtonItem item)
    {
        _barItems.Add(item);
        ApplyBarItems();
    }

    private void ApplyBarItems()
        => NavigationItem.RightBarButtonItems = _barItems.Where(item => !_hiddenBarItems.Contains(item)).ToArray();

    /// <summary>
    /// A list toolbar button as an accent action row (Restore defaults, Reset); the row hides with the button. Add and
    /// Refresh actions use <see cref="BarButton(WinoIconGlyph, string, Action)"/> instead.
    /// </summary>
    protected WinoSettingsCard ActionRow(UIButton button)
    {
        var card = Card(string.Empty, null, WinoIconGlyph.None, button);
        var observer = button.AddObserver("hidden", Foundation.NSKeyValueObservingOptions.Initial | Foundation.NSKeyValueObservingOptions.New, _ => card.Hidden = button.Hidden);
        Bindings.Own(observer);
        return card;
    }

    protected WinoSettingsExpander Expander(string header, string? description, WinoIconGlyph icon, UIView? content, params UIView?[] items)
    {
        var expander = new WinoSettingsExpander(header, string.IsNullOrWhiteSpace(description) ? null : description, icon, content);
        foreach (var item in items.OfType<UIView>()) expander.Add(item);
        return expander;
    }

    protected static UIStackView Row(params UIView[] views)
    {
        var row = WinoLayout.HStack(WinoStyle.Space2, views);
        row.Alignment = UIStackViewAlignment.Center;
        return row;
    }

    /// <summary>Short secondary text placed as a card's trailing content.</summary>
    protected static UILabel Caption(string? text) => WinoStyle.Label(text, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText);

    protected static WinoInfoBar InfoBar(WinoInfoBarSeverity severity, string? title, string? message) => new(severity, title, message);

    /// <summary>Secondary body text between sections (a note the Windows page shows inline, not the page description).</summary>
    protected UILabel AddIntro(string text) => Add(WinoStyle.Label(text, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0));

    /// <summary>Pushes another Settings page inside the sheet through the shared router (Windows breadcrumb navigation).</summary>
    protected void Navigate(WinoPage page, object? parameter = null)
    {
        var title = SettingsCatalog.Title(page);
        WeakReferenceMessenger.Default.Send(parameter is null ? new BreadcrumbNavigationRequested(title, page) : new BreadcrumbNavigationRequested(title, page, parameter));
    }
}

/// <summary>The scroll container shared by settings pages: the page fill from edge to edge with the content stack inside (no zone since 14 Nov 2026).</summary>
public static class SettingsPageScrollView
{
    public static (UIView Root, UIScrollView Scroll) Create(UIView content)
    {
        var root = new UIView { BackgroundColor = WinoSettingsStyle.PageFill };
        var scroll = new WinoSettingsScrollView();
        WinoLayout.Fill(scroll, root);
        content.TranslatesAutoresizingMaskIntoConstraints = false;
        scroll.AddSubview(content);

        var frame = scroll.FrameLayoutGuide;
        var contentGuide = scroll.ContentLayoutGuide;
        var pad = (nfloat)SettingsPageViewController<CoreBaseViewModel>.SidePadding;
        var preferredWidth = content.WidthAnchor.ConstraintEqualTo(frame.WidthAnchor, 1, -2 * pad);
        // Above the 751 hugging of trailing controls, so a card never narrows the page; below the required max width.
        preferredWidth.Priority = 990;
        NSLayoutConstraint.ActivateConstraints(
        [
            content.TopAnchor.ConstraintEqualTo(contentGuide.TopAnchor, pad),
            content.BottomAnchor.ConstraintEqualTo(contentGuide.BottomAnchor, -28),
            content.CenterXAnchor.ConstraintEqualTo(frame.CenterXAnchor),
            content.WidthAnchor.ConstraintLessThanOrEqualTo((nfloat)SettingsPageViewController<CoreBaseViewModel>.ContentMaxWidth),
            content.LeadingAnchor.ConstraintGreaterThanOrEqualTo(frame.LeadingAnchor, pad),
            preferredWidth
        ]);
        return (root, scroll);
    }
}

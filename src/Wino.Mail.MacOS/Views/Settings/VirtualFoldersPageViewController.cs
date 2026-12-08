using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.AppKit;
using Wino.Presentation.Bindings;

namespace Wino.Mail.MacOS.Views.Settings;

/// <summary>
/// Settings › Mail › Virtual folders (Windows VirtualFoldersPage): New virtual folder, then one card per virtual folder
/// in the shared order with its icon chip, name, one-line summary, Move up, Move down, Edit and Delete, and the order
/// hint below. An empty list shows the empty state with its create button.
/// </summary>
public sealed class VirtualFoldersPageViewController(VirtualFoldersPageViewModel viewModel, IDispatcher dispatcher, IWinoLogger logger)
    : SettingsPageViewController<VirtualFoldersPageViewModel>(viewModel, dispatcher, logger), ISettingsPageTitleSource
{
    private const double RowHeight = 64;
    private readonly SettingsDragGroup _dragGroup = new();
    private SettingsDragList<VirtualFolderListItemViewModel>? _list;
    private NSView? _footer;
    private BindingScope? _rowScope;
    private SettingsBinder? _rows;

    public string? PageTitle => Translator.VirtualFolders_Title;
    public string? PageDescription => Translator.VirtualFolders_PageDescription;
    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var create = Bind.Button(Translator.VirtualFolders_New, vm.Create, primary: true, icon: WinoIconGlyph.Add);
        var header = WinoLayout.HStack(WinoStyle.Space2, WinoLayout.Spacer(), create);
        header.Alignment = NSLayoutAttribute.CenterY;
        header.EdgeInsets = new NSEdgeInsets(0, 1, 8, 0);
        Add(header);

        Add(EmptyState());
        // Rows reorder by drag (Windows CanReorderItems) or with Move up and Move down.
        _dragGroup.Dropped = (_, from, _, to) =>
        {
            if (from < 0 || from >= vm.Folders.Count) return;
            vm.Folders.Move(from, Math.Clamp(to, 0, vm.Folders.Count - 1));
            Run(vm.PersistOrderAsync());
        };
        _list = new SettingsDragList<VirtualFolderListItemViewModel>("virtual-folders", vm.Folders, _dragGroup, (item, _) => FolderCard(Rows(), item), RowHeight, 8);
        Add(_list);
        Bindings.Own(_list.Observe(vm.Folders, Dispatcher, Refresh));

        var footer = WinoStyle.Label(Translator.VirtualFolders_OrderHint, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        var footerHost = new NSView { TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(footer, footerHost, 8, 1, 0, 0);
        _footer = Add(footerHost);

        Refresh();
    }

    private NSView EmptyState()
    {
        var vm = ViewModel;
        var icon = new WinoIconView(WinoIconGlyph.Folder, 36, WinoStyle.SecondaryText);
        WinoLayout.Size(icon, 36, 36);
        var title = WinoStyle.Label(Translator.VirtualFolders_Empty, NSFont.SystemFontOfSize(15, NSFontWeight.Semibold), WinoStyle.PrimaryText);
        var text = WinoStyle.Label(Translator.VirtualFolders_EmptyDescription, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        text.Alignment = NSTextAlignment.Center;
        text.PreferredMaxLayoutWidth = 360;
        var create = Bind.Button(Translator.VirtualFolders_New, vm.Create);
        var stack = WinoLayout.VStack(WinoStyle.Space2, icon, title, text, create);
        stack.Alignment = NSLayoutAttribute.CenterX;
        stack.SetCustomSpacing(12, text);

        var surface = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            StrokeWidth = 1,
            CornerRadius = WinoSettingsStyle.CardRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        surface.AddSubview(stack);
        NSLayoutConstraint.ActivateConstraints(
        [
            stack.TopAnchor.ConstraintEqualTo(surface.TopAnchor, 48),
            stack.BottomAnchor.ConstraintEqualTo(surface.BottomAnchor, -48),
            stack.CenterXAnchor.ConstraintEqualTo(surface.CenterXAnchor),
            stack.LeadingAnchor.ConstraintGreaterThanOrEqualTo(surface.LeadingAnchor, 24)
        ]);
        WinoAccessibility.Label(surface, Translator.VirtualFolders_Empty);
        Bind.Visible(surface, vm, nameof(vm.IsEmpty), s => s.IsEmpty);
        return surface;
    }

    /// <summary>The binder for the rows of the current list; the list replaces it whenever the collection changes.</summary>
    private SettingsBinder Rows()
    {
        if (_rows is null)
        {
            _rowScope = Bindings.Own(new BindingScope());
            _rows = Bind.Child(_rowScope);
        }
        return _rows;
    }

    private void Refresh()
    {
        if (Bindings.IsDisposed) return;
        _rowScope?.Dispose();
        _rowScope = null;
        _rows = null;
        _list?.Reload();
        if (_list is not null) _list.Hidden = ViewModel.Folders.Count == 0;
        if (_footer is not null) _footer.Hidden = ViewModel.Folders.Count < 2;
    }

    private NSView FolderCard(SettingsBinder rows, VirtualFolderListItemViewModel item)
    {
        var (chip, _) = VirtualFolderPresentation.Chip(item.Glyph, item.TextColorHex, item.BackgroundColorHex);
        var title = WinoStyle.Label(item.Name, WinoSettingsStyle.CardTitle, WinoStyle.PrimaryText);
        var summary = WinoStyle.Label(item.Summary, WinoSettingsStyle.CardDescription, WinoStyle.SecondaryText, 0);
        var text = WinoLayout.VStack(1, title, summary);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetHuggingPriority(1, NSLayoutConstraintOrientation.Horizontal);
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        summary.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        summary.WidthAnchor.ConstraintEqualTo(text.WidthAnchor).Active = true;

        var up = IconButton(rows, WinoIconGlyph.ChevronUp, item.MoveUpAutomationName, () => Run(ViewModel.MoveAsync(item, -1)));
        rows.Enabled(up, item, nameof(item.CanMoveUp), s => s.CanMoveUp);
        var down = IconButton(rows, WinoIconGlyph.ChevronDown, item.MoveDownAutomationName, () => Run(ViewModel.MoveAsync(item, 1)));
        rows.Enabled(down, item, nameof(item.CanMoveDown), s => s.CanMoveDown);
        var edit = IconButton(rows, WinoIconGlyph.Edit, item.EditAutomationName, () => ViewModel.Edit(item));
        var delete = IconButton(rows, WinoIconGlyph.Delete, item.DeleteAutomationName, () => Run(ViewModel.DeleteAsync(item)));

        var buttons = WinoLayout.HStack(2, up, down, edit, delete);
        buttons.SetHuggingPriority(751, NSLayoutConstraintOrientation.Horizontal);
        buttons.SetContentCompressionResistancePriority(751, NSLayoutConstraintOrientation.Horizontal);
        var content = WinoLayout.HStack(WinoSettingsStyle.IconGap, chip, text, WinoLayout.Spacer(), buttons);
        content.Alignment = NSLayoutAttribute.CenterY;

        var card = new WinoSurfaceView
        {
            Fill = WinoSettingsStyle.CardFill,
            Stroke = WinoSettingsStyle.CardStroke,
            StrokeWidth = 1,
            CornerRadius = WinoSettingsStyle.CardRadius,
            TranslatesAutoresizingMaskIntoConstraints = false
        };
        WinoLayout.Fill(content, card, WinoSettingsStyle.CardVerticalPadding, WinoSettingsStyle.CardPadding, WinoSettingsStyle.CardVerticalPadding, WinoSettingsStyle.CardPadding);
        card.HeightAnchor.ConstraintGreaterThanOrEqualTo((nfloat)WinoSettingsStyle.CardMinHeight).Active = true;
        card.AccessibilityElement = true;
        card.AccessibilityRole = NSAccessibilityRoles.GroupRole;
        card.AccessibilityLabel = item.Name;
        card.AccessibilityHelp = item.Summary;
        return card;
    }

    private static NSButton IconButton(SettingsBinder rows, WinoIconGlyph glyph, string label, Action activated)
    {
        var button = rows.Button(string.Empty, activated, icon: glyph);
        button.ControlSize = NSControlSize.Small;
        button.ToolTip = label;
        WinoAccessibility.Label(button, label);
        return button;
    }

    private async void Run(Task operation)
    {
        try { await operation; }
        catch (Exception exception) { ReportError(exception); }
    }
}

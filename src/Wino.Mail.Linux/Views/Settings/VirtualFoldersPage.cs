using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Bindings;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Settings › Virtual folders (Windows VirtualFoldersPage): New virtual folder, then every virtual folder in the one
/// order the Mail pane shows them in. Rows reorder by drag, Alt+Up / Alt+Down and Move up / Move down, and offer Edit
/// and Delete; activating a row edits it. An empty list shows the empty state.
/// </summary>
internal sealed class VirtualFoldersPage(VirtualFoldersPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<VirtualFoldersPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private readonly Dictionary<VirtualFolderListItemViewModel, (BindingScope Scope, WinoDragRow Row)> _rows = new(ReferenceEqualityComparer.Instance);
    private WinoDragList? _list;
    private WinoSettingsGroup? _folders;
    private WinoSettingsGroup? _empty;

#if DEBUG
    internal static VirtualFoldersPage? DebugCurrent { get; private set; }
#endif

    public string? PageTitle => Translator.VirtualFolders_Title;

    public string? PageDescription => Translator.VirtualFolders_PageDescription;

    public event EventHandler? PageTitleChanged { add { } remove { } }

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var header = WinoSettingsRows.Action(Translator.VirtualFolders_New, Translator.VirtualFolders_Description, WinoIconGlyph.Add);
        var create = WinoSettingsRows.Suffix(header, Settings.Button(Translator.VirtualFolders_New, vm.Create, suggested: true));
        create.SetValign(Gtk.Align.Center);
        AddGroup(null, header);

        var folders = _folders = Page.AddGroup(Translator.VirtualFolders_Title, Translator.VirtualFolders_OrderHint);
        folders.HidesWhenEmpty = false;
        var list = _list = new WinoDragList(null, Translator.VirtualFolders_Title) { ShowsMoveButtons = true, Tag = "virtual-folders" };
        list.Group.Dropped = (_, from, _, to) =>
        {
            if (from < 0 || from >= vm.Folders.Count) return;
            vm.Folders.Move(from, Math.Clamp(to, 0, vm.Folders.Count - 1));
            Observe(vm.PersistOrderAsync());
        };
        folders.Root.Add(list.Root);

        var status = Adw.StatusPage.New();
        status.SetTitle(Translator.VirtualFolders_Empty);
        status.SetDescription(Translator.VirtualFolders_EmptyDescription);
        status.AddCssClass("compact");
        var emptyCreate = Settings.Button(Translator.VirtualFolders_New, vm.Create, suggested: true);
        emptyCreate.SetHalign(Gtk.Align.Center);
        emptyCreate.AddCssClass("pill");
        status.SetChild(emptyCreate);
        _empty = Page.AddGroup(null, null, WinoSettingsRows.Custom(status, Translator.VirtualFolders_Empty));
        _empty.Root.SetVisible(false);
        folders.Root.SetVisible(false);

        Settings.Bind(vm, nameof(vm.IsEmpty), static s => s.IsEmpty, empty =>
        {
            _empty?.Root.SetVisible(empty);
            _folders?.Root.SetVisible(!empty);
        });
        Settings.Collection(vm.Folders, Rebuild);
#if DEBUG
        DebugCurrent = this;
#endif
    }

    protected override async Task NavigateAsync(NavigationMode mode, object? parameter)
    {
        await base.NavigateAsync(mode, parameter);
        await ViewModel.LoadAsync();
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        foreach (var (scope, _) in _rows.Values) scope.Dispose();
        _rows.Clear();
        _list?.Dispose();
        return base.DeactivateAsync();
    }

    private void Rebuild()
    {
        if (IsReleased || _list is null) return;
        var items = ViewModel.Folders.ToList();
        var present = new HashSet<VirtualFolderListItemViewModel>(items, ReferenceEqualityComparer.Instance);
        var rows = new List<WinoDragRow>(items.Count);
        foreach (var item in items)
        {
            if (!_rows.TryGetValue(item, out var entry)) _rows[item] = entry = BuildRow(item);
            rows.Add(entry.Row);
        }
        _list.SetRows(rows);
        foreach (var stale in _rows.Keys.Where(item => !present.Contains(item)).ToList())
        {
            _rows[stale].Scope.Dispose();
            _rows.Remove(stale);
        }
    }

    private (BindingScope, WinoDragRow) BuildRow(VirtualFolderListItemViewModel item)
    {
        var rows = Settings.Child();
        var row = WinoSettingsRows.Action(item.Name, item.Summary);
        row.SetTitleLines(1);
        row.SetSubtitleLines(2);
        row.AddPrefix(VirtualFolderPresentation.Icon(item.Glyph, item.TextColorHex));
        VirtualFolderPresentation.ApplyTitle(row, item.Name, item.TextColorHex, item.BackgroundColorHex, item.Summary);

        var edit = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Edit, item.EditAutomationName));
        edit.SetTooltipText(Translator.VirtualFolderList_EditButton);
        rows.Own(GtkSignals.OnClicked(edit, () => ViewModel.Edit(item)));
        var delete = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Delete, item.DeleteAutomationName));
        delete.SetTooltipText(Translator.VirtualFolders_DeleteTitle);
        rows.Own(GtkSignals.OnClicked(delete, () => Observe(ViewModel.DeleteAsync(item))));
        row.SetActivatable(true);
        rows.Own(GtkSignals.Connect<Adw.ActionRow>(h => row.OnActivated += h, h => row.OnActivated -= h, (_, _) => ViewModel.Edit(item)));
        WinoA11y.Rename(row, item.Name);
        return (rows.Scope, new WinoDragRow(row, item.Name));
    }

#if DEBUG
    internal string DebugDescribe()
        => $"empty={ViewModel.IsEmpty} " + string.Join(" | ", ViewModel.Folders.Select(item => $"{item.Name}: {item.Summary} up={item.CanMoveUp} down={item.CanMoveDown}"));

    internal bool DebugMove(string name, int offset)
    {
        var index = ViewModel.Folders.ToList().FindIndex(item => string.Equals(item.Name, name, StringComparison.Ordinal));
        return index >= 0 && _list?.Move(index, index + offset) == true;
    }
#endif
}

/// <summary>How a virtual folder's icon and name look in Settings rows: the sidebar's chip and tint.</summary>
internal static class VirtualFolderPresentation
{
    public static Gtk.Widget Icon(WinoIconGlyph glyph, string? textColorHex)
    {
        var icon = new WinoIcon(glyph, WinoSettingsRows.GlyphSize) { TintHex = IsHexColor(textColorHex) ? textColorHex : null };
        icon.Root.SetValign(Gtk.Align.Center);
        return icon.Root;
    }

    /// <summary>Markup applies to the subtitle too, so <paramref name="subtitle"/> is set again, escaped, with it.</summary>
    public static void ApplyTitle(Adw.ActionRow row, string name, string? textColorHex, string? backgroundColorHex, string? subtitle)
    {
        var foreground = IsHexColor(textColorHex) ? $" foreground=\"{textColorHex}\"" : string.Empty;
        var background = IsHexColor(backgroundColorHex) ? $" background=\"{backgroundColorHex}\"" : string.Empty;
        if (foreground.Length == 0 && background.Length == 0)
        {
            row.SetUseMarkup(false);
            row.SetTitle(name);
            row.SetSubtitle(subtitle ?? string.Empty);
            return;
        }
        var padded = background.Length > 0 ? $" {GLib.Functions.MarkupEscapeText(name, -1)} " : GLib.Functions.MarkupEscapeText(name, -1);
        row.SetUseMarkup(true);
        row.SetTitle($"<span{foreground}{background}>{padded}</span>");
        row.SetSubtitle(GLib.Functions.MarkupEscapeText(subtitle ?? string.Empty, -1));
    }

    public static bool IsHexColor(string? value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);
}

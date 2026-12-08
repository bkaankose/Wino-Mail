using System.Collections.ObjectModel;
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
/// An account's folder list (Windows FolderCustomizationPage): Pinned, Categories (Gmail) and More, each a drag list.
/// Rows move by drag, Alt+Up / Alt+Down and Move up / Move down; Pinned and More accept each other's rows, Categories
/// only reorders itself. A folder's color is picked from a grid of swatches and drawn behind its name. Every change is
/// written at once and the sidebar follows through the folder service's messages.
/// The navigation parameter is the account id.
/// </summary>
internal sealed class FolderCustomizationPage(FolderCustomizationPageViewModel viewModel, WinoViewServices services)
    : SettingsPageView<FolderCustomizationPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private readonly List<Section> _sections = [];
    private readonly List<WinoSettingsGroup> _content = [];
    private WinoSettingsGroup? _missing;
    private Section? _categories;

#if DEBUG
    internal static FolderCustomizationPage? DebugCurrent { get; private set; }
#endif

    public string? PageTitle => Translator.FolderCustomization_Title;

    public string? PageDescription => string.IsNullOrWhiteSpace(ViewModel.AccountName) ? null : ViewModel.AccountName;

    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        var account = WinoSettingsRows.Action(string.Empty, null, WinoIconGlyph.Folder);
        account.SetTitleLines(1);
        var reset = WinoSettingsRows.Suffix(account, Settings.Button(Translator.FolderCustomization_Reset, vm.ResetCommand));
        reset.SetValign(Gtk.Align.Center);
        Settings.Bind(vm, nameof(vm.AccountName), static s => s.AccountName, name =>
        {
            account.SetTitle(name ?? string.Empty);
            PageTitleChanged?.Invoke(this, EventArgs.Empty);
        });
        _content.Add(Page.AddGroup(null, Translator.FolderCustomization_Description, account));

        var shared = new WinoDragGroup();
        var pinned = AddSection(Translator.FolderCustomization_SectionPinned, Translator.FolderCustomization_SectionPinnedMoveDescription, vm.PinnedFolders, shared, true);
        var categories = _categories = AddSection(Translator.FolderCustomization_SectionCategories, Translator.FolderCustomization_SectionCategoriesDescription, vm.CategoryFolders, new WinoDragGroup(), false);
        // Virtual folders sit between Pinned and More, where the folder list shows them; they reorder among themselves only.
        var virtualFolders = AddSection(Translator.FolderCustomization_SectionVirtual, Translator.FolderCustomization_SectionVirtualDescription, vm.VirtualFolders, new WinoDragGroup(), false);
        var create = Settings.Button(Translator.VirtualFolders_New, vm.NewVirtualFolder, suggested: true, icon: WinoIconGlyph.Add);
        create.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(create, Translator.VirtualFolders_New);
        var virtualHeader = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        virtualFolders.Group.HeaderSuffix = null;
        virtualHeader.Append(virtualFolders.Count);
        virtualHeader.Append(create);
        virtualFolders.Count.SetValign(Gtk.Align.Center);
        virtualFolders.Group.HeaderSuffix = virtualHeader;
        var more = AddSection(Translator.FolderCustomization_SectionMore, Translator.FolderCustomization_SectionMoreDescription, vm.MoreFolders, shared, true);
        shared.CanDrop = static (_, _) => true;
        shared.Dropped = Dropped;
        categories.List.Group.Dropped = Dropped;
        virtualFolders.List.Group.Dropped = Dropped;
        Settings.Visible(categories.Group.Root, vm, nameof(vm.IsGmailAccount), static s => s.IsGmailAccount);

        var footer = Page.AddGroup(null, null);
        footer.HidesWhenEmpty = false;
        footer.Description = Translator.FolderCustomization_Footer;
        _content.Add(footer);

        foreach (var section in (Section[])[pinned, categories, virtualFolders, more])
        {
            var current = section;
            Settings.Collection(section.Items, () => Rebuild(current));
        }

        var missing = Adw.StatusPage.New();
        missing.SetTitle(Translator.GeneralTitle_Error);
        missing.AddCssClass("compact");
        _missing = Page.AddGroup(null, null, WinoSettingsRows.Custom(missing, Translator.GeneralTitle_Error));
        _missing.Root.SetVisible(false);
        foreach (var group in _content) group.Root.SetVisible(false);
#if DEBUG
        DebugCurrent = this;
#endif
    }

    protected override async Task NavigateAsync(NavigationMode mode, object? parameter)
    {
        await ViewModel.InitializeAsync(mode, parameter);
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (IsReleased) return;
            var loaded = ViewModel.HasLoadedAccount;
            foreach (var group in _content) group.Root.SetVisible(loaded);
            _categories?.Group.Root.SetVisible(loaded && ViewModel.IsGmailAccount);
            _missing?.Root.SetVisible(!loaded);
        });
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        foreach (var section in _sections)
        {
            foreach (var row in section.Rows.Values) row.Scope.Dispose();
            section.Rows.Clear();
            section.List.Dispose();
        }
        return base.DeactivateAsync();
    }

    private Section AddSection(string title, string description, ObservableCollection<FolderCustomizationItemViewModel> items, WinoDragGroup group, bool pinnable)
    {
        var settingsGroup = Page.AddGroup(title, description);
        settingsGroup.HidesWhenEmpty = false;
        var count = Gtk.Label.New(null);
        count.AddCssClass("dim-label");
        count.AddCssClass("caption");
        settingsGroup.HeaderSuffix = count;
        var list = new WinoDragList(group, title) { ShowsMoveButtons = true, Tag = title };
        var empty = Adw.ActionRow.New();
        empty.SetUseMarkup(false);
        empty.SetTitle(Translator.FolderCustomization_EmptySection);
        empty.AddCssClass("dim-label");
        empty.SetActivatable(false);
        list.SetEmptyRow(empty);
        settingsGroup.Root.Add(list.Root);
        var section = new Section(settingsGroup, list, items, count, pinnable, title == Translator.FolderCustomization_SectionPinned);
        _sections.Add(section);
        _content.Add(settingsGroup);
        return section;
    }

    private void Rebuild(Section section)
    {
        if (IsReleased) return;
        var present = new HashSet<FolderCustomizationItemViewModel>(section.Items, ReferenceEqualityComparer.Instance);
        var rows = new List<WinoDragRow>(section.Items.Count);
        foreach (var item in section.Items)
        {
            if (!section.Rows.TryGetValue(item, out var row)) section.Rows[item] = row = BuildRow(section, item);
            rows.Add(row.DragRow);
        }
        section.List.SetRows(rows);
        foreach (var stale in section.Rows.Keys.Where(item => !present.Contains(item)).ToList())
        {
            section.Rows[stale].Scope.Dispose();
            section.Rows.Remove(stale);
        }
        RefreshCount(section);
    }

    private FolderRow BuildRow(Section section, FolderCustomizationItemViewModel item)
    {
        if (item.IsVirtual) return BuildVirtualRow(item);
        var rows = Settings.Child();
        var name = item.FolderName ?? string.Empty;
        var row = WinoSettingsRows.Action(name, null, item.Glyph);
        row.SetTitleLines(1);

        var system = Tag(Translator.FolderCustomization_SystemTag);
        system.SetVisible(item.IsSystemFolder);
        WinoSettingsRows.Suffix(row, system);
        var hidden = Tag(Translator.FolderCustomization_HiddenTag);
        WinoSettingsRows.Suffix(row, hidden);

        Gtk.Button? color = null;
        if (item.CanChangeColor)
        {
            color = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Color, item.ColorAutomationName));
            rows.Own(GtkSignals.OnClicked(color, () => Observe(ViewModel.ChooseFolderColorAsync(item))));
        }

        // A level of a shared tree can only be hidden (macOS); a shared mailbox can also be pinned.
        Gtk.Button? rename = null;
        if (item.CanPinAndRename)
        {
            rename = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Rename, $"{Translator.FolderOperation_Rename}: {name}"));
            rows.Own(GtkSignals.OnClicked(rename, () => Observe(ViewModel.RenameFolderAsync(item))));
        }

        var hide = WinoSettingsRows.Suffix(row, WinoIcons.ToggleButton(WinoIconGlyph.EyeOff, Translator.FolderCustomization_Hide));
        hide.SetValign(Gtk.Align.Center);
        var applying = false;
        rows.Own(GtkSignals.OnToggled(hide, () =>
        {
            if (applying || hide.GetActive() == item.IsHidden) return;
            var operation = ViewModel.ToggleHiddenAsync(item);
            Observe(operation);
        }));

        Gtk.Button? pin = null;
        if (section.Pinnable && item.CanPin)
        {
            pin = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Pin,
                $"{(section.IsPinned ? Translator.FolderCustomization_Unpin : Translator.FolderCustomization_Pin)}: {name}"));
            rows.Own(GtkSignals.OnClicked(pin, () => Observe(ViewModel.TogglePinAsync(item))));
        }

        var dragRow = new WinoDragRow(row, name);
        var entry = new FolderRow(rows.Scope, dragRow);

        rows.Bind(item, nameof(item.FolderName), static s => s.FolderName, folderName =>
        {
            var text = folderName ?? string.Empty;
            ApplyTitle(row, item);
            if (color is not null) WinoA11y.Rename(color, item.ColorAutomationName);
            if (rename is not null) WinoA11y.Rename(rename, $"{Translator.FolderOperation_Rename}: {text}");
            if (pin is not null)
                WinoA11y.Rename(pin, $"{(section.IsPinned ? Translator.FolderCustomization_Unpin : Translator.FolderCustomization_Pin)}: {text}");
            UpdateHidden(item, row, hidden, hide, ref applying);
        });
        rows.Bind(item, nameof(item.BackgroundColorHex), static s => s.BackgroundColorHex, _ => ApplyTitle(row, item));
        rows.Bind(item, nameof(item.IsHidden), static s => s.IsHidden, _ =>
        {
            UpdateHidden(item, row, hidden, hide, ref applying);
            RefreshCount(section);
        });
        return entry;
    }

    /// <summary>
    /// A virtual folder (design board 7): its icon, name and query summary with the Virtual tag. In the Virtual folders
    /// section it offers Edit, Hide in this account and the pin that shows it in this account's folder list; a row placed
    /// in Pinned offers Move back. A row that does not apply here is dimmed with its reason.
    /// </summary>
    private FolderRow BuildVirtualRow(FolderCustomizationItemViewModel item)
    {
        var rows = Settings.Child();
        var name = item.FolderName;
        var row = WinoSettingsRows.Action(name, item.Summary);
        row.SetTitleLines(1);
        row.SetSubtitleLines(1);
        row.AddPrefix(VirtualFolderPresentation.Icon(item.Glyph, item.TextColorHex));
        VirtualFolderPresentation.ApplyTitle(row, name, item.TextColorHex, item.BackgroundColorHex, item.Summary);

        WinoSettingsRows.Suffix(row, Tag(item.HasStateTag ? item.StateTag : Translator.VirtualFolderList_Tag));
        if (item.IsDimmed) row.AddCssClass("dim-label");

        if (item.CanEditVirtualFolder)
        {
            var edit = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Edit, item.EditAutomationName));
            edit.SetTooltipText(Translator.VirtualFolderList_EditButton);
            rows.Own(GtkSignals.OnClicked(edit, () => ViewModel.EditVirtualFolder(item)));
        }

        if (item.HasVirtualBlockActions || item.IsPlacedRow)
        {
            var action = item.IsHidden ? Translator.FolderCustomization_Show : Translator.FolderOperation_HideVirtualFolderInAccount;
            var hide = WinoSettingsRows.Suffix(row, WinoIcons.ToggleButton(WinoIconGlyph.EyeOff, $"{action}: {name}"));
            hide.SetValign(Gtk.Align.Center);
            hide.SetActive(item.IsHidden);
            hide.SetTooltipText(action);
            rows.Own(GtkSignals.OnToggled(hide, () =>
            {
                if (hide.GetActive() != item.IsHidden) Observe(ViewModel.ToggleHiddenAsync(item));
            }));
            if (item.IsHidden) row.AddCssClass("dim-label");
        }

        if (item.HasVirtualBlockActions)
        {
            var pin = WinoSettingsRows.Suffix(row, WinoSettingsRows.GlyphButton(WinoIconGlyph.Pin, $"{Translator.FolderOperation_ShowVirtualFolderInAccountList}: {name}"));
            pin.SetTooltipText(Translator.FolderOperation_ShowVirtualFolderInAccountList);
            rows.Own(GtkSignals.OnClicked(pin, () => Observe(ViewModel.ShowInAccountListAsync(item))));
        }
        else if (item.IsPlacedRow)
        {
            var back = WinoSettingsRows.Suffix(row, rows.Button(Translator.FolderOperation_MoveVirtualFolderBack, () => Observe(ViewModel.MoveBackAsync(item))));
            back.SetValign(Gtk.Align.Center);
            WinoA11y.Rename(back, $"{Translator.FolderOperation_MoveVirtualFolderBack}: {name}");
        }

        WinoA11y.Rename(row, item.HasStateTag ? $"{name}, {item.StateTag}" : $"{name}, {Translator.VirtualFolderList_Tag}");
        return new FolderRow(rows.Scope, new WinoDragRow(row, name));
    }

    /// <summary>The name on its color chip when the folder has a color (the sidebar's <c>WinoShellRow</c> markup).</summary>
    private static void ApplyTitle(Adw.ActionRow row, FolderCustomizationItemViewModel item)
    {
        var text = item.FolderName ?? string.Empty;
        if (item.HasColor && IsHexColor(item.BackgroundColorHex))
        {
            var foreground = IsHexColor(item.TextColorHex) ? $" foreground=\"{item.TextColorHex}\"" : string.Empty;
            row.SetUseMarkup(true);
            row.SetTitle($"<span background=\"{item.BackgroundColorHex}\"{foreground}> {GLib.Functions.MarkupEscapeText(text, -1)} </span>");
            return;
        }
        row.SetUseMarkup(false);
        row.SetTitle(text);
    }

    private static bool IsHexColor(string? value) => value is { Length: 7 } && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit);

    private static void UpdateHidden(FolderCustomizationItemViewModel item, Adw.ActionRow row, Gtk.Label tag, Gtk.ToggleButton hide, ref bool applying)
    {
        var name = item.FolderName ?? string.Empty;
        var isHidden = item.IsHidden;
        tag.SetVisible(isHidden);
        if (isHidden) row.AddCssClass("dim-label");
        else row.RemoveCssClass("dim-label");
        applying = true;
        hide.SetActive(isHidden);
        applying = false;
        var action = isHidden ? Translator.FolderCustomization_Show : Translator.FolderCustomization_Hide;
        WinoA11y.Label(hide, $"{action}: {name}");
        hide.SetTooltipText(action);
        WinoA11y.Rename(row, isHidden ? $"{name}, {Translator.FolderCustomization_HiddenTag}" : name);
    }

    private static Gtk.Label Tag(string text)
    {
        var tag = Gtk.Label.New(text);
        tag.AddCssClass("caption");
        tag.AddCssClass("wino-chip");
        tag.SetValign(Gtk.Align.Center);
        return tag;
    }

    private static void RefreshCount(Section section)
    {
        var text = string.Format(Translator.FolderCustomization_FolderCountFormat, section.Items.Count);
        var hidden = section.Items.Count(item => item.IsHidden);
        if (hidden > 0) text += " · " + string.Format(Translator.FolderCustomization_HiddenCountFormat, hidden);
        section.Count.SetText(text);
    }

    private void Dropped(WinoDragList source, int from, WinoDragList target, int to)
    {
        if (_sections.FirstOrDefault(section => ReferenceEquals(section.List, source)) is not { } sourceSection
            || _sections.FirstOrDefault(section => ReferenceEquals(section.List, target)) is not { } targetSection)
            return;
        if (from < 0 || from >= sourceSection.Items.Count) return;
        if (ReferenceEquals(sourceSection, targetSection))
        {
            sourceSection.Items.Move(from, Math.Clamp(to, 0, sourceSection.Items.Count - 1));
        }
        else
        {
            var item = sourceSection.Items[from];
            if (!item.CanPin) return;
            sourceSection.Items.RemoveAt(from);
            targetSection.Items.Insert(Math.Clamp(to, 0, targetSection.Items.Count), item);
        }
        Observe(ViewModel.PersistLayoutAsync());
    }

#if DEBUG
    internal bool DebugMove(string folderName, int offset)
    {
        foreach (var section in _sections)
        {
            var index = section.Items.ToList().FindIndex(item => string.Equals(item.FolderName, folderName, StringComparison.Ordinal));
            if (index >= 0) return section.List.Move(index, index + offset);
        }
        return false;
    }

    internal string DebugDescribe()
        => string.Join('\n', _sections.Select(section => $"{section.Group.Root.GetTitle()}|{section.Group.Root.GetVisible()}|{section.Count.GetText()}|"
            + string.Join(", ", section.Items.Select(item => item.FolderName + (item.IsHidden ? " (hidden)" : string.Empty)
                + (item.HasColor ? $" (color {item.BackgroundColorHex}/{item.TextColorHex})" : string.Empty))))) + "\n";

    internal bool DebugChooseColor(string folderName)
    {
        if (_sections.SelectMany(static section => section.Items).FirstOrDefault(item => string.Equals(item.FolderName, folderName, StringComparison.Ordinal)) is not { } item)
            return false;
        Observe(ViewModel.ChooseFolderColorAsync(item));
        return true;
    }
#endif

    private sealed record Section(WinoSettingsGroup Group, WinoDragList List, ObservableCollection<FolderCustomizationItemViewModel> Items,
        Gtk.Label Count, bool Pinnable, bool IsPinned)
    {
        public Dictionary<FolderCustomizationItemViewModel, FolderRow> Rows { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private sealed record FolderRow(BindingScope Scope, WinoDragRow DragRow);
}

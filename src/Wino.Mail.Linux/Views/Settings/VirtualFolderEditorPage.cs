using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.Linux.Settings;
using Wino.Mail.Linux.Infrastructure;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.Data;
using Wino.Presentation.Linux;

namespace Wino.Mail.Linux.Views.Settings;

/// <summary>
/// Create or edit a virtual folder (design boards 4 and 5, Windows VirtualFolderEditorPage): the presets of a new
/// folder, its name, icon and colors, the Sources and Conditions cards, the summary sentence and Delete, Cancel and
/// Save in a bottom bar. Validation and errors are the ViewModel's info bars.
/// </summary>
internal sealed partial class VirtualFolderEditorPage(VirtualFolderEditorPageViewModel viewModel, WinoViewServices services, IPictureStorageService pictures)
    : SettingsPageView<VirtualFolderEditorPageViewModel>(viewModel, services), ISettingsPageTitleSource
{
    private readonly IPictureStorageService _pictures = pictures;
    private readonly List<IDisposable> _presetSignals = [];
    private WinoIcon? _nameIcon;
    private WinoIcon? _previewIcon;
    private Gtk.Label? _previewName;
    private string? _previewClass;

#if DEBUG
    internal static VirtualFolderEditorPage? DebugCurrent { get; private set; }
#endif

    public string? PageTitle => ViewModel.IsEditing && !string.IsNullOrWhiteSpace(ViewModel.Name) ? ViewModel.Name : Translator.VirtualFolderEditor_NewTitle;

    public string? PageDescription => Translator.VirtualFolders_PageDescription;

    public event EventHandler? PageTitleChanged;

    protected override void BuildPage()
    {
        var vm = ViewModel;
        Page.SetBottomBar(BuildCommands());
        BuildPresets();

        var name = WinoSettingsRows.Action(Translator.VirtualFolderEditor_FolderName, null);
        var nameIcon = _nameIcon = new WinoIcon(vm.Glyph, WinoSettingsRows.GlyphSize);
        nameIcon.Root.SetValign(Gtk.Align.Center);
        name.AddPrefix(nameIcon.Root);
        var nameEntry = WinoSettingsRows.Suffix(name, Settings.TextSuffix(vm, Translator.VirtualFolderEditor_FolderName, Translator.VirtualFolderEditor_FolderNamePlaceholder,
            nameof(vm.Name), static s => s.Name, static (s, v) => s.Name = v, 24));
        nameEntry.SetHexpand(true);

        var appearance = WinoSettingsRows.Action(Translator.VirtualFolderEditor_IconAndColors, vm.AppearanceStatusText, WinoIconGlyph.Color);
        Settings.Subtitle(appearance, vm, nameof(vm.AppearanceStatusText), static s => s.AppearanceStatusText);
        var preview = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        preview.AddCssClass("card");
        preview.SetValign(Gtk.Align.Center);
        preview.SetMarginTop(4);
        preview.SetMarginBottom(4);
        var previewIcon = _previewIcon = new WinoIcon(vm.Glyph, 16);
        previewIcon.Root.SetMarginStart(8);
        previewIcon.Root.SetValign(Gtk.Align.Center);
        var previewName = _previewName = Gtk.Label.New(string.Empty);
        previewName.SetMarginEnd(8);
        previewName.SetMarginTop(4);
        previewName.SetMarginBottom(4);
        previewName.SetEllipsize(Pango.EllipsizeMode.End);
        previewName.SetMaxWidthChars(18);
        preview.Append(previewIcon.Root);
        preview.Append(previewName);
        preview.AccessibleRole = Gtk.AccessibleRole.Presentation;
        WinoSettingsRows.Suffix(appearance, preview);
        var change = WinoSettingsRows.Suffix(appearance, Settings.Button(Translator.VirtualFolderEditor_Change, () => Observe(ViewModel.ChooseIconAndColorsAsync())));
        change.SetValign(Gtk.Align.Center);
        WinoA11y.Rename(change, $"{Translator.VirtualFolderEditor_Change}: {Translator.VirtualFolderEditor_IconAndColors}");
        AddGroup(null, name, appearance);

        Settings.Bind(vm, nameof(vm.Name), static s => s.Name, _ =>
        {
            RefreshPreview();
            PageTitleChanged?.Invoke(this, EventArgs.Empty);
        });
        Settings.Bind(vm, nameof(vm.Glyph), static s => s.Glyph, _ => RefreshPreview());
        Settings.Bind(vm, nameof(vm.TextColorHex), static s => s.TextColorHex, _ => RefreshPreview());
        Settings.Bind(vm, nameof(vm.BackgroundColorHex), static s => s.BackgroundColorHex, _ => RefreshPreview());
        Settings.Bind(vm, nameof(vm.IsEditing), static s => s.IsEditing, _ => PageTitleChanged?.Invoke(this, EventArgs.Empty));

        BuildSources();
        BuildConditions();

        var summary = Gtk.Label.New(null);
        summary.SetWrap(true);
        summary.SetXalign(0);
        summary.SetMarginTop(12);
        summary.SetMarginBottom(12);
        summary.SetMarginStart(12);
        summary.SetMarginEnd(12);
        var summaryLine = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var info = WinoIcons.Label(WinoIconGlyph.Info, 16);
        info.SetValign(Gtk.Align.Start);
        info.SetMarginTop(12);
        info.SetMarginStart(12);
        summaryLine.Append(info);
        summaryLine.Append(summary);
        AddGroup(null, WinoSettingsRows.Custom(summaryLine, Translator.VirtualFolderEditor_Sources));
        Settings.Bind(vm, nameof(vm.SummaryText), static s => s.SummaryText, text =>
        {
            summary.SetText(text ?? string.Empty);
            WinoA11y.Label(summaryLine, text ?? string.Empty);
        });
#if DEBUG
        DebugCurrent = this;
#endif
    }

    protected override async Task NavigateAsync(NavigationMode mode, object? parameter)
    {
        await base.NavigateAsync(mode, parameter);
        await ViewModel.LoadAsync(parameter ?? new object());
        await Dispatcher.ExecuteOnUIThread(() =>
        {
            if (IsReleased) return;
            PageTitleChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    protected override Task DeactivateAsync()
    {
#if DEBUG
        if (ReferenceEquals(DebugCurrent, this)) DebugCurrent = null;
#endif
        foreach (var signal in _presetSignals) signal.Dispose();
        _presetSignals.Clear();
        _accountTileScope?.Scope.Dispose();
        _tiles.Clear();
        _pickedRows?.Scope.Dispose();
        _conditionRows?.Scope.Dispose();
        return base.DeactivateAsync();
    }

    private Gtk.ActionBar BuildCommands()
    {
        var vm = ViewModel;
        var bar = Gtk.ActionBar.New();
        var delete = Settings.Button(Translator.VirtualFolderEditor_Delete, () => Observe(ViewModel.DeleteAsync()), destructive: true, icon: WinoIconGlyph.Delete);
        WinoA11y.Rename(delete, Translator.VirtualFolderEditor_Delete);
        Settings.Visible(delete, vm, nameof(vm.IsExisting), static s => s.IsExisting);
        var cancel = Settings.Button(Translator.Buttons_Cancel, ViewModel.Cancel);
        var save = Settings.Button(Translator.Buttons_Save, () => Observe(ViewModel.SaveAsync()), suggested: true);
        Settings.Enabled(save, vm, nameof(vm.CanSave), static s => s.CanSave);
        bar.PackStart(delete);
        bar.PackEnd(save);
        bar.PackEnd(cancel);
        return bar;
    }

    /// <summary>
    /// "Start from": one card per preset in three equal columns (two rows), fewer when the page is narrow; shown for a new
    /// folder only. A card fills the form, which stays editable.
    /// </summary>
    private void BuildPresets()
    {
        var vm = ViewModel;
        var wrap = Gtk.FlowBox.New();
        wrap.SetSelectionMode(Gtk.SelectionMode.None);
        wrap.SetHomogeneous(true);
        wrap.SetMinChildrenPerLine(1);
        wrap.SetMaxChildrenPerLine(3);
        wrap.SetColumnSpacing(8);
        wrap.SetRowSpacing(8);
        WinoA11y.Label(wrap, Translator.VirtualFolderEditor_StartFrom);
        foreach (var preset in vm.Presets)
        {
            var button = Gtk.Button.New();
            button.AddCssClass("card");
            button.AddCssClass("wino-virtual-preset");
            button.SetSizeRequest(150, -1);
            button.SetHexpand(true);
            var content = Gtk.Box.New(Gtk.Orientation.Vertical, 4);
            content.SetMarginTop(8);
            content.SetMarginBottom(8);
            content.SetMarginStart(10);
            content.SetMarginEnd(10);
            var glyph = WinoIcons.Label(preset.Glyph, 20);
            glyph.SetHalign(Gtk.Align.Start);
            glyph.AddCssClass("accent");
            var title = Gtk.Label.New(preset.Title);
            title.AddCssClass("heading");
            title.SetXalign(0);
            title.SetWrap(true);
            title.SetMaxWidthChars(1);
            title.SetHexpand(true);
            var description = Gtk.Label.New(preset.Description);
            description.AddCssClass("caption");
            description.AddCssClass("dim-label");
            description.SetXalign(0);
            description.SetWrap(true);
            description.SetMaxWidthChars(1);
            description.SetHexpand(true);
            content.Append(glyph);
            content.Append(title);
            content.Append(description);
            button.SetChild(content);
            WinoA11y.Label(button, preset.Title);
            WinoA11y.Description(button, preset.Description);
            var chosen = preset;
            _presetSignals.Add(GtkSignals.OnClicked(button, () => ViewModel.ApplyPreset(chosen)));
            wrap.Append(button);
            if (button.GetParent() is Gtk.FlowBoxChild child) child.SetFocusable(false);
        }
        var group = Page.AddGroup(Translator.VirtualFolderEditor_StartFrom);
        group.HidesWhenEmpty = false;
        group.Root.Add(wrap);
        Settings.Visible(group.Root, vm, nameof(vm.IsNew), static s => s.IsNew);
    }

    /// <summary>The icon takes the text color; the name sits on its background color, like the folder row in the pane.</summary>
    private void RefreshPreview()
    {
        if (IsReleased || _previewName is null || _previewIcon is null || _nameIcon is null) return;
        var vm = ViewModel;
        var text = string.IsNullOrWhiteSpace(vm.Name) ? Translator.VirtualFolderEditor_FolderName : vm.Name.Trim();
        _previewName.SetText(text);
        _previewIcon.SetIcon(vm.Glyph);
        _nameIcon.SetIcon(vm.Glyph);
        var tint = VirtualFolderPresentation.IsHexColor(vm.TextColorHex) ? vm.TextColorHex : null;
        _previewIcon.TintHex = tint;
        _nameIcon.TintHex = tint;
        var nameClass = VirtualFolderPresentation.IsHexColor(vm.BackgroundColorHex)
            ? Wino.Presentation.Linux.Style.WinoTint.FillClassFor(vm.BackgroundColorHex, tint)
            : Wino.Presentation.Linux.Style.WinoTint.ClassFor(tint);
        if (!string.Equals(nameClass, _previewClass, StringComparison.Ordinal))
        {
            if (_previewClass is not null) _previewName.RemoveCssClass(_previewClass);
            if (nameClass is not null) _previewName.AddCssClass(nameClass);
            _previewClass = nameClass;
        }
        if (VirtualFolderPresentation.IsHexColor(vm.BackgroundColorHex)) _previewName.AddCssClass(Wino.Presentation.Linux.Style.WinoCssClass.ShellTitleChip);
        else _previewName.RemoveCssClass(Wino.Presentation.Linux.Style.WinoCssClass.ShellTitleChip);
    }
}

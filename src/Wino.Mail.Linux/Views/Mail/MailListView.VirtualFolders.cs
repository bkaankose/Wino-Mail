using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// A virtual folder open in the list (design board 8): the strip above the list with its icon, name, the Virtual tag,
/// what it searches and Edit; the "source folder is missing" bar; the empty state with Edit and Synchronize. Search is
/// local only, so the reach and scope choices are hidden.
/// </summary>
internal sealed partial class MailListView
{
    private Gtk.Box? _virtualStrip;
    private WinoIcon? _virtualIcon;
    private Gtk.Label? _virtualName;
    private Gtk.Label? _virtualSubtitle;
    private WinoInfoBar? _virtualMissing;
    private string? _virtualNameClass;

    partial void SetUpVirtualFolders()
    {
        var self = _self;
        var strip = _virtualStrip = Gtk.Box.New(Gtk.Orientation.Vertical, 2);
        strip.AddCssClass("wino-virtual-folder-strip");
        strip.SetMarginStart(12);
        strip.SetMarginEnd(8);
        strip.SetMarginTop(6);
        strip.SetMarginBottom(4);
        strip.SetVisible(false);

        var line = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        var icon = _virtualIcon = new WinoIcon(WinoIconGlyph.Folder, 18);
        icon.Root.SetValign(Gtk.Align.Center);
        line.Append(icon.Root);
        var name = _virtualName = Gtk.Label.New(string.Empty);
        name.AddCssClass("heading");
        name.SetEllipsize(Pango.EllipsizeMode.End);
        name.SetXalign(0);
        name.SetValign(Gtk.Align.Center);
        line.Append(name);
        var tag = new WinoChip { Text = Translator.VirtualFolderList_Tag };
        tag.SetColors(null, null, accent: true);
        tag.Root.SetValign(Gtk.Align.Center);
        line.Append(tag.Root);
        var spacer = Gtk.Box.New(Gtk.Orientation.Horizontal, 0);
        spacer.SetHexpand(true);
        line.Append(spacer);
        var edit = WinoIcons.Button(WinoIconGlyph.Edit, Translator.VirtualFolderList_EditButton);
        edit.SetTooltipText(Translator.VirtualFolderList_EditButton);
        edit.SetValign(Gtk.Align.Center);
        Bindings.Own(GtkSignals.OnClicked(edit, () => self.Value?.EditVirtualFolder()));
        line.Append(edit);
        strip.Append(line);

        var subtitle = _virtualSubtitle = Gtk.Label.New(string.Empty);
        subtitle.AddCssClass("caption");
        subtitle.AddCssClass("dim-label");
        subtitle.SetXalign(0);
        subtitle.SetEllipsize(Pango.EllipsizeMode.End);
        strip.Append(subtitle);

        var missing = _virtualMissing = Bindings.Own(new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.VirtualFolderList_MissingSourceTitle, string.Empty)
        {
            ActionTitle = Translator.VirtualFolderList_EditButton,
            IsClosable = false,
            IsOpen = false,
        });
        missing.Root.SetMarginStart(4);
        missing.Root.SetMarginEnd(4);
        missing.Root.SetMarginBottom(6);
        missing.ActionInvoked += _ => self.Value?.EditVirtualFolder();

        // The strip sits above the pivots and the filter row, the missing-source bar with the other bars below them.
        HeaderSlot.Prepend(strip);
        HeaderSlot.Append(missing.Root);

        Bindings.Own(_states);
        _states.EditRequested += () => self.Value?.EditVirtualFolder();
        _states.SynchronizeRequested += () =>
        {
            if (self.Value is { } view && view.ViewModel.SyncFolderCommand.CanExecute(null)) view.ViewModel.SyncFolderCommand.Execute(null);
        };

        Bind.Bind(nameof(MailListPageViewModel.ActiveFolder), static vm => vm.ActiveFolder, _ => UpdateVirtualFolder());
        Bind.Bind(nameof(MailListPageViewModel.VirtualFolderSubtitle), static vm => vm.VirtualFolderSubtitle, text => _virtualSubtitle?.SetText(text ?? string.Empty));
        Bind.Bind(nameof(MailListPageViewModel.VirtualFolderDescription), static vm => vm.VirtualFolderDescription, text => _states.SetVirtualDescription(text));
        Bind.BindAny(static vm => (vm.IsVirtualFolderSourceMissing, vm.VirtualFolderMissingSourceMessage), _ => UpdateVirtualMissing());
    }

    private void EditVirtualFolder()
    {
        if (!IsReleased && ViewModel.EditVirtualFolderCommand.CanExecute(null)) ViewModel.EditVirtualFolderCommand.Execute(null);
    }

    private void UpdateVirtualFolder()
    {
        if (IsReleased || _virtualStrip is null || _virtualIcon is null || _virtualName is null) return;
        var folder = ViewModel.ActiveVirtualFolder;
        _virtualStrip.SetVisible(folder is not null);
        _scopeBar?.SetReachAndScopeVisible(folder is null);
        if (folder is not null && _scopeBar is { IsOnline: true } bar) bar.IsOnline = false;
        UpdateVirtualMissing();
        if (folder is null) return;

        _virtualIcon.SetIcon(folder.IconGlyph);
        _virtualIcon.TintHex = folder.TextColorHex;
        _virtualName.SetText(folder.FolderName);
        var nameClass = folder.HasBackgroundColor
            ? WinoTint.FillClassFor(folder.BackgroundColorHex, folder.TextColorHex)
            : WinoTint.ClassFor(folder.TextColorHex);
        if (!string.Equals(nameClass, _virtualNameClass, StringComparison.Ordinal))
        {
            if (_virtualNameClass is not null) _virtualName.RemoveCssClass(_virtualNameClass);
            if (nameClass is not null) _virtualName.AddCssClass(nameClass);
            _virtualNameClass = nameClass;
        }
        if (folder.HasBackgroundColor) _virtualName.AddCssClass(WinoCssClass.ShellTitleChip);
        else _virtualName.RemoveCssClass(WinoCssClass.ShellTitleChip);
        WinoA11y.Label(_virtualStrip, $"{folder.FolderName}, {Translator.VirtualFolderList_Tag}");
    }

    private void UpdateVirtualMissing()
    {
        if (IsReleased || _virtualMissing is null) return;
        var open = ViewModel.IsVirtualFolderView && ViewModel.IsVirtualFolderSourceMissing;
        _virtualMissing.Message = ViewModel.VirtualFolderMissingSourceMessage;
        _virtualMissing.IsOpen = open;
    }

#if DEBUG
    internal string DebugVirtualFolderState()
        => $"virtual={ViewModel.IsVirtualFolderView} strip={_virtualStrip?.GetVisible()} name={_virtualName?.GetText()} subtitle={_virtualSubtitle?.GetText()} missing={_virtualMissing?.IsOpen}:{ViewModel.VirtualFolderMissingSourceMessage} rows={RowCount}";
#endif
}

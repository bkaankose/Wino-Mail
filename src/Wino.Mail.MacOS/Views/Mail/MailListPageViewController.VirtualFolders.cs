using AppKit;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.AppKit.Common;
using Wino.Mail.Controls.AppKit.Settings;
using Wino.Mail.MacOS.Views.Settings;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Presentation.AppKit;

namespace Wino.Mail.MacOS.Views.Mail;

/// <summary>
/// An open virtual folder (Windows MailListPage): the header strip with its icon chip, name, "Virtual" tag, what it
/// searches and "Edit virtual folder"; the "A source folder is missing." bar; and the empty state's sentence, local-only
/// note and Edit and Synchronize buttons.
/// </summary>
public sealed partial class MailListPageViewController
{
    private NSView _virtualStrip = null!;
    private WinoSurfaceView _virtualChip = null!;
    private WinoIconView _virtualIcon = null!;
    private NSTextField _virtualName = null!;
    private NSTextField _virtualSubtitle = null!;
    private NSView _missingSourceRow = null!;
    private WinoInfoBar _missingSourceBar = null!;
    private NSStackView _virtualEmptyButtons = null!;

    private NSView BuildVirtualFolderStrip()
    {
        (_virtualChip, _virtualIcon) = VirtualFolderPresentation.Chip(WinoIconGlyph.Folder, null, null, 28, 15);
        _virtualName = WinoStyle.Label(string.Empty, WinoStyle.BodyStrong, WinoStyle.PrimaryText);
        var tagLabel = WinoStyle.Label(Translator.VirtualFolderList_Tag, WinoStyle.Caption, WinoStyle.Accent);
        var tag = new WinoSurfaceView { Fill = WinoStyle.Accent.ColorWithAlphaComponent(0.14f), CornerRadius = 4, TranslatesAutoresizingMaskIntoConstraints = false };
        WinoLayout.Fill(tagLabel, tag, 1, 6, 1, 6);
        var title = WinoLayout.HStack(6, _virtualName, tag);
        title.Alignment = NSLayoutAttribute.CenterY;
        _virtualSubtitle = WinoStyle.Label(string.Empty, WinoStyle.Caption, WinoStyle.SecondaryText);
        _virtualSubtitle.LineBreakMode = NSLineBreakMode.TruncatingTail;
        _virtualSubtitle.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var text = WinoLayout.VStack(1, title, _virtualSubtitle);
        text.Alignment = NSLayoutAttribute.Leading;
        text.SetContentCompressionResistancePriority(250, NSLayoutConstraintOrientation.Horizontal);
        var edit = SettingsBinder.CreateButton(string.Empty, icon: WinoIconGlyph.Edit);
        edit.ControlSize = NSControlSize.Small;
        edit.ToolTip = Translator.VirtualFolderList_EditButton;
        WinoAccessibility.Label(edit, Translator.VirtualFolderList_EditButton);
        edit.Activated += (_, _) => ViewModel.EditVirtualFolderCommand.Execute(null);
        var row = WinoLayout.HStack(WinoStyle.Space2, _virtualChip, text, WinoLayout.Spacer(), edit);
        row.Alignment = NSLayoutAttribute.CenterY;
        _virtualStrip = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(row, _virtualStrip, 2, 10, 8, 8);
        return _virtualStrip;
    }

    private NSView BuildMissingSourceBar()
    {
        _missingSourceBar = new WinoInfoBar(WinoInfoBarSeverity.Warning, Translator.VirtualFolderList_MissingSourceTitle, null)
        {
            ActionTitle = Translator.VirtualFolderList_EditButton,
            IsClosable = false
        };
        _missingSourceBar.ActionInvoked += (_, _) => ViewModel.EditVirtualFolderCommand.Execute(null);
        _missingSourceRow = new NSView { TranslatesAutoresizingMaskIntoConstraints = false, Hidden = true };
        WinoLayout.Fill(_missingSourceBar, _missingSourceRow, 0, 4, 6, 4);
        return _missingSourceRow;
    }

    /// <summary>Edit and Synchronize under the empty state of a virtual folder.</summary>
    private NSView BuildVirtualEmptyButtons()
    {
        var edit = SettingsBinder.CreateButton(Translator.VirtualFolderList_EditButton, icon: WinoIconGlyph.Edit);
        edit.Activated += (_, _) => ViewModel.EditVirtualFolderCommand.Execute(null);
        var sync = SettingsBinder.CreateButton(Translator.VirtualFolderList_Synchronize, icon: WinoIconGlyph.Sync);
        sync.Activated += (_, _) => ViewModel.SyncFolderCommand.Execute(null);
        _virtualEmptyButtons = WinoLayout.HStack(WinoStyle.Space2, edit, sync);
        _virtualEmptyButtons.Hidden = true;
        return _virtualEmptyButtons;
    }

    private void UpdateVirtualFolderViews()
    {
        if (_virtualStrip is null) return;
        var virtualFolder = ViewModel.ActiveFolder as VirtualFolderMenuItem;
        _virtualStrip.Hidden = virtualFolder is null;
        if (virtualFolder is not null)
        {
            VirtualFolderPresentation.Apply(_virtualChip, _virtualIcon, virtualFolder.IconGlyph, virtualFolder.TextColorHex, virtualFolder.BackgroundColorHex);
            _virtualName.StringValue = virtualFolder.FolderName;
            _virtualSubtitle.StringValue = ViewModel.VirtualFolderSubtitle ?? string.Empty;
            _virtualSubtitle.ToolTip = _virtualSubtitle.StringValue;
        }
        bool missing = virtualFolder is not null && ViewModel.IsVirtualFolderSourceMissing;
        _missingSourceRow.Hidden = !missing;
        _missingSourceBar.Hidden = !missing;
        _missingSourceBar.Message = ViewModel.VirtualFolderMissingSourceMessage;
        UpdateOverlays();
    }

    private void BindVirtualFolder()
    {
        Bind(nameof(ViewModel.ActiveFolder), vm => vm.ActiveFolder, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.VirtualFolderSubtitle), vm => vm.VirtualFolderSubtitle, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.VirtualFolderDescription), vm => vm.VirtualFolderDescription, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.IsVirtualFolderSourceMissing), vm => vm.IsVirtualFolderSourceMissing, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.VirtualFolderMissingSourceMessage), vm => vm.VirtualFolderMissingSourceMessage, _ => UpdateVirtualFolderViews());
    }
}

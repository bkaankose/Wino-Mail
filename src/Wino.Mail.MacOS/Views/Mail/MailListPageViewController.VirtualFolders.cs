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
/// An open virtual folder (Windows MailListPage): no header strip above its mail; the "A source folder is missing." bar,
/// and the empty state's sentence, local-only note and Edit and Synchronize buttons.
/// </summary>
public sealed partial class MailListPageViewController
{
    private NSView _missingSourceRow = null!;
    private WinoInfoBar _missingSourceBar = null!;
    private NSStackView _virtualEmptyButtons = null!;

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
        if (_missingSourceRow is null) return;
        var virtualFolder = ViewModel.ActiveFolder as VirtualFolderMenuItem;
        bool missing = virtualFolder is not null && ViewModel.IsVirtualFolderSourceMissing;
        _missingSourceRow.Hidden = !missing;
        _missingSourceBar.Hidden = !missing;
        _missingSourceBar.Message = ViewModel.VirtualFolderMissingSourceMessage;
        UpdateOverlays();
    }

    private void BindVirtualFolder()
    {
        Bind(nameof(ViewModel.ActiveFolder), vm => vm.ActiveFolder, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.VirtualFolderDescription), vm => vm.VirtualFolderDescription, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.IsVirtualFolderSourceMissing), vm => vm.IsVirtualFolderSourceMissing, _ => UpdateVirtualFolderViews());
        Bind(nameof(ViewModel.VirtualFolderMissingSourceMessage), vm => vm.VirtualFolderMissingSourceMessage, _ => UpdateVirtualFolderViews());
    }
}

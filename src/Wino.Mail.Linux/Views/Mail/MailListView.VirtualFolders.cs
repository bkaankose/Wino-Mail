using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.Linux.Common;
using Wino.Mail.ViewModels;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Presentation.Linux;
using Wino.Presentation.Linux.Style;

namespace Wino.Mail.Linux.Views.Mail;

/// <summary>
/// A virtual folder open in the list (design board 8): nothing above its mail, the "source folder is missing" bar and the
/// empty state with Edit and Synchronize. Search is local only, so the reach and scope choices are hidden.
/// </summary>
internal sealed partial class MailListView
{
    private WinoInfoBar? _virtualMissing;

    partial void SetUpVirtualFolders()
    {
        var self = _self;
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

        // No header strip above the mail (owner decision): the missing-source bar sits with the other bars below the filter row.
        HeaderSlot.Append(missing.Root);

        Bindings.Own(_states);
        _states.EditRequested += () => self.Value?.EditVirtualFolder();
        _states.SynchronizeRequested += () =>
        {
            if (self.Value is { } view && view.ViewModel.SyncFolderCommand.CanExecute(null)) view.ViewModel.SyncFolderCommand.Execute(null);
        };

        Bind.Bind(nameof(MailListPageViewModel.ActiveFolder), static vm => vm.ActiveFolder, _ => UpdateVirtualFolder());
        Bind.Bind(nameof(MailListPageViewModel.VirtualFolderDescription), static vm => vm.VirtualFolderDescription, text => _states.SetVirtualDescription(text));
        Bind.BindAny(static vm => (vm.IsVirtualFolderSourceMissing, vm.VirtualFolderMissingSourceMessage), _ => UpdateVirtualMissing());
    }

    private void EditVirtualFolder()
    {
        if (!IsReleased && ViewModel.EditVirtualFolderCommand.CanExecute(null)) ViewModel.EditVirtualFolderCommand.Execute(null);
    }

    private void UpdateVirtualFolder()
    {
        if (IsReleased) return;
        var isVirtual = ViewModel.ActiveVirtualFolder is not null;
        ShowsSearchReach = !isVirtual;
        if (isVirtual) SetSearchReach(SearchBarReach.DownloadedOnly);
        SearchReachChanged?.Invoke();
        UpdateScopeBar();
        UpdateVirtualMissing();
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
        => $"virtual={ViewModel.IsVirtualFolderView} folder={ViewModel.ActiveVirtualFolder?.FolderName} missing={_virtualMissing?.IsOpen}:{ViewModel.VirtualFolderMissingSourceMessage} rows={RowCount}";
#endif
}

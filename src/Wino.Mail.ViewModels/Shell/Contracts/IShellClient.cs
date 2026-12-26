#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Interfaces;
using Wino.Mail.ViewModels.Calendar;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.Shell.Contracts;

/// <summary>
/// Mail specific surface used by the mail menu item templates and the mail drag and drop
/// behaviours. The shell itself never touches this.
/// </summary>
public interface IMailShellClient : IShellMenuProvider
{
    IMenuItem CreatePrimaryMenuItem { get; }

    IEnumerable<FolderOperationMenuItem> GetFolderContextMenuActions(IBaseFolderMenuItem folder);
    Task HandleAccountCreatedAsync(MailAccount createdAccount);
    Task NavigateFolderAsync(IBaseFolderMenuItem baseFolderMenuItem, TaskCompletionSource<bool>? folderInitAwaitTask = null);
    Task ChangeLoadedAccountAsync(IAccountMenuItem clickedBaseAccountMenuItem, bool navigateInbox = true);
    Task PerformFolderOperationAsync(FolderOperation operation, IBaseFolderMenuItem folderMenuItem);

    /// <summary>
    /// Marks every mail in the Inbox of each account held by the menu item as read.
    /// A merged account covers the Inbox of every linked account.
    /// </summary>
    Task MarkAccountInboxesAsReadAsync(IAccountMenuItem accountMenuItem);
    Task PerformMoveOperationAsync(IEnumerable<MailCopy> items, IBaseFolderMenuItem targetFolderMenuItem);

    /// <summary>The dragged mails a drop on the folder moves (<see cref="MenuItems.MailDropRules"/>); empty when the drop is refused.</summary>
    List<MailCopy> GetMailsToMove(IBaseFolderMenuItem targetFolderMenuItem, IEnumerable<MailCopy> items);

    /// <summary>The dragged mails a drop on an account row moves (<see cref="MenuItems.MailDropRules.MailsForAccount"/>); empty when the drop is refused.</summary>
    List<MailCopy> GetMailsToMoveToAccount(IAccountMenuItem targetAccountMenuItem, IEnumerable<MailCopy> items);

    /// <summary>Asks for a folder of the dropped-on account and moves the mails there. Cancelling the question moves nothing.</summary>
    Task MoveMailsToAccountAsync(IEnumerable<MailCopy> items, IAccountMenuItem targetAccountMenuItem);

    /// <summary>Whether the folder can be dragged to another folder or to the top level of its account.</summary>
    bool CanDragFolder(IBaseFolderMenuItem folderMenuItem);

    /// <summary>Whether a drop of the dragged folder on the target folder moves it there (<see cref="FolderMoveRules"/>).</summary>
    bool CanMoveFolder(IBaseFolderMenuItem folderMenuItem, IBaseFolderMenuItem targetFolderMenuItem);

    /// <summary>Whether a drop of the dragged folder on its own account's row moves it to the top level.</summary>
    bool CanMoveFolderToTopLevel(IBaseFolderMenuItem folderMenuItem, IAccountMenuItem accountMenuItem);

    /// <summary>Moves the folder, with its mail and subfolders, under the target folder; without a target, to the top level.</summary>
    Task MoveFolderAsync(IBaseFolderMenuItem folderMenuItem, IBaseFolderMenuItem? targetFolderMenuItem);
    Task CreateRootFolderAsync(IAccountMenuItem accountMenuItem);
    Task CreateNewMailForAsync(MailAccount account);

    /// <summary>
    /// Runs the fix for an account that needs attention, such as signing in again.
    /// </summary>
    Task HandleAccountAttentionAsync(MailAccount account);
}

/// <summary>
/// Calendar specific surface bound by the calendar pane menu item templates.
/// </summary>
public interface ICalendarShellClient : IShellMenuProvider
{
    IStatePersistanceService StatePersistenceService { get; }
    IEnumerable DateNavigationHeaderItems { get; }
    int SelectedDateNavigationHeaderIndex { get; }
    VisibleDateRange? CurrentVisibleRange { get; }
    string VisibleDateRangeText { get; }
    bool CanSynchronizeCalendars { get; }
    ICommand SyncCommand { get; }
    ICommand TodayClickedCommand { get; }
    ICommand DateClickedCommand { get; }
    ICommand PreviousDateRangeCommand { get; }
    ICommand NextDateRangeCommand { get; }
    IEnumerable GroupedAccountCalendars { get; }

    /// <summary>The days with events, for the dots in the date picker.</summary>
    CalendarEventDays EventDays { get; }
    void OpenDayView(System.DateOnly date);
    void OpenMonthView(System.DateOnly date);
}

/// <summary>
/// The shell's own view model. It hosts whatever menu the navigated page published and
/// knows nothing else about the content.
/// </summary>
public interface IShellViewModel
{
    WinoApplicationMode CurrentMode { get; }
    ShellMenu? CurrentMenu { get; }
    object? SelectedMenuItem { get; set; }

    void SetCurrentMode(WinoApplicationMode mode);
    IShellMenuProvider GetProvider(WinoApplicationMode mode);
}

/// <summary>
/// The page hosting the inner shell frame.
/// </summary>
public interface IShellHost
{
    bool HasShellContent { get; }

    void ActivateMode(WinoApplicationMode mode, ShellModeActivationContext activationContext);
}

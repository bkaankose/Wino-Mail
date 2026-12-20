using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.AppLock;
using Wino.Core.Domain.Models.Calendar;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Models.Synchronization;
using Wino.Core.Domain.Models.Tasks;
using Wino.Core.Domain.Misc;
using Wino.Core.Requests;
using Wino.Core.Requests.Tasks;
using Wino.Mail.ViewModels.Common;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Helpers;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.ViewModels.Common.Data;
using Wino.Mail.ViewModels.MenuItems;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Shell.Contracts;
using Wino.Services.Interfaces;
using Wino.Core.Domain.Helpers;

namespace Wino.Mail.ViewModels;

/// <summary>
/// To Do mode state and shell menu. Provider data is kept in ITaskService; this VM only
/// projects the selected list/view and performs optimistic local mutations.
/// </summary>
public partial class ToDoPageViewModel : MailBaseViewModel, IShellMenuOwner, IShellMenuProvider,
    IRecipient<TaskSynchronizationCompleted>,
    IRecipient<TaskStateChanged>,
    IRecipient<BulkTaskChanged>,
    IRecipient<AccountUpdatedMessage>,
    IRecipient<AccountRemovedMessage>,
    IRecipient<AccountLayoutChanged>,
    IRecipient<PreferenceChangedMessage>
{
    public event EventHandler<TaskComposerFocusRequestedEventArgs> TaskComposerFocusRequested;

    private readonly ITaskQueryService _taskService;
    private readonly ITaskService _taskMutationService;
    private readonly IAccountService _accountService;
    private readonly AccountGroupPaneItems _accountGroupItems;
    private List<MergedInbox> _accountGroups = [];
    private readonly IWinoRequestDelegator _requestDelegator;
    private readonly INavigationService _navigationService;
    private readonly ICalendarService _calendarService;
    private readonly IMailProviderRegistry _providers;
    private readonly IMailDialogService _dialogService;
    private readonly IPreferencesService _preferencesService;
    private readonly ITaskCompletionSound _taskCompletionSound;
    private readonly NewTaskListMenuItem _newListMenuItem = new();
    private readonly SeperatorItem _commandSeparator = new();
    private readonly SeperatorItem _smartViewSeparator = new();
    private readonly SeperatorItem _accountSeparator = new();
    private readonly MyDayTaskMenuItem _myDayMenuItem = new();
    private readonly PlannedTaskMenuItem _plannedMenuItem = new();
    private readonly ImportantTaskMenuItem _importantMenuItem = new();
    private readonly Dictionary<Guid, AccountTaskListAccountMenuItem> _accountGroupMenuItems = [];
    private readonly Dictionary<Guid, AccountTaskListGroupMenuItem> _taskListGroupMenuItems = [];
    private readonly Dictionary<Guid, AccountTaskListMenuItem> _listMenuItems = [];
    private readonly ObservableCollection<TaskGroup> _taskGroups = [];
    private readonly Dictionary<Guid, TaskItemViewModel> _taskItems = [];
    private readonly List<Guid> _taskOrder = [];
    private readonly Dictionary<Guid, AccountTask> _menuCountTasks = [];
    private readonly Dictionary<Guid, AccountTask> _pendingTaskStates = [];
    private readonly Dictionary<Guid, TaskStateChanged> _deferredServerTaskStates = [];
    private readonly Dictionary<Guid, Guid> _pendingDeletedTaskIds = [];
    private readonly Dictionary<Guid, AccountTaskList> _pendingListStates = [];
    private readonly Dictionary<Guid, Guid> _pendingDeletedListIds = [];
    private readonly SemaphoreSlim _reloadSemaphore = new(1, 1);
    private bool _isPaneCompact;
    private volatile bool _isPreparedForShellShutdown;
    private bool _applyStartViewOnReload;

    // The account whose lists were open in the pane when To Do was left; the start view reopens it.
    private Guid? _openAccountIdAtLeave;
    private bool _isCompletionScopeExplicit;
    private readonly HashSet<Guid> _completedInViewTaskIds = [];
    private Guid? _emptyAccountId;
    private int _suppressSurfaceReloadDepth;
    private object _selectedMenuItem;
    private long _requestedFullReloadVersion;
    private long _completedFullReloadVersion;
    private long _taskReloadVersion;
    private int _activeTaskReloads;
    private int _activeFullReloads;
    private long _accountLoadVersion;
    private Guid? _selectedAccountId;
    private Guid? _listToOpenOnCreate;
    private bool _isUpdatingTaskSelection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(IsTaskEmptyStateVisible))]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    [NotifyCanExecuteChangedFor(nameof(ClearFiltersCommand))]
    public partial string FilterText { get; set; } = string.Empty;

    partial void OnFilterTextChanged(string value)
    {
        if (_suppressSurfaceReloadDepth == 0)
            ReconcileTaskGroups();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuickAddVisible))]
    [NotifyPropertyChangedFor(nameof(IsMyDaySelected))]
    [NotifyCanExecuteChangedFor(nameof(AddTaskCommand))]
    public partial TaskViewKind SelectedView { get; set; } = TaskViewKind.MyDay;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddTaskCommand))]
    public partial AccountTaskList SelectedList { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSelectedTask))]
    [NotifyPropertyChangedFor(nameof(AreStepsAvailableForSelectedTask))]
    public partial TaskItemViewModel SelectedTask { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? SelectedTaskDueDate { get; set; }

    [ObservableProperty]
    public partial bool CanCreateCalendarEvent { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTaskListSurfaceVisible))]
    [NotifyPropertyChangedFor(nameof(IsDetailSurfaceVisible))]
    public partial bool IsCompactLayout { get; set; }

    /// <summary>Client-side ordering. The user's pick is kept per list and smart view on this device.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SortDisplayText))]
    [NotifyPropertyChangedFor(nameof(CanReorderTasks))]
    public partial TaskSortKind SelectedSort { get; set; } = TaskSortKind.DueDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    public partial bool IsSuggestionsOpen { get; set; }

    [ObservableProperty]
    public partial string ComposerText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsComposerExpanded { get; set; }

    /// <summary>Due date staged in the composer, applied to the task on add.</summary>
    [ObservableProperty]
    public partial DateTime? ComposerDueDate { get; set; }

    /// <summary>
    /// Which completion states the surface lists. A single choice, so there is no invalid
    /// combination for the surface to correct after the fact.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletionScopeDisplayText))]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    [NotifyCanExecuteChangedFor(nameof(ClearFiltersCommand))]
    public partial TaskCompletionScope SelectedCompletionScope { get; set; } = TaskCompletionScope.Active;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFiltered))]
    [NotifyCanExecuteChangedFor(nameof(ClearFiltersCommand))]
    public partial bool IsImportantTasksFilterSelected { get; set; }

    partial void OnSelectedSortChanged(TaskSortKind value)
    {
        if (_suppressSurfaceReloadDepth == 0)
            ReconcileTaskGroups();
    }

    partial void OnSelectedCompletionScopeChanged(TaskCompletionScope value)
    {
        _isCompletionScopeExplicit = true;
        ApplyFilterChange();
    }

    partial void OnIsImportantTasksFilterSelectedChanged(bool value) => ApplyFilterChange();

    private void ApplyFilterChange()
    {
        if (_suppressSurfaceReloadDepth == 0)
            ReconcileTaskGroups();
    }

    partial void OnSelectedTaskChanged(TaskItemViewModel value)
    {
        if (!_isUpdatingTaskSelection)
        {
            SelectedTasks.Clear();
            if (value is not null)
                SelectedTasks.Add(value);
            NotifyTaskSelectionChanged();
        }

        SelectedTaskDueDate = value?.DueDate is { } dueDate
            ? new DateTimeOffset(dueDate)
            : null;
        CanCreateCalendarEvent = false;
        BeginSelectedTaskLinksLoad(value);
        OnPropertyChanged(nameof(IsTaskListSurfaceVisible));
        OnPropertyChanged(nameof(IsDetailSurfaceVisible));
        OnPropertyChanged(nameof(CanEditSelectedTask));
        _ = RefreshCalendarEventAvailabilityAsync(value);
    }

    partial void OnSelectedTaskDueDateChanged(DateTimeOffset? value)
    {
        if (CanEditSelectedTask && SelectedTask != null)
            SelectedTask.DueDate = value?.Date;
    }

    partial void OnSelectedListChanged(AccountTaskList value)
    {
        if (value is not null)
        {
            SelectedView = TaskViewKind.All;

            if (_selectedAccountId != value.MailAccountId)
                _ = ChangeSelectedAccountAsync(value.MailAccountId, selectDefaultList: false);
        }

        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(IsQuickAddVisible));
        OnFlaggedMailSurfaceChanged();
        OnPropertyChanged(nameof(IsNamedListSelected));
        OnPropertyChanged(nameof(CanReorderTasks));
        OnPropertyChanged(nameof(IsSmartViewSelected));
        OnPropertyChanged(nameof(IsMyDaySelected));
        OnPropertyChanged(nameof(CanEditSelectedList));
        OnPropertyChanged(nameof(CanDeleteSelectedList));
        OnPropertyChanged(nameof(CanRenameSelectedList));
        OnPropertyChanged(nameof(IsSelectedListReadOnly));
        OnPropertyChanged(nameof(CanEditSelectedTask));
        OnPropertyChanged(nameof(SelectedSurfaceTitle));
        OnPropertyChanged(nameof(SelectedSurfaceSubtitle));
        OnPropertyChanged(nameof(HasSurfaceSubtitle));
        OnPropertyChanged(nameof(ComposerPlaceholder));
        RenameSelectedListCommand.NotifyCanExecuteChanged();
        UpdateSelectedMenuItemReference();
        if (_suppressSurfaceReloadDepth == 0)
            _ = ReloadTasksAsync();
    }

    partial void OnSelectedViewChanged(TaskViewKind value)
    {
        IsSuggestionsOpen = false;
        OnFlaggedMailSurfaceChanged();
        OnPropertyChanged(nameof(SelectedSurfaceTitle));
        OnPropertyChanged(nameof(SelectedSurfaceSubtitle));
        OnPropertyChanged(nameof(HasSurfaceSubtitle));
        OnPropertyChanged(nameof(ComposerPlaceholder));
        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(IsQuickAddVisible));
        if (SelectedList is null && _suppressSurfaceReloadDepth == 0)
            _ = ReloadTasksAsync();
    }

    public ObservableCollection<AccountTaskList> TaskLists { get; } = [];
    public ObservableCollection<AccountTaskListGroup> TaskListGroups { get; } = [];
    public ReadOnlyObservableCollection<TaskGroup> TaskGroups { get; }
    public ObservableCollection<TaskItemViewModel> Suggestions { get; } = [];
    public ObservableCollection<MailAccount> Accounts { get; } = [];
    public ObservableCollection<TaskItemViewModel> SelectedTasks { get; } = [];

    public bool IsEmpty => !IsLoading && TaskGroups.Sum(group => group.Count) == 0;
    public bool HasPendingPresentationWork => IsLoading || Volatile.Read(ref _activeTaskReloads) != 0 || _reloadSemaphore.CurrentCount == 0 ||
        Volatile.Read(ref _activeFullReloads) != 0 ||
        AddTaskCommand.IsRunning || SaveTaskCommand.IsRunning || CreateListCommand.IsRunning || DeleteListCommand.IsRunning ||
        RenameSelectedListCommand.IsRunning || DeleteTaskCommand.IsRunning || ToggleTaskCommand.IsRunning || ToggleImportanceCommand.IsRunning || ToggleMyDayCommand.IsRunning;
    public bool HasSuggestions => Suggestions.Count > 0;
    public bool IsDetailVisible => SelectedTasks.Count > 0;
    public bool IsTaskListSurfaceVisible => Readiness.IsReady && (!IsCompactLayout || SelectedTasks.Count == 0);
    /// <summary>The drawer collapses to zero width when nothing is selected, in either layout.</summary>
    public bool IsDetailSurfaceVisible => SelectedTasks.Count > 0;
    public bool IsSingleTaskSelection => SelectedTasks.Count == 1;
    public bool IsMultipleTaskSelection => SelectedTasks.Count > 1;
    public int SelectedTaskCount => SelectedTasks.Count;
    public string SelectedTaskCountText => string.Format(Translator.ToDoPage_SelectedTaskCount, SelectedTaskCount);
    public bool CanEditSelectedTasks => SelectedTasks.Count > 1 && SelectedTasks.All(item => !item.IsReadOnly);
    public bool CanCreateTask => Readiness.IsReady && !IsEmptyAccountSelected &&
                                 (SelectedList is { IsReadOnly: false } ||
                                  (SelectedList is null && SelectedView is not (TaskViewKind.Completed or TaskViewKind.FlaggedMail) && GetWritableDestinationList() is not null));

    /// <summary>A new list needs an account that can hold it and a mode that is ready.</summary>
    public bool CanCreateList => Readiness.IsReady && Accounts.Count > 0;

    /// <summary>
    /// Blocked state while To Do cannot be used: no account, To Do turned off everywhere, a
    /// sign-in pending, or the first sync still running.
    /// </summary>
    public ModeReadinessViewModel Readiness { get; }
    public bool IsQuickAddVisible => SelectedList is not null || (!IsEmptyAccountSelected && SelectedView is not (TaskViewKind.Completed or TaskViewKind.FlaggedMail));

    /// <summary>An account was chosen that holds no task lists, so the surface shows that account's empty state.</summary>
    public bool IsEmptyAccountSelected => _emptyAccountId is not null && SelectedList is null;

    private string GetEmptyAccountName()
        => IsEmptyAccountSelected ? Accounts.FirstOrDefault(account => account.Id == _emptyAccountId)?.Name : null;
    public bool IsNamedListSelected => SelectedList is not null;

    public bool CanReorderTasks => SelectedSort == TaskSortKind.Manual && _taskMutationService is not null;
    public bool IsSmartViewSelected => SelectedList is null;
    public bool IsMyDaySelected => SelectedList is null && SelectedView == TaskViewKind.MyDay;
    public bool CanEditSelectedList => SelectedList is { IsReadOnly: false };
    public bool CanDeleteSelectedList => SelectedList is { CanDelete: true };

    /// <summary>An Exchange mailbox's default Tasks folder keeps the name the server gives it.</summary>
    public bool CanRenameSelectedList => SelectedList is { IsReadOnly: false, IsFixedProviderList: false };

    public bool CanEditSelectedTask => SelectedTask is { IsReadOnly: false };

    /// <summary>Exchange tasks have no checklist, so the steps section is not shown for them.</summary>
    public bool AreStepsAvailableForSelectedTask => SelectedTask?.Task?.SourceKind != TaskSourceKind.Exchange;
    public bool IsSelectedListReadOnly => SelectedList?.IsReadOnly ?? true;

    /// <summary>Raised after a reload rebuilds the selection so the list view can re-apply its own containers.</summary>
    public event EventHandler<IReadOnlyList<TaskItemViewModel>> TaskSelectionRestored;

    public void SetSelectedTasks(IEnumerable<TaskItemViewModel> tasks)
    {
        var selected = tasks?.Where(item => item is not null).Distinct().ToList() ?? [];
        _isUpdatingTaskSelection = true;
        try
        {
            SelectedTasks.Clear();
            foreach (var item in selected)
                SelectedTasks.Add(item);

            SelectedTask = selected.Count == 1 ? selected[0] : null;
        }
        finally
        {
            _isUpdatingTaskSelection = false;
        }

        NotifyTaskSelectionChanged();
    }

    private void NotifyTaskSelectionChanged()
    {
        OnPropertyChanged(nameof(IsDetailVisible));
        OnPropertyChanged(nameof(IsTaskListSurfaceVisible));
        OnPropertyChanged(nameof(IsDetailSurfaceVisible));
        OnPropertyChanged(nameof(IsSingleTaskSelection));
        OnPropertyChanged(nameof(IsMultipleTaskSelection));
        OnPropertyChanged(nameof(SelectedTaskCount));
        OnPropertyChanged(nameof(SelectedTaskCountText));
        OnPropertyChanged(nameof(CanEditSelectedTasks));
    }

    public string SelectedSurfaceTitle => SelectedList?.Title ?? GetEmptyAccountName() ?? SelectedView switch
    {
        TaskViewKind.MyDay => Translator.ToDoPage_MyDay,
        TaskViewKind.Important => Translator.ToDoPage_Important,
        TaskViewKind.Planned => Translator.ToDoPage_Planned,
        TaskViewKind.Completed => Translator.ToDoPage_Completed,
        TaskViewKind.FlaggedMail => Translator.ToDoPage_FlaggedMail,
        _ => Translator.ToDoPage_Tasks
    };

    /// <summary>
    /// Carries today's date on My Day, and always the count. The count lives here rather than
    /// under the command bar so filtering never costs the header a second row.
    /// </summary>
    public string SelectedSurfaceSubtitle
        => IsEmptyAccountSelected
            ? string.Empty
            : IsMyDaySelected
                ? $"{DateTime.Now.ToString(DateTimeDisplayFormatter.GetWeekdayMonthDayPattern(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture)} • {TaskCountText}"
                : IsFlaggedMailSelected
                    ? FlaggedMailCountText
                    : TaskCountText;

    public bool HasSurfaceSubtitle => !string.IsNullOrEmpty(SelectedSurfaceSubtitle);

    /// <summary>
    /// While filtered this reports what was kept, which is the question a narrowed list raises.
    /// Otherwise it reports what the surface holds.
    /// </summary>
    private string TaskCountText
    {
        get
        {
            if (IsFiltered)
                return string.Format(Translator.ToDoPage_ShowingCount, VisibleTaskCount, TotalTaskCount);

            var completed = _taskItems.Values.Count(item => item.IsCompleted);
            var open = _taskItems.Count - completed;
            var openText = string.Format(open == 1 ? Translator.ToDoPage_TaskCount_Singular : Translator.ToDoPage_TaskCount, open);

            return completed == 0
                ? openText
                : $"{openText} • {string.Format(Translator.ToDoPage_CompletedCount, completed)}";
        }
    }

    private int VisibleTaskCount => _taskGroups.Sum(group => group.Count);
    private int TotalTaskCount => _taskItems.Count;

    /// <summary>True when anything narrows the surface. Drives the Clear command and the count text.</summary>
    public bool IsFiltered
        => !string.IsNullOrWhiteSpace(FilterText) ||
           SelectedCompletionScope != TaskCompletionScope.Active ||
           IsImportantTasksFilterSelected;

    public string CompletionScopeDisplayText => SelectedCompletionScope switch
    {
        TaskCompletionScope.Completed => Translator.ToDoPage_Completed,
        TaskCompletionScope.All => Translator.ToDoPage_All,
        _ => Translator.ToDoPage_ScopeActive
    };

    public string ComposerPlaceholder
        => IsMyDaySelected ? Translator.ToDoPage_AddTaskToMyDayPlaceholder : Translator.ToDoPage_AddTaskPlaceholder;

    /// <summary>Expands the quick-add composer and asks the view to focus it. False when no task can be created here.</summary>
    public async Task<bool> OpenTaskComposerAsync()
    {
        if (!CanCreateTask || !IsQuickAddVisible)
            return false;

        await ExecuteUIThread(() =>
        {
            IsComposerExpanded = true;
            TaskComposerFocusRequested?.Invoke(this, TaskComposerFocusRequestedEventArgs.Default);
        });
        return true;
    }

    public override async Task KeyboardShortcutHook(KeyboardShortcutTriggerDetails args)
    {
        if (args.Handled || args.Mode != WinoApplicationMode.Tasks ||
            args.InputContext is not KeyboardShortcutInputContext.Tasks)
        {
            return;
        }

        if (args.Action == KeyboardShortcutAction.NewTask)
        {
            if (await OpenTaskComposerAsync())
                args.Handled = true;
            return;
        }

        if (args.Action == KeyboardShortcutAction.Delete && SelectedTask is { IsReadOnly: false } selectedTask)
        {
            await DeleteTaskAsync(selectedTask);
            args.Handled = true;
        }
    }

    public string SortDisplayText => SelectedSort switch
    {
        TaskSortKind.Importance => Translator.ToDoPage_SortImportance,
        TaskSortKind.MyDay => Translator.ToDoPage_SortMyDay,
        TaskSortKind.Alphabetical => Translator.ToDoPage_SortAlphabetically,
        TaskSortKind.CreationDate => Translator.ToDoPage_SortCreationDate,
        TaskSortKind.Manual => Translator.ToDoPage_SortManual,
        _ => Translator.ToDoPage_SortDueDate
    };

    public string EmptyStateTitle => IsEmptyAccountSelected
        ? Translator.ToDoPage_AccountNoListsTitle
        : SelectedList is not null
        ? Translator.ToDoPage_ListEmptyTitle
        : SelectedView switch
        {
            TaskViewKind.MyDay => Translator.ToDoPage_MyDayEmptyTitle,
            TaskViewKind.Important => Translator.ToDoPage_ImportantEmptyTitle,
            _ => Translator.ToDoPage_ListEmptyTitle
        };

    public string EmptyStateBody => IsEmptyAccountSelected
        ? Translator.ToDoPage_AccountNoListsBody
        : SelectedList is not null
        ? Translator.ToDoPage_ListEmptyBody
        : SelectedView switch
        {
            TaskViewKind.MyDay => Translator.ToDoPage_MyDayEmptyBody,
            TaskViewKind.Important => Translator.ToDoPage_ImportantEmptyBody,
            _ => Translator.ToDoPage_ListEmptyBody
        };

    public IShellMenuProvider ShellMenuProvider => this;
    public WinoApplicationMode Mode => WinoApplicationMode.Tasks;
    public ShellMenu ShellMenu { get; private set; }

    object IShellMenuProvider.SelectedMenuItem
    {
        get => _selectedMenuItem;
        set
        {
            if (ReferenceEquals(_selectedMenuItem, value))
                return;

            _selectedMenuItem = value;
            OnPropertyChanged(nameof(IShellMenuProvider.SelectedMenuItem));
            switch (value)
            {
                case TaskSmartViewMenuItem smartView:
                    SelectSurface(smartView.Parameter, null);
                    break;
                case AccountTaskListMenuItem list:
                    SelectSurface(TaskViewKind.All, list.Parameter);
                    break;
            }
        }
    }

    private readonly ISynchronizationManager _synchronizationManager;

    private readonly AccessibilityAnnouncements _accessibilityAnnouncements;

    public ToDoPageViewModel(
        IMessenger messenger,
        ISynchronizationManager synchronizationManager,
        ITaskQueryService taskService,
        IAccountService accountService,
        AccountGroupExpansionStore accountGroupExpansion,
        IWinoRequestDelegator requestDelegator,
        INavigationService navigationService,
        ICalendarService calendarService,
        IMailDialogService dialogService,
        IMailProviderRegistry providers,
        IPreferencesService preferencesService = null,
        ITaskCompletionSound taskCompletionSound = null,
        IAppModeReadinessService appModeReadinessService = null,
        IMailShellClient mailShell = null,
        Links.ConnectedItemsCoordinator connectedItems = null,
        FlaggedMail.FlaggedMailListViewModel flaggedMail = null,
        ITaskTransferService taskTransferService = null,
        ILocalAiService localAi = null,
        AccessibilityAnnouncements accessibilityAnnouncements = null) : base(messenger)
    {
        _localAi = localAi;
        _accessibilityAnnouncements = accessibilityAnnouncements;
        _connectedItems = connectedItems;
        _taskTransferService = taskTransferService;
        FlaggedMail = flaggedMail;
        if (flaggedMail is not null)
            flaggedMail.CountChanged += (_, _) => OnFlaggedMailCountChanged();
        _synchronizationManager = synchronizationManager;
        _taskService = taskService;
        _taskMutationService = taskService as ITaskService;
        _accountService = accountService;
        _accountGroupItems = new AccountGroupPaneItems(accountGroupExpansion, () => Dispatcher);
        _requestDelegator = requestDelegator;
        _navigationService = navigationService;
        _calendarService = calendarService;
        _dialogService = dialogService;
        _providers = providers;
        _preferencesService = preferencesService;
        _taskCompletionSound = taskCompletionSound;
        TaskGroups = new ReadOnlyObservableCollection<TaskGroup>(_taskGroups);
        Readiness = new ModeReadinessViewModel(
            WinoApplicationMode.Tasks,
            appModeReadinessService,
            navigationService,
            mailShell,
            ExecuteUIThread);
        Readiness.ReadinessChanged += ReadinessChanged;
        Accounts.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanCreateList));
            CreateListCommand.NotifyCanExecuteChanged();
        };
    }

    private void ReadinessChanged(object sender, EventArgs e)
    {
        if (_isPreparedForShellShutdown) return;
        _newListMenuItem.IsEnabled = Readiness.IsReady;
        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(CanCreateList));
        OnPropertyChanged(nameof(IsTaskListSurfaceVisible));
        AddTaskCommand.NotifyCanExecuteChanged();
        CreateListCommand.NotifyCanExecuteChanged();

        // Lists that arrived with the first sync, or the local list a newly enabled account
        // gets, only show after a full reload.
        if (Readiness.IsReady)
            _ = ReloadAsync();
    }

    protected override void OnDispatcherAssigned()
    {
        base.OnDispatcherAssigned();
        _isPreparedForShellShutdown = false;
        ShellMenu = new ShellMenu
        {
            Items = new MenuItemCollection(),
            FooterItems = new MenuItemCollection(),
            HandlesSelection = true
        };
        _newListMenuItem.NewGroupRequested = CreateGroupAsync;

        foreach (var item in GetShellMenuPrefix())
            ShellMenu.Items.Add(item);

        SyncShellMenuItems();
        OnPropertyChanged(nameof(IShellMenuProvider.ShellMenu));
    }

    protected override void RegisterRecipients()
    {
        base.RegisterRecipients();
        Messenger.Register<TaskSynchronizationCompleted>(this);
        Messenger.Register<TaskStateChanged>(this);
        Messenger.Register<BulkTaskChanged>(this);
        Messenger.Register<AccountUpdatedMessage>(this);
        Messenger.Register<AccountRemovedMessage>(this);
        Messenger.Register<AccountLayoutChanged>(this);
        Messenger.Register<PreferenceChangedMessage>(this);
        Messenger.Register<ItemLinksChanged>(this);
        FlaggedMail?.Attach();
        Messenger.Register<ToDoPageViewModel, UndoableMailActionPackChanged>(this, static (recipient, message) => recipient.ReceiveUndoPack(message));
    }

    protected override void UnregisterRecipients()
    {
        Messenger.Unregister<TaskSynchronizationCompleted>(this);
        Messenger.Unregister<TaskStateChanged>(this);
        Messenger.Unregister<BulkTaskChanged>(this);
        Messenger.Unregister<AccountUpdatedMessage>(this);
        Messenger.Unregister<AccountRemovedMessage>(this);
        Messenger.Unregister<AccountLayoutChanged>(this);
        Messenger.Unregister<PreferenceChangedMessage>(this);
        Messenger.Unregister<ItemLinksChanged>(this);
        FlaggedMail?.Detach();
        Messenger.Unregister<UndoableMailActionPackChanged>(this);
        base.UnregisterRecipients();
    }

    public void Receive(PreferenceChangedMessage message)
    {
        // Visibility and ordering read these preferences live; re-run them for the open list.
        if (message.PropertyName is nameof(IPreferencesService.CompletedTaskTreatment) or nameof(IPreferencesService.CompletedTaskHideDelay))
        {
            _ = ExecuteUIThread(ApplyFilterChange);
        }
    }

    public void Receive(TaskSynchronizationCompleted message)
        => _ = HandleTaskSynchronizationCompletedAsync(message);

    void IRecipient<TaskStateChanged>.Receive(TaskStateChanged message)
        => _ = ExecuteUIThread(() => ApplyTaskState(message));

    void IRecipient<BulkTaskChanged>.Receive(BulkTaskChanged message)
    {
        if (!_isPreparedForShellShutdown)
            _ = ReloadAsync();
    }

    void IRecipient<AccountUpdatedMessage>.Receive(AccountUpdatedMessage message)
        => _ = ExecuteUIThread(() => ApplyAccountUpdate(message.Account));

    void IRecipient<AccountRemovedMessage>.Receive(AccountRemovedMessage message)
        => _ = ExecuteUIThread(() => ApplyAccountRemoval(message.Account.Id));

    void IRecipient<AccountLayoutChanged>.Receive(AccountLayoutChanged message)
    {
        if (!_isPreparedForShellShutdown)
            _ = ReloadAsync();
    }

    private void ApplyTaskState(TaskStateChanged message)
    {
        if (message is null)
            return;

        if (message.Source == EntityUpdateSource.Server)
            message = WithoutPendingEntities(message);

        if (message is null)
            return;

        TrackPendingState(message);

        if (message.List is not null)
            ApplyTaskListState(message);

        if (message.Group is not null)
            ApplyTaskListGroupState(message);

        // Step messages carry their owner task as context. The change kind applies to the step,
        // not to that owner; treating a deleted step as a deleted task removes the whole row.
        if (message.Task is not null && message.Step is null)
            ApplyTaskItemState(message);

        if (message.Step is not null)
            ApplyTaskStepState(message);

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsTaskEmptyStateVisible));
        OnPropertyChanged(nameof(CanCreateTask));
        ApplyMenuCounts();
    }

    /// <summary>
    /// A synchronization can store a row while a request for it still waits in the queue. The
    /// request's optimistic state stays on screen until the request completes or reverts.
    /// </summary>
    private TaskStateChanged WithoutPendingEntities(TaskStateChanged message)
    {
        var taskIsPending = message.Task is not null &&
                   (_pendingTaskStates.ContainsKey(message.Task.Id) || _pendingDeletedTaskIds.ContainsKey(message.Task.Id));

        // The server may settle a pending request with a state of its own (a completed recurring
        // task moves to its next occurrence). Keep it and show it once the request is done.
        if (taskIsPending && message.Task is { } pendingTask && message.Step is null && message.Change == OptimisticEntityChange.Upsert)
            _deferredServerTaskStates[pendingTask.Id] = message with { List = null, Group = null };

        var task = taskIsPending ? null : message.Task;
        var list = message.List is not null &&
                   (_pendingListStates.ContainsKey(message.List.Id) || _pendingDeletedListIds.ContainsKey(message.List.Id))
            ? null
            : message.List;

        if (task is null && list is null && message.Group is null)
            return null;

        return message with { Task = task, List = list };
    }

    private void TrackPendingState(TaskStateChanged message)
    {
        if (message.Source == EntityUpdateSource.ClientReverted)
        {
            if (message.Task is not null)
            {
                ReportFailedNextOccurrence(message);
                TrackTransferRevert(message);
                _pendingTaskStates.Remove(message.Task.Id);
                _pendingDeletedTaskIds.Remove(message.Task.Id);
                _deferredServerTaskStates.Remove(message.Task.Id);
            }

            if (message.List is not null)
            {
                _pendingListStates.Remove(message.List.Id);

                // The failed delete took the list's tasks off the page; only a reload brings them back.
                if (_pendingDeletedListIds.Remove(message.List.Id) && !_isPreparedForShellShutdown)
                    _ = ReloadAsync();
            }

            return;
        }

        if (message.Source != EntityUpdateSource.ClientUpdated)
            return;

        if (message.Task is not null)
        {
            if (message.Change == OptimisticEntityChange.Delete)
            {
                _pendingTaskStates.Remove(message.Task.Id);
                _pendingDeletedTaskIds[message.Task.Id] = message.Task.MailAccountId;
            }
            else
            {
                _pendingDeletedTaskIds.Remove(message.Task.Id);
                _pendingTaskStates[message.Task.Id] = RequestEntityCloner.Task(message.Task);
            }
        }

        if (message.List is not null)
        {
            if (message.Change == OptimisticEntityChange.Delete)
            {
                _pendingListStates.Remove(message.List.Id);
                _pendingDeletedListIds[message.List.Id] = message.List.MailAccountId;
            }
            else
            {
                _pendingDeletedListIds.Remove(message.List.Id);
                _pendingListStates[message.List.Id] = RequestEntityCloner.TaskList(message.List);
            }
        }
    }

    private void ApplyTaskListGroupState(TaskStateChanged message)
    {
        var existing = TaskListGroups.FirstOrDefault(group => group.Id == message.Group.Id);
        if (message.Change == OptimisticEntityChange.Delete)
        {
            if (existing is not null)
                TaskListGroups.Remove(existing);
            _taskListGroupMenuItems.Remove(message.Group.Id);
            SyncShellMenuItems();
            return;
        }

        if (existing is null)
            TaskListGroups.Add(message.Group);
        else
        {
            var index = TaskListGroups.IndexOf(existing);
            TaskListGroups[index] = message.Group;
        }
        ReconcileTaskListGroups(TaskListGroups.ToList());
        SyncShellMenuItems();
    }

    private void ApplyTaskListState(TaskStateChanged message)
    {
        var existing = TaskLists.FirstOrDefault(item => item.Id == message.List.Id);

        if (message.Change == OptimisticEntityChange.Delete)
        {
            if (existing is not null)
                TaskLists.Remove(existing);

            // A list delete removes its tasks on the server without a delete message for each task.
            RemoveListTasks(message.List.Id);
            _listMenuItems.Remove(message.List.Id);
            CloseNoticesOfList(message.List.Id);

            // Staying on the same account keeps its lists open in the pane; My Day would collapse them.
            if (SelectedList?.Id == message.List.Id)
            {
                var sibling = TaskLists
                    .Where(list => list.MailAccountId == message.List.MailAccountId)
                    .OrderByDescending(list => list.IsDefault)
                    .ThenBy(list => list.SortOrder)
                    .FirstOrDefault();
                SelectSurface(sibling is null ? TaskViewKind.MyDay : TaskViewKind.All, sibling);
            }

            SyncShellMenuItems();
            return;
        }

        var desiredLists = TaskLists.Where(item => item.Id != message.List.Id).Append(message.List).ToList();
        ReconcileTaskLists(desiredLists);

        if (SelectedList?.Id == message.List.Id)
        {
            _suppressSurfaceReloadDepth++;
            try
            {
                SelectedList = message.List;
            }
            finally
            {
                _suppressSurfaceReloadDepth--;
            }

            foreach (var item in _taskItems.Values.Where(item => item.Task.TaskListId == message.List.Id))
                item.ListName = message.List.Title ?? string.Empty;
        }

        if (!TryApplyListMetadataOnly(message.List))
            SyncShellMenuItems();

        if (_listToOpenOnCreate == message.List.Id)
        {
            _listToOpenOnCreate = null;
            SelectSurface(TaskViewKind.All, message.List);
        }
    }

    private void RemoveListTasks(Guid listId)
    {
        foreach (var taskId in _menuCountTasks.Values.Where(task => task.TaskListId == listId).Select(task => task.Id).ToList())
            _menuCountTasks.Remove(taskId);

        var removed = _taskItems.Values.Where(item => item.Task.TaskListId == listId).ToList();
        foreach (var item in removed)
        {
            _taskItems.Remove(item.Id);
            _taskOrder.Remove(item.Id);
        }

        foreach (var suggestion in Suggestions.Where(item => item.Task.TaskListId == listId).ToList())
            Suggestions.Remove(suggestion);

        if (removed.Count == 0)
            return;

        if (SelectedTask is { } selected && removed.Contains(selected))
            SelectedTask = null;

        ReconcileTaskGroups();
    }

    /// <summary>
    /// A rename or a recolour leaves the list exactly where it was in the pane. Refreshing the
    /// existing menu item is enough, and it spares the NavigationView a reconcile pass that would
    /// otherwise rebuild containers and disturb the selection.
    /// </summary>
    private bool TryApplyListMetadataOnly(AccountTaskList list)
    {
        if (!_listMenuItems.TryGetValue(list.Id, out var item))
            return false;

        if (item.Parameter.GroupId != list.GroupId || item.Parameter.SortOrder != list.SortOrder)
            return false;

        var account = Accounts.FirstOrDefault(candidate => candidate.Id == list.MailAccountId);
        if (account is null)
            return false;

        var accountGroups = TaskListGroups.Where(group => group.MailAccountId == account.Id)
            .OrderBy(group => group.SortOrder)
            .ThenBy(group => group.Id)
            .ToList();

        item.Update(list, account.Name, accountGroups);
        return true;
    }

    private void ApplyTaskItemState(TaskStateChanged message)
    {
        if (message.Change == OptimisticEntityChange.Delete)
        {
            _menuCountTasks.Remove(message.Task.Id);
            _taskItems.Remove(message.Task.Id);
            _taskOrder.Remove(message.Task.Id);

            var suggestion = Suggestions.FirstOrDefault(item => item.Id == message.Task.Id);
            if (suggestion is not null)
                Suggestions.Remove(suggestion);
            if (SelectedTask?.Id == message.Task.Id)
                SelectedTask = null;

            ReconcileTaskGroups();
            return;
        }

        _menuCountTasks[message.Task.Id] = message.Task;

        var suggestionItem = Suggestions.FirstOrDefault(item => item.Id == message.Task.Id);
        if (suggestionItem is not null)
        {
            if (message.Task.IsCompleted || MyDayCalendar.IsToday(message.Task.MyDayDateUtc))
                Suggestions.Remove(suggestionItem);
            else
                suggestionItem.ApplySnapshot(message.Task);
        }

        if (!TaskMatchesCurrentSurface(message.Task))
        {
            _taskItems.Remove(message.Task.Id);
            _taskOrder.Remove(message.Task.Id);
            if (SelectedTask?.Id == message.Task.Id)
                SelectedTask = null;

            ReconcileTaskGroups();
            return;
        }

        if (!_taskItems.TryGetValue(message.Task.Id, out var existing))
        {
            existing = new TaskItemViewModel(message.Task, ResolveListName(message.Task));
            _taskItems.Add(message.Task.Id, existing);
            _taskOrder.Add(message.Task.Id);
        }
        else
        {
            existing.ApplySnapshot(message.Task);
            existing.ListName = ResolveListName(message.Task);
        }

        existing.ShowListName = SelectedList is null;
        if (SelectedTask?.Id == message.Task.Id)
            SelectedTask = existing;

        ReconcileTaskGroups();
    }

    private void ApplyTaskStepState(TaskStateChanged message)
    {
        var owner = _taskItems.GetValueOrDefault(message.Step.TaskId)
            ?? Suggestions.FirstOrDefault(item => item.Id == message.Step.TaskId);

        if (owner is null)
            return;

        // The owner keeps its task entity's step list in step with the rows: task snapshots taken later (due date,
        // title) include the steps, and a stale list would revert this step when that snapshot is saved.
        if (message.Change == OptimisticEntityChange.Delete)
            owner.RemoveStep(message.Step.Id);
        else
            owner.ApplyStepSnapshot(message.Step);
    }

    private void ApplyAccountUpdate(MailAccount account)
    {
        if (account is null)
            return;

        if (!account.IsTaskAccessEnabled)
        {
            ApplyAccountRemoval(account.Id);
            return;
        }

        ReconcileAccounts(Accounts.Where(item => item.Id != account.Id).Append(account).ToList());

        if (_accountGroupMenuItems.TryGetValue(account.Id, out var header))
            header.UpdateAccount(account);

        SyncShellMenuItems();
        ReconcileTaskGroups();
    }

    private void ApplyAccountRemoval(Guid accountId)
    {
        var account = Accounts.FirstOrDefault(item => item.Id == accountId);
        if (account is not null)
            Accounts.Remove(account);

        foreach (var list in TaskLists.Where(item => item.MailAccountId == accountId).ToList())
        {
            TaskLists.Remove(list);
            _listMenuItems.Remove(list.Id);
        }

        foreach (var group in TaskListGroups.Where(item => item.MailAccountId == accountId).ToList())
        {
            TaskListGroups.Remove(group);
            _taskListGroupMenuItems.Remove(group.Id);
        }

        _accountGroupMenuItems.Remove(accountId);
        foreach (var taskId in _menuCountTasks.Values.Where(task => task.MailAccountId == accountId).Select(task => task.Id).ToList())
            _menuCountTasks.Remove(taskId);

        foreach (var taskId in _taskItems.Values.Where(item => item.Task.MailAccountId == accountId).Select(item => item.Id).ToList())
        {
            _taskItems.Remove(taskId);
            _taskOrder.Remove(taskId);
        }

        if (SelectedList?.MailAccountId == accountId)
            SelectSurface(TaskViewKind.MyDay, null);

        if (_selectedAccountId == accountId)
            _selectedAccountId = Accounts.FirstOrDefault()?.Id;

        SyncShellMenuItems();
        ReconcileTaskGroups();
        ApplyMenuCounts();
    }

    private async Task HandleTaskSynchronizationCompletedAsync(TaskSynchronizationCompleted message)
    {
        await ExecuteUIThread(() =>
        {
            ClearPendingState(message.AccountId);
        }).ConfigureAwait(false);

        await CompleteTransferIfDoneAsync(message.AccountId).ConfigureAwait(false);
    }

    private void ClearPendingState(Guid accountId)
    {
        foreach (var taskId in _pendingTaskStates.Values
                     .Where(task => task.MailAccountId == accountId)
                     .Select(task => task.Id)
                     .Concat(_pendingDeletedTaskIds.Where(pair => pair.Value == accountId).Select(pair => pair.Key))
                     .Distinct()
                     .ToList())
        {
            _pendingTaskStates.Remove(taskId);
            _pendingDeletedTaskIds.Remove(taskId);

            if (_deferredServerTaskStates.Remove(taskId, out var deferred))
                ApplyTaskState(deferred);
        }

        foreach (var listId in _pendingListStates.Values
                     .Where(list => list.MailAccountId == accountId)
                     .Select(list => list.Id)
                     .Concat(_pendingDeletedListIds.Where(pair => pair.Value == accountId).Select(pair => pair.Key))
                     .Distinct()
                     .ToList())
        {
            _pendingListStates.Remove(listId);
            _pendingDeletedListIds.Remove(listId);
        }
    }

    public override void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        _isPreparedForShellShutdown = false;
        _applyStartViewOnReload = parameters is null && _preferencesService is not null;
        _ = ReloadAndOpenRequestedTaskAsync(parameters);
        _ = Readiness.ActivateAsync();
    }

    public async Task InitializeNavigationAsync(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        _isPreparedForShellShutdown = false;
        _applyStartViewOnReload = parameters is null && _preferencesService is not null;
        await Readiness.ActivateAsync();
        await ReloadAsync();
        await OpenRequestedTaskAsync(parameters);
    }

    public override void OnNavigatedFrom(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedFrom(mode, parameters);
        Readiness.Deactivate();
        _openAccountIdAtLeave = _selectedAccountId;

        // The selection is kept. The list view keeps its own selected containers across a mode
        // switch, so clearing only this side left the row highlighted with an empty drawer.
    }

    public void ActivateShellMenu(ShellModeActivationContext activationContext)
        => _navigationService.Navigate(WinoPage.ToDoPage, activationContext?.Parameter);

    public void SetPaneCompact(bool isCompact)
    {
        if (_isPaneCompact == isCompact)
            return;
        _isPaneCompact = isCompact;
        _ = ExecuteUIThread(SyncShellMenuItems);
    }

    public void SetCompactLayout(bool isCompact)
    {
        if (IsCompactLayout == isCompact)
            return;

        IsCompactLayout = isCompact;
        if (isCompact && SelectedTask is null)
            OnPropertyChanged(nameof(IsTaskListSurfaceVisible));
    }

    public async Task<IReadOnlyList<AccountTask>> SearchTasksAsync(string queryText, int limit, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(queryText) || limit <= 0)
            return [];

        var tasks = await _taskService.GetTasksAsync(search: queryText.Trim()).ConfigureAwait(false) ?? [];
        cancellationToken.ThrowIfCancellationRequested();
        return tasks.Take(limit).ToList();
    }

    public string GetTaskSearchSubtitle(AccountTask task)
    {
        if (task is null)
            return string.Empty;

        return string.Join(" • ", new[] { GetAccountName(task.MailAccountId), ResolveListName(task) }
            .Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    public async Task<TaskItemViewModel> LoadAndSelectTaskAsync(Guid taskId)
    {
        var task = await _taskService.GetTaskAsync(taskId).ConfigureAwait(false);
        if (task is null)
            return null;

        var list = await _taskService.GetTaskListAsync(task.TaskListId).ConfigureAwait(false);
        if (list is null)
            return null;

        await ExecuteUIThread(() =>
        {
            _suppressSurfaceReloadDepth++;
            try
            {
                FilterText = string.Empty;
                SelectedList = TaskLists.FirstOrDefault(candidate => candidate.Id == list.Id) ?? list;
                SelectedView = TaskViewKind.All;
                RestoreSurfaceViewState(SelectedView, SelectedList);

                // Land on the one scope that can actually show this task.
                SelectedCompletionScope = task.IsCompleted
                    ? TaskCompletionScope.Completed
                    : TaskCompletionScope.Active;
                IsImportantTasksFilterSelected = false;
            }
            finally
            {
                _suppressSurfaceReloadDepth--;
            }

            UpdateSelectedMenuItemReference();
        }).ConfigureAwait(false);

        await ReloadTasksAsync().ConfigureAwait(false);

        TaskItemViewModel selectedItem = null;
        await ExecuteUIThread(() =>
        {
            if (_taskItems.TryGetValue(task.Id, out var loadedItem))
            {
                SelectedTask = loadedItem;
                selectedItem = loadedItem;
            }
        }).ConfigureAwait(false);

        return selectedItem;
    }

    public Task OnMenuSelectionChangedAsync(IMenuItem menuItem)
    {
        if (menuItem is TaskSmartViewMenuItem smartView)
            SelectSurface(smartView.Parameter, null);
        else if (menuItem is AccountTaskListMenuItem list)
            SelectSurface(TaskViewKind.All, list.Parameter);

        return Task.CompletedTask;
    }

    public Task OnMenuItemInvokedAsync(IMenuItem menuItem)
    {
        switch (menuItem)
        {
            case NewTaskListMenuItem:
                return CreateListAsync();
            case AccountTaskListAccountMenuItem account:
                return ChangeSelectedAccountAsync(account.Parameter.Id);
            case TaskSmartViewMenuItem smartView:
                SelectSurface(smartView.Parameter, null);
                return Task.CompletedTask;
            case AccountTaskListMenuItem list:
                SelectSurface(TaskViewKind.All, list.Parameter);
                return Task.CompletedTask;
            default:
                return Task.CompletedTask;
        }
    }

    private async Task ChangeSelectedAccountAsync(Guid accountId, bool selectDefaultList = true)
    {
        if (_selectedAccountId == accountId || Accounts.All(account => account.Id != accountId))
            return;

        var loadVersion = Interlocked.Increment(ref _accountLoadVersion);
        var listsTask = _taskService.GetTaskListsAsync(accountId);
        var groupsTask = _taskService.GetTaskListGroupsAsync(accountId);
        await Task.WhenAll(listsTask, groupsTask).ConfigureAwait(false);
        var lists = listsTask.Result ?? [];
        var groups = groupsTask.Result ?? [];

        if (loadVersion != Volatile.Read(ref _accountLoadVersion))
            return;

        await ExecuteUIThread(() =>
        {
            if (loadVersion != Volatile.Read(ref _accountLoadVersion) ||
                Accounts.All(account => account.Id != accountId))
            {
                return;
            }

            var effectiveLists = lists
                .Where(list => !_pendingDeletedListIds.ContainsKey(list.Id) &&
                               !_pendingListStates.ContainsKey(list.Id))
                .Concat(_pendingListStates.Values.Where(list => list.MailAccountId == accountId))
                .ToList();

            ReconcileTaskLists(TaskLists
                .Where(list => list.MailAccountId != accountId)
                .Concat(effectiveLists)
                .ToList());
            ReconcileTaskListGroups(TaskListGroups
                .Where(group => group.MailAccountId != accountId)
                .Concat(groups)
                .ToList());

            _selectedAccountId = accountId;
            var defaultList = TaskLists
                .Where(list => list.MailAccountId == accountId)
                .OrderByDescending(list => list.IsDefault)
                .ThenBy(list => list.GroupId.HasValue)
                .ThenBy(list => list.SortOrder)
                .ThenBy(list => list.Id)
                .FirstOrDefault();

            SyncShellMenuItems();
            if (selectDefaultList && defaultList is null)
                SelectEmptyAccountSurface(accountId);
            else if (selectDefaultList)
                SelectSurface(TaskViewKind.All, defaultList);
            else
                UpdateSelectedMenuItemReference();
        }).ConfigureAwait(false);
    }

    public void ReleaseShellMenu() { }

    public void PrepareForShellShutdown()
    {
        if (_isPreparedForShellShutdown)
            return;
        _isPreparedForShellShutdown = true;
        _openAccountIdAtLeave = _selectedAccountId ?? _openAccountIdAtLeave;
        ShellMenu?.Items.Clear();
        ShellMenu?.FooterItems?.Clear();
        ShellMenu = null;
        TaskLists.Clear();
        _taskGroups.Clear();
        _taskItems.Clear();
        _taskOrder.Clear();
        _menuCountTasks.Clear();
        _pendingTaskStates.Clear();
        _deferredServerTaskStates.Clear();
        _pendingDeletedTaskIds.Clear();
        _pendingListStates.Clear();
        _pendingDeletedListIds.Clear();
        _accountGroupMenuItems.Clear();
        _accountGroupItems.Clear();
        foreach (var groupMenuItem in _taskListGroupMenuItems.Values)
            groupMenuItem.PropertyChanged -= TaskListGroupMenuItem_PropertyChanged;
        _taskListGroupMenuItems.Clear();
        _listMenuItems.Clear();
        Suggestions.Clear();
        Accounts.Clear();
        TaskListGroups.Clear();
        SetSelectedTasks([]);
        SelectedList = null;
        _selectedMenuItem = null;
        _selectedAccountId = null;
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        if (_isPreparedForShellShutdown) return;
        Interlocked.Increment(ref _activeFullReloads);
        try { await ReloadLoopAsync().ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref _activeFullReloads); }
    }

    private async Task ReloadLoopAsync()
    {
        if (_isPreparedForShellShutdown) return;
        Interlocked.Increment(ref _requestedFullReloadVersion);
        await _reloadSemaphore.WaitAsync().ConfigureAwait(false);
        try
        {
            while (!_isPreparedForShellShutdown &&
                   Volatile.Read(ref _completedFullReloadVersion) < Volatile.Read(ref _requestedFullReloadVersion))
            {
                var requestedVersion = Volatile.Read(ref _requestedFullReloadVersion);
                await ReloadCoreAsync().ConfigureAwait(false);
                Volatile.Write(ref _completedFullReloadVersion, requestedVersion);
            }
        }
        catch (Exception ex) when (IsDatabaseClosedFailure(ex))
        {
            // Shutdown closes the database while a reload can still be in flight. Stop quietly; the next
            // navigation requests a fresh reload because the completed version was not advanced.
            Serilog.Log.Debug(ex, "Task reload stopped because the database is closed.");
        }
        finally
        {
            _reloadSemaphore.Release();
        }
    }

    private bool IsDatabaseClosedFailure(Exception exception)
    {
        if (exception is SQLite.SQLiteException sqliteException &&
            sqliteException.Message.Contains("unopened database", StringComparison.OrdinalIgnoreCase))
            return true;

        if (exception is not (NullReferenceException or ObjectDisposedException or SQLite.SQLiteException))
            return false;

        // A closed native handle surfaces as a NullReferenceException inside the sqlite3 interop.
        return _isPreparedForShellShutdown ||
               (exception.StackTrace?.Contains("sqlite3_", StringComparison.Ordinal) ?? false);
    }

    private async Task ReloadCoreAsync()
    {
        if (_isPreparedForShellShutdown) return;
        await ExecuteUIThread(() => { if (!_isPreparedForShellShutdown) IsLoading = true; }).ConfigureAwait(false);
        try
        {
            var accounts = (await _accountService.GetAccountsAsync().ConfigureAwait(false))
                .Where(account => account.IsTaskAccessEnabled)
                .ToList();
            var lists = await _taskService.GetTaskListsAsync().ConfigureAwait(false);
            _preferencesService?.RemoveTaskSurfaceViewStatesExcept(lists.Select(list => list.Id).ToHashSet());
            var listGroups = await _taskService.GetTaskListGroupsAsync().ConfigureAwait(false) ?? [];
            var accountGroups = await _accountService.GetAccountGroupsAsync().ConfigureAwait(false);

            var declinedAccountIds = GetDeletedLocalListAccountIds();
            foreach (var account in accounts.Where(RequiresLocalFallbackList).Where(account => !declinedAccountIds.Contains(account.Id)))
            {
                if (_isPreparedForShellShutdown) return;
                if (lists.Any(list => list.MailAccountId == account.Id && list.SourceKind == TaskSourceKind.Local))
                    continue;

                var now = DateTime.UtcNow;
                var localList = new AccountTaskList
                {
                    Id = Guid.NewGuid(),
                    MailAccountId = account.Id,
                    SourceKind = TaskSourceKind.Local,
                    Title = string.IsNullOrWhiteSpace(account.Name) ? Translator.ToDoPage_Tasks : account.Name,
                    ColorHex = ColorPalette.GetDistinctColor(lists.Select(existing => existing.ColorHex)),
                    IsDefault = true,
                    CreatedAtUtc = now,
                    ModifiedAtUtc = now
                };

                lists.Add(localList);
                if (!await QueueMutationAsync(new TaskActionRequest(
                    account.Id,
                    TaskSynchronizerOperation.CreateList,
                    List: localList)).ConfigureAwait(false))
                {
                    lists.Remove(localList);
                }
            }

            var allTasks = await _taskService.GetTasksAsync().ConfigureAwait(false) ?? [];

            await ExecuteUIThread(() =>
            {
                if (_isPreparedForShellShutdown) return;
                var selectedListId = SelectedList?.Id;
                _accountGroups = accountGroups;
                ReconcileAccounts(accounts);
                ReconcileTaskListGroups(listGroups);
                ReconcileTaskLists(MergePendingLists(lists));

                if (_selectedAccountId is not { } selectedAccountId ||
                    Accounts.All(account => account.Id != selectedAccountId))
                {
                    _selectedAccountId = SelectedList is not null &&
                                         Accounts.Any(account => account.Id == SelectedList.MailAccountId)
                        ? SelectedList.MailAccountId
                        : Accounts.FirstOrDefault()?.Id;
                }

                _menuCountTasks.Clear();
                foreach (var task in MergePendingTasks(allTasks))
                    _menuCountTasks[task.Id] = task;

                _suppressSurfaceReloadDepth++;
                try
                {
                    if (_applyStartViewOnReload)
                    {
                        ApplyPreferredStartView();
                        _applyStartViewOnReload = false;
                    }
                    else
                    {
                        SelectedList = selectedListId is { } id
                            ? TaskLists.FirstOrDefault(list => list.Id == id)
                            : null;
                    }
                }
                finally
                {
                    _suppressSurfaceReloadDepth--;
                }

                OnPropertyChanged(nameof(CanCreateTask));
                OnPropertyChanged(nameof(IsQuickAddVisible));
                OnPropertyChanged(nameof(CanEditSelectedTask));
                AddTaskCommand.NotifyCanExecuteChanged();
                SyncShellMenuItems();
                ApplyMenuCounts();
            }).ConfigureAwait(false);
            if (!_isPreparedForShellShutdown) await ReloadTasksAsync().ConfigureAwait(false);
        }
        finally
        {
            if (!_isPreparedForShellShutdown)
                await ExecuteUIThread(() => { if (!_isPreparedForShellShutdown) IsLoading = false; }).ConfigureAwait(false);
        }
    }

    [RelayCommand]
    private async Task ReloadTasksAsync()
    {
        Interlocked.Increment(ref _activeTaskReloads);
        try { await ReloadTasksCoreAsync().ConfigureAwait(false); }
        finally { Interlocked.Decrement(ref _activeTaskReloads); }
    }

    private async Task ReloadTasksCoreAsync()
    {
        if (_isPreparedForShellShutdown) return;
        var reloadVersion = Interlocked.Increment(ref _taskReloadVersion);
        TaskReloadSnapshot snapshot = null;
        await ExecuteUIThread(() => { if (_isPreparedForShellShutdown) return; snapshot = new TaskReloadSnapshot(
            SelectedList?.Id,
            SelectedList is null ? SelectedView : TaskViewKind.All,
            SelectedSort,
            IsMyDaySelected,
            SelectedList is null,
            _pendingTaskStates.Values.Select(RequestEntityCloner.Task).ToList(),
            _pendingDeletedTaskIds.Keys.ToHashSet()); }).ConfigureAwait(false);
        if (snapshot is null || _isPreparedForShellShutdown) return;

        var tasks = await _taskService.GetTasksAsync(
            listId: snapshot.ListId,
            view: snapshot.View,
            sort: snapshot.Sort).ConfigureAwait(false) ?? [];

        var suggestions = snapshot.IsMyDaySelected
            ? await _taskService.GetMyDaySuggestionsAsync().ConfigureAwait(false) ?? []
            : [];

        await ExecuteUIThread(() =>
        {
            if (_isPreparedForShellShutdown || reloadVersion != Volatile.Read(ref _taskReloadVersion))
                return;

            var previousSelectionIds = SelectedTasks.Select(item => item.Id).ToList();
            var effectiveTasks = tasks
                .Where(task => !snapshot.PendingDeletedTaskIds.Contains(task.Id) &&
                               snapshot.PendingTasks.All(pending => pending.Id != task.Id))
                .Concat(snapshot.PendingTasks)
                .Where(task => !_pendingDeletedListIds.ContainsKey(task.TaskListId))
                .ToList();
            ReconcileLoadedTasks(effectiveTasks, snapshot.ShowListName);
            ReconcileSuggestions(suggestions);
            ReconcileTaskGroups();

            // Restore through the whole selection, not just the single task: the drawer and the
            // bulk surface both read SelectedTasks, and leaving that collection stale after a
            // reload showed a selected row with nothing in the drawer.
            var restoredSelection = previousSelectionIds
                .Select(id => _taskItems.TryGetValue(id, out var item) ? item : null)
                .Where(item => item is not null && TaskGroups.Any(group => group.Contains(item)))
                .ToList();

            SetSelectedTasks(restoredSelection);
            TaskSelectionRestored?.Invoke(this, restoredSelection);

            OnPropertyChanged(nameof(CanCreateTask));
            OnPropertyChanged(nameof(CanEditSelectedTask));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(IsTaskEmptyStateVisible));
            OnPropertyChanged(nameof(HasSuggestions));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateBody));
        }).ConfigureAwait(false);
    }

    [RelayCommand(CanExecute = nameof(CanCreateTask))]
    private async Task AddTaskAsync()
    {
        // Enter in the composer executes the command directly, without its CanExecute.
        if (!CanCreateTask)
            return;

        var destination = SelectedList ?? (_preferencesService is null
            ? GetWritableDestinationList()
            : await ResolveNewTaskDestinationAsync().ConfigureAwait(false));
        if (destination is null)
            return;

        var composerText = ComposerText;
        var title = string.IsNullOrWhiteSpace(composerText) ? Translator.ToDoPage_NewTask : composerText.Trim();
        var fields = await ReadAppliedQuickAddFieldsAsync(composerText, destination).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(fields?.Title))
            title = fields.Title;

        // A due date is not a My Day membership. Only the My Day surface itself pulls the
        // new task into today.
        var task = new AccountTask
        {
            MailAccountId = destination.MailAccountId,
            TaskListId = destination.Id,
            SourceKind = destination.SourceKind,
            Title = title,
            DueDate = ComposerDueDate ?? fields?.DueDate ?? (SelectedList is null && SelectedView == TaskViewKind.Planned ? DateTime.Now.Date : null),
            IsImportant = SelectedList is null && SelectedView == TaskViewKind.Important,
            MyDayDateUtc = IsMyDaySelected ? MyDayCalendar.Today() : null
        };

        if (fields?.IsImportant == true)
            TaskFields.SetPriority(task, TaskPriority.High);

        if (fields?.Recurrence is { } recurrence && task.DueDate is not null)
            task.Recurrence = recurrence;

        task.ReminderAtUtc = ComposerDueDate is null && fields?.DueTime is { } dueTime && task.DueDate is DateTime dueDate
            ? dueDate.Date.Add(dueTime.ToTimeSpan()).ToUniversalTime()
            : TaskFields.GetDefaultReminderUtc(
                task.DueDate,
                _preferencesService?.AreTaskRemindersEnabled == true,
                _preferencesService?.TaskReminderTiming ?? TaskReminderTiming.AtDueTime,
                DateTime.UtcNow);

        if (!await QueueMutationAsync(new TaskActionRequest(
            task.MailAccountId,
            TaskSynchronizerOperation.CreateTask,
            Task: task)).ConfigureAwait(false))
        {
            return;
        }

        if (_preferencesService is not null)
            _preferencesService.LastUsedTaskListId = destination.Id;

        _accessibilityAnnouncements?.Announce(Translator.AccessibilityMode_AnnounceTaskAdded);

        await ExecuteUIThread(() =>
        {
            QuickAddPills.Clear();
            ComposerText = string.Empty;
            ComposerDueDate = null;
        }).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ToggleTaskAsync(TaskItemViewModel item)
    {
        if (item is null || item.IsReadOnly)
            return;

        var isCompleted = !item.Task.IsCompleted;
        var plan = await TaskCompletionPlanner.BuildAsync(item.Task, isCompleted, _taskService, allowUndo: isCompleted).ConfigureAwait(false);
        TrackCompletionInView(item.Task.Id, isCompleted);
        TrackNextOccurrence(plan);

        if (!await QueueRequestsAsync(item.Task.MailAccountId, TaskCompletionPlanner.Requests(plan).ToArray<IRequestBase>()).ConfigureAwait(false))
        {
            return;
        }

        if (isCompleted && _preferencesService?.IsTaskCompletionSoundEnabled == true)
            _taskCompletionSound?.Play();

        if (isCompleted)
            _accessibilityAnnouncements?.Announce(Translator.AccessibilityMode_AnnounceTaskCompleted);
    }

    [RelayCommand]
    private async Task ToggleImportanceAsync(TaskItemViewModel item)
    {
        if (item is null || item.IsReadOnly)
            return;

        var original = RequestEntityCloner.Task(item.Task);
        var desired = RequestEntityCloner.Task(item.Task);
        desired.IsImportant = !desired.IsImportant;

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateTask,
            Task: desired,
            OriginalTask: original)).ConfigureAwait(false);
    }

    [RelayCommand]
    private Task AddToMyDayAsync(TaskItemViewModel item)
        => SetMyDayAsync(item, MyDayCalendar.Today());

    [RelayCommand]
    private Task RemoveFromMyDayAsync(TaskItemViewModel item)
        => SetMyDayAsync(item, null);

    [RelayCommand]
    private Task ToggleMyDayAsync(TaskItemViewModel item)
        => SetMyDayAsync(item, item?.IsInMyDay == true ? null : MyDayCalendar.Today());

    private async Task SetMyDayAsync(TaskItemViewModel item, DateTime? value)
    {
        if (item is null || item.IsReadOnly)
            return;

        var original = RequestEntityCloner.Task(item.Task);
        var desired = RequestEntityCloner.Task(item.Task);
        desired.MyDayDateUtc = value?.Date;

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateTask,
            Task: desired,
            OriginalTask: original)).ConfigureAwait(false);
    }

    [RelayCommand]
    private void OpenSuggestions() => IsSuggestionsOpen = true;

    [RelayCommand]
    private void CloseSuggestions() => IsSuggestionsOpen = false;

    [RelayCommand]
    private async Task AddSuggestionToMyDayAsync(TaskItemViewModel item)
    {
        if (item is null)
            return;

        await SetMyDayAsync(item, MyDayCalendar.Today()).ConfigureAwait(false);
    }

    /// <summary>
    /// Takes the sort as a string so the overflow menu can pass a literal CommandParameter.
    /// A typed enum parameter would arrive as a string from XAML and fail the cast.
    /// </summary>
    [RelayCommand]
    private void SetSort(string sort)
    {
        SelectedSort = ParseSortKey(sort);
        SaveSurfaceViewState();
    }

    public static TaskSortKind ParseSortKey(string sort)
        => sort switch
        {
            "importance" => TaskSortKind.Importance,
            "myday" => TaskSortKind.MyDay,
            "alphabetical" => TaskSortKind.Alphabetical,
            "created" => TaskSortKind.CreationDate,
            "manual" => TaskSortKind.Manual,
            _ => TaskSortKind.DueDate
        };

    /// <summary>
    /// Moves <paramref name="moved"/> next to <paramref name="target"/> in the manual order. All tasks share one
    /// order, so a list and a smart view that mixes lists show the same sequence. Every task is renumbered,
    /// including tasks this surface does not show, so positions stay unique.
    /// </summary>
    public async Task ReorderTasksAsync(IReadOnlyList<TaskItemViewModel> moved, TaskItemViewModel target, bool insertAfter)
    {
        if (!CanReorderTasks || _taskMutationService is null || moved is null || moved.Count == 0 || target is null || moved.Contains(target))
            return;

        // Smart views group tasks by account, so a drop next to another account's task could not move the row.
        if (moved.Any(item => item.Task.MailAccountId != target.Task.MailAccountId))
            return;

        var tasks = new Dictionary<Guid, AccountTask>(_menuCountTasks);
        foreach (var item in _taskItems.Values)
            tasks[item.Id] = item.Task;

        var movedIds = moved.Select(item => item.Id).ToHashSet();
        var sequence = tasks.Values
            .OrderBy(task => task.ManualOrder ?? int.MaxValue)
            .ThenBy(task => task.CreatedAtUtc)
            .ThenBy(task => task.Id)
            .ToList();
        var block = sequence.Where(task => movedIds.Contains(task.Id)).ToList();
        if (block.Count == 0)
            return;

        sequence.RemoveAll(task => movedIds.Contains(task.Id));
        var targetIndex = sequence.FindIndex(task => task.Id == target.Id);
        if (targetIndex < 0)
            return;

        sequence.InsertRange(insertAfter ? targetIndex + 1 : targetIndex, block);

        var changed = new Dictionary<Guid, int>();
        for (var index = 0; index < sequence.Count; index++)
        {
            if (sequence[index].ManualOrder != index)
                changed[sequence[index].Id] = index;
        }

        if (changed.Count == 0)
            return;

        foreach (var (taskId, order) in changed)
        {
            if (_taskItems.TryGetValue(taskId, out var item))
                item.SetManualOrder(order);
            if (_menuCountTasks.TryGetValue(taskId, out var stored))
                stored.ManualOrder = order;
        }

        ReconcileTaskGroups();
        await _taskMutationService.UpdateTaskManualOrderAsync(changed).ConfigureAwait(false);
    }

    /// <summary>Takes the scope as a string for the same reason <see cref="SetSort"/> does.</summary>
    [RelayCommand]
    private void SetCompletionScope(string scope)
    {
        _isCompletionScopeExplicit = true;
        var selectedScope = scope switch
        {
            "completed" => TaskCompletionScope.Completed,
            "all" => TaskCompletionScope.All,
            _ => TaskCompletionScope.Active
        };

        if (SelectedCompletionScope == selectedScope)
            ApplyFilterChange();
        else
            SelectedCompletionScope = selectedScope;

        SaveSurfaceViewState();
    }

    /// <summary>Returns the surface to what it shows unfiltered. Disabled while nothing narrows it.</summary>
    [RelayCommand(CanExecute = nameof(IsFiltered))]
    private void ClearFilters()
    {
        _suppressSurfaceReloadDepth++;
        try
        {
            FilterText = string.Empty;
            SelectedCompletionScope = TaskCompletionScope.Active;
            IsImportantTasksFilterSelected = false;
        }
        finally
        {
            _suppressSurfaceReloadDepth--;
        }

        SaveSurfaceViewState();
        ReconcileTaskGroups();
    }

    private void SaveSurfaceViewState()
    {
        if (_preferencesService is null || _emptyAccountId is not null)
            return;

        _preferencesService.SetTaskSurfaceViewState(
            SelectedView,
            SelectedList?.Id,
            new TaskSurfaceViewState(SelectedSort, SelectedCompletionScope));
    }

    /// <summary>
    /// The user's saved pick for the surface wins, then the sort the provider stores for the list, then the defaults.
    /// The provider's completed-task visibility is not used: it is stored as true for every list that never synced it.
    /// Call it with surface reloads suppressed.
    /// </summary>
    private void RestoreSurfaceViewState(TaskViewKind view, AccountTaskList list)
    {
        var saved = _preferencesService?.GetTaskSurfaceViewState(view, list?.Id);
        SelectedSort = saved?.Sort ?? list?.SortKind ?? TaskSortKind.DueDate;
        SelectedCompletionScope = saved?.Scope ?? TaskCompletionScope.Active;
        _isCompletionScopeExplicit = SelectedCompletionScope != TaskCompletionScope.Active;
    }

    /// <summary>Applies a relative due date from the detail drawer's preset flyout.</summary>
    [RelayCommand]
    private async Task SetDuePresetAsync(string preset)
    {
        if (SelectedTask is null || !CanEditSelectedTask)
            return;

        await SetTaskDueDateAsync(SelectedTask, DuePresetDate(preset)).ConfigureAwait(false);
    }

    public static DateTime? DuePresetDate(string preset)
    {
        var today = DateTime.Now.Date;
        return preset switch
        {
            "today" => today,
            "tomorrow" => today.AddDays(1),
            "nextweek" => today.AddDays(7),
            _ => null
        };
    }

    public async Task SetTaskDueDateAsync(TaskItemViewModel item, DateTime? dueDate)
    {
        if (item is null || item.IsReadOnly)
            return;

        var original = RequestEntityCloner.Task(item.Task);
        var desired = RequestEntityCloner.Task(item.Task);
        desired.DueDate = dueDate?.Date;

        if (SelectedTask?.Id == item.Id)
            SelectedTaskDueDate = dueDate is { } value ? new DateTimeOffset(value.Date) : null;

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateTask,
            Task: desired,
            OriginalTask: original)).ConfigureAwait(false);
    }

    public List<AccountTaskList> GetMoveDestinations(TaskItemViewModel task)
    {
        var destinations = new List<AccountTaskList>();
        if (task is null)
            return destinations;

        foreach (var list in TaskLists)
        {
            if (IsMoveDestination(task, list))
                destinations.Add(list);
        }

        return destinations;
    }

    private static bool IsMoveDestination(TaskItemViewModel item, AccountTaskList destination)
        => !destination.IsReadOnly &&
           destination.Id != item.Task.TaskListId &&
           destination.MailAccountId == item.Task.MailAccountId &&
           destination.SourceKind == item.Task.SourceKind;

    public async Task MoveTaskAsync(TaskItemViewModel item, AccountTaskList destination)
    {
        if (item is null || item.IsReadOnly || destination is null || !IsMoveDestination(item, destination))
            return;

        var original = RequestEntityCloner.Task(item.Task);
        var desired = RequestEntityCloner.Task(item.Task);
        desired.TaskListId = destination.Id;

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateTask,
            Task: desired,
            OriginalTask: original)
        {
            AllowUndo = true
        }).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task SaveTaskAsync(TaskItemViewModel item)
    {
        if (item is null || item.IsReadOnly)
            return;

        var desiredTask = RequestEntityCloner.Task(item.Task);
        var originalTask = item.CreateOriginalSnapshot();
        if (string.Equals(desiredTask.Title, originalTask.Title, StringComparison.Ordinal) &&
            string.Equals(desiredTask.Notes, originalTask.Notes, StringComparison.Ordinal) &&
            desiredTask.DueDate == originalTask.DueDate &&
            desiredTask.IsCompleted == originalTask.IsCompleted &&
            desiredTask.IsImportant == originalTask.IsImportant &&
            desiredTask.MyDayDateUtc == originalTask.MyDayDateUtc)
        {
            return;
        }

        await QueueMutationAsync(new TaskActionRequest(
            desiredTask.MailAccountId,
            TaskSynchronizerOperation.UpdateTask,
            Task: desiredTask,
            OriginalTask: originalTask)).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task DeleteTaskAsync(TaskItemViewModel item)
    {
        if (item is null || item.IsReadOnly)
            return;

        // No confirmation: the delete waits behind the Undo bar.
        if (await QueueMutationAsync(new TaskActionRequest(
            item.Task.MailAccountId,
            TaskSynchronizerOperation.DeleteTask,
            Task: item.Task,
            OriginalTask: item.Task)
        {
            AllowUndo = true
        }).ConfigureAwait(false))
        {
            _accessibilityAnnouncements?.Announce(Translator.AccessibilityMode_AnnounceTaskDeleted);
        }
    }

    [RelayCommand]
    private Task CompleteSelectedTasksAsync()
        => SetSelectedTasksCompletionAsync(true);

    [RelayCommand]
    private Task ReopenSelectedTasksAsync()
        => SetSelectedTasksCompletionAsync(false);

    private void TrackCompletionInView(Guid taskId, bool isCompleted)
    {
        if (isCompleted)
            _completedInViewTaskIds.Add(taskId);
        else
            _completedInViewTaskIds.Remove(taskId);
    }

    private async Task SetSelectedTasksCompletionAsync(bool isCompleted)
    {
        var requests = new List<TaskActionRequest>();
        foreach (var item in SelectedTasks.Where(item => !item.IsReadOnly && item.IsCompleted != isCompleted).ToList())
        {
            var plan = await TaskCompletionPlanner.BuildAsync(item.Task, isCompleted, _taskService, allowUndo: isCompleted).ConfigureAwait(false);
            TrackCompletionInView(item.Task.Id, isCompleted);
            TrackNextOccurrence(plan);
            requests.AddRange(TaskCompletionPlanner.Requests(plan));
        }

        await QueueMutationsAsync(requests).ConfigureAwait(false);

        if (isCompleted && requests.Count > 0 && _preferencesService?.IsTaskCompletionSoundEnabled == true)
            _taskCompletionSound?.Play();
    }

    [RelayCommand]
    private async Task MarkSelectedTasksImportantAsync()
    {
        var requests = SelectedTasks
            .Where(item => !item.IsReadOnly && !item.IsImportant)
            .Select(item =>
            {
                var original = RequestEntityCloner.Task(item.Task);
                var desired = RequestEntityCloner.Task(item.Task);
                desired.IsImportant = true;

                return new TaskActionRequest(
                    desired.MailAccountId,
                    TaskSynchronizerOperation.UpdateTask,
                    Task: desired,
                    OriginalTask: original);
            })
            .ToList();

        await QueueMutationsAsync(requests).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task DeleteSelectedTasksAsync()
    {
        var selected = SelectedTasks.Where(item => !item.IsReadOnly).ToList();
        if (selected.Count == 0)
            return;

        await QueueMutationsAsync(selected
            .Select(item => new TaskActionRequest(
                item.Task.MailAccountId,
                TaskSynchronizerOperation.DeleteTask,
                Task: item.Task,
                OriginalTask: item.Task)
            {
                AllowUndo = true
            })
            .ToList()).ConfigureAwait(false);

        _accessibilityAnnouncements?.Announce(Translator.AccessibilityMode_AnnounceTaskDeleted);
    }

    [RelayCommand]
    private void BackToTaskList()
        => ClearTaskSelection();

    [RelayCommand]
    private void CloseDetail()
        => ClearTaskSelection();

    /// <summary>Clears both sides of the selection. The list keeps its own containers, so it has to be told.</summary>
    private void ClearTaskSelection()
    {
        var empty = Array.Empty<TaskItemViewModel>();

        SetSelectedTasks(empty);
        TaskSelectionRestored?.Invoke(this, empty);
    }

    [RelayCommand]
    private Task AddStepAsync()
        => SelectedTask is null ? Task.CompletedTask : AddNamedStepAsync(SelectedTask, Translator.ToDoPage_NewStep);

    /// <summary>Creates a step with the title the user typed. A blank title creates nothing.</summary>
    public async Task AddNamedStepAsync(TaskItemViewModel selectedTask, string title)
    {
        var trimmedTitle = title?.Trim();
        if (selectedTask is null || selectedTask.IsReadOnly || string.IsNullOrEmpty(trimmedTitle) ||
            selectedTask.Task?.SourceKind == TaskSourceKind.Exchange)
            return;

        var step = new AccountTaskStep
        {
            TaskId = selectedTask.Id,
            MailAccountId = selectedTask.Task.MailAccountId,
            SourceKind = selectedTask.Task.SourceKind,
            Title = trimmedTitle,
            Order = selectedTask.Steps.Count
        };

        await QueueMutationAsync(new TaskActionRequest(
            step.MailAccountId,
            TaskSynchronizerOperation.CreateStep,
            Task: selectedTask.Task,
            Step: step)).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ToggleStepAsync(TaskStepViewModel step)
    {
        if (step is null || !CanEditSelectedTask)
            return;

        var selectedTask = SelectedTask;
        var original = RequestEntityCloner.TaskStep(step.Step);
        var desired = RequestEntityCloner.TaskStep(step.Step);
        desired.IsCompleted = !desired.IsCompleted;

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateStep,
            Task: selectedTask?.Task,
            Step: desired,
            OriginalStep: original)).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task SaveStepAsync(TaskStepViewModel step)
    {
        if (step is null || !CanEditSelectedTask)
            return;

        var desired = RequestEntityCloner.TaskStep(step.Step);
        var original = step.CreateOriginalSnapshot();
        if (string.Equals(desired.Title, original.Title, StringComparison.Ordinal) &&
            desired.IsCompleted == original.IsCompleted &&
            desired.Order == original.Order)
        {
            return;
        }

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateStep,
            Task: SelectedTask?.Task,
            Step: desired,
            OriginalStep: original)).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task DeleteStepAsync(TaskStepViewModel step)
    {
        if (step is null || !CanEditSelectedTask)
            return;

        if (_preferencesService?.IsTaskDeleteConfirmationEnabled == true &&
            !await _dialogService.ShowConfirmationDialogAsync(
                Translator.ToDoSettings_DeleteStep_Message,
                Translator.ToDoSettings_DeleteStep_Title,
                Translator.Buttons_Delete))
        {
            return;
        }

        await QueueMutationAsync(new TaskActionRequest(
            step.Step.MailAccountId,
            TaskSynchronizerOperation.DeleteStep,
            Task: SelectedTask?.Task,
            Step: step.Step,
            OriginalStep: step.Step)).ConfigureAwait(false);
    }

    [RelayCommand(CanExecute = nameof(CanCreateList))]
    private async Task CreateListAsync()
    {
        // The pane entry and the command both land here, so the guard covers every route.
        if (!await Readiness.EnsureReadyAsync())
            return;

        var account = Accounts.FirstOrDefault(account => account.Id == _selectedAccountId)
            ?? Accounts.FirstOrDefault(account => account.IsTaskAccessEnabled);
        if (account is null)
            return;
        await CreateListForAccountAsync(account, null).ConfigureAwait(false);
    }

    private async Task CreateListForAccountAsync(MailAccount account, Guid? groupId)
    {
        var prompt = Accounts.Count(candidate => candidate.IsTaskAccessEnabled) <= 1
            ? Translator.ToDoPage_ListNamePrompt
            : string.IsNullOrWhiteSpace(account.Name) || string.Equals(account.Name, account.DisplayAddress, StringComparison.OrdinalIgnoreCase)
                ? string.Format(Translator.ToDoPage_ListNamePromptForAddress, account.DisplayAddress)
                : string.Format(Translator.ToDoPage_ListNamePromptForAccount, account.Name, account.DisplayAddress);
        var title = await _dialogService.ShowTextInputDialogAsync(
            string.Empty,
            Translator.ToDoPage_NewList,
            prompt,
            Translator.Buttons_Create).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(title))
            return;

        var now = DateTime.UtcNow;
        var list = new AccountTaskList
        {
            Id = Guid.NewGuid(),
            MailAccountId = account.Id,
            SourceKind = ResolveTaskSource(account),
            Title = title.Trim(),
            ColorHex = ColorPalette.GetDistinctColor(TaskLists.Select(existing => existing.ColorHex)),
            GroupId = groupId,
            SortOrder = TaskLists.Count(existing => existing.MailAccountId == account.Id && existing.GroupId == groupId),
            CreatedAtUtc = now,
            ModifiedAtUtc = now
        };

        _listToOpenOnCreate = list.Id;
        await QueueMutationAsync(new TaskActionRequest(
            account.Id,
            TaskSynchronizerOperation.CreateList,
            List: list)).ConfigureAwait(false);
    }

    private async Task CreateGroupAsync()
    {
        if (!await Readiness.EnsureReadyAsync())
            return;

        var account = Accounts.FirstOrDefault(candidate => candidate.Id == _selectedAccountId)
            ?? (SelectedList is null
                ? Accounts.FirstOrDefault(candidate => candidate.IsTaskAccessEnabled)
                : Accounts.FirstOrDefault(candidate => candidate.Id == SelectedList.MailAccountId));
        if (account is null || _taskMutationService is null)
            return;

        var title = await _dialogService.ShowTextInputDialogAsync(
            string.Empty,
            Translator.ToDoPage_NewGroup,
            Translator.ToDoPage_GroupNamePrompt,
            Translator.Buttons_Create).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(title))
            return;

        var now = DateTime.UtcNow;
        var sourceKind = ResolveTaskSource(account) == TaskSourceKind.Outlook
            ? TaskSourceKind.Outlook
            : TaskSourceKind.Local;
        var group = new AccountTaskListGroup
        {
            Id = Guid.NewGuid(),
            MailAccountId = account.Id,
            SourceKind = sourceKind,
            Title = title.Trim(),
            SortOrder = TaskListGroups.Count(item => item.MailAccountId == account.Id),
            RemoteOrder = NextRemoteOrder(TaskListGroups.Where(item => item.MailAccountId == account.Id)
                .Select(item => item.RemoteOrder)).ToString("O"),
            PendingMutation = sourceKind == TaskSourceKind.Outlook ? TaskPendingMutation.Create : TaskPendingMutation.None,
            CreatedAtUtc = now,
            ModifiedAtUtc = now
        };
        await QueueMutationAsync(new TaskActionRequest(
            account.Id,
            TaskSynchronizerOperation.CreateGroup,
            Group: group)).ConfigureAwait(false);
    }

    private Task CreateListInGroupAsync(AccountTaskListGroupMenuItem group)
    {
        var account = Accounts.FirstOrDefault(candidate => candidate.Id == group.Parameter.MailAccountId);
        return account is null ? Task.CompletedTask : CreateListForAccountAsync(account, group.Parameter.Id);
    }

    private async Task RenameGroupAsync(AccountTaskListGroupMenuItem item)
    {
        if (_taskMutationService is null || !item.IsEditable)
            return;
        var title = await _dialogService.ShowTextInputDialogAsync(
            item.Title,
            Translator.ToDoPage_RenameGroup,
            Translator.ToDoPage_GroupNamePrompt,
            Translator.FolderOperation_Rename).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(title) || string.Equals(title.Trim(), item.Title, StringComparison.Ordinal))
            return;

        var original = RequestEntityCloner.TaskListGroup(item.Parameter);
        var desired = RequestEntityCloner.TaskListGroup(item.Parameter);
        desired.Title = title.Trim();
        desired.PendingMutation = desired.SourceKind == TaskSourceKind.Outlook ? TaskPendingMutation.Update : TaskPendingMutation.None;
        desired.ModifiedAtUtc = DateTime.UtcNow;
        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateGroup,
            Group: desired,
            OriginalGroup: original)).ConfigureAwait(false);
    }

    private async Task UngroupListsAsync(AccountTaskListGroupMenuItem item)
    {
        if (_taskMutationService is null || !item.IsEditable)
            return;

        var moved = TaskLists.Where(list => list.GroupId == item.Parameter.Id).ToList();
        var nextOrder = TaskLists.Count(list => list.MailAccountId == item.Parameter.MailAccountId && list.GroupId is null);
        foreach (var list in moved)
        {
            if (!await QueueListPlacementAsync(list, null, nextOrder++).ConfigureAwait(false))
                return;
        }
        await QueueMutationAsync(new TaskActionRequest(
            item.Parameter.MailAccountId,
            TaskSynchronizerOperation.DeleteGroup,
            Group: item.Parameter,
            OriginalGroup: item.Parameter)).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes an empty group. The flyout only offers this once the group holds no lists — a
    /// group that still has some is emptied with "ungroup lists" instead — and the emptiness is
    /// re-checked here against storage, not the menu, so a stale pane cannot delete lists.
    /// </summary>
    private async Task DeleteGroupAsync(AccountTaskListGroupMenuItem item)
    {
        if (_taskMutationService is null || !item.IsEditable)
            return;

        if (TaskLists.Any(list => list.GroupId == item.Parameter.Id))
            return;

        await QueueMutationAsync(new TaskActionRequest(
            item.Parameter.MailAccountId,
            TaskSynchronizerOperation.DeleteGroup,
            Group: item.Parameter,
            OriginalGroup: item.Parameter)).ConfigureAwait(false);
    }

    private async Task RenameListFromMenuAsync(AccountTaskListMenuItem item)
    {
        if (!item.CanRename)
            return;
        var title = await _dialogService.ShowTextInputDialogAsync(
            item.Title,
            Translator.ToDoPage_RenameList,
            Translator.ToDoPage_ListNamePrompt,
            Translator.FolderOperation_Rename).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(title))
            return;

        var original = RequestEntityCloner.TaskList(item.Parameter);
        var desired = RequestEntityCloner.TaskList(item.Parameter);
        desired.Title = title.Trim();
        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateList,
            List: desired,
            OriginalList: original)).ConfigureAwait(false);
    }

    private Task RemoveListFromGroupAsync(AccountTaskListMenuItem item)
        => MoveListAsync(item.Parameter, null, int.MaxValue);

    private Task MoveListToGroupAsync(AccountTaskListMenuItem item, Guid groupId)
        => item.CanMoveToGroup
            ? MoveListAsync(item.Parameter, groupId, int.MaxValue)
            : Task.CompletedTask;

    private async Task DeleteListFromMenuAsync(AccountTaskListMenuItem item)
    {
        if (!item.CanDelete)
            return;
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            Translator.ToDoPage_DeleteListConfirmBody,
            string.Format(Translator.ToDoPage_DeleteListConfirmTitle, item.Title),
            Translator.ToDoPage_DeleteList).ConfigureAwait(false);
        if (!confirmed)
            return;
        RememberDeletedLastLocalList(item.Parameter);
        await QueueMutationAsync(new TaskActionRequest(
            item.Parameter.MailAccountId,
            TaskSynchronizerOperation.DeleteList,
            List: item.Parameter,
            OriginalList: item.Parameter)).ConfigureAwait(false);
    }

    private async Task HandleShellDropAsync(IMenuItem source, IMenuItem target, bool insertAfter)
    {
        if (_taskMutationService is null)
            return;
        if (source is AccountTaskListGroupMenuItem sourceGroup && target is AccountTaskListGroupMenuItem targetGroup)
        {
            await ReorderGroupAsync(sourceGroup.Parameter, targetGroup.Parameter, insertAfter).ConfigureAwait(false);
            return;
        }
        if (source is not AccountTaskListMenuItem sourceList)
            return;

        if (target is AccountTaskListGroupMenuItem destinationGroup)
        {
            if (!sourceList.CanMoveToGroup)
                return;

            await MoveListAsync(sourceList.Parameter, destinationGroup.Parameter.Id, int.MaxValue).ConfigureAwait(false);
        }
        else if (target is AccountTaskListMenuItem destinationList)
        {
            if (!sourceList.CanMoveToGroup && destinationList.Parameter.GroupId is not null)
                return;

            var siblings = TaskLists.Where(list => list.MailAccountId == destinationList.Parameter.MailAccountId && list.GroupId == destinationList.Parameter.GroupId)
                .Where(list => list.Id != sourceList.Parameter.Id)
                .OrderBy(list => list.SortOrder).ThenBy(list => list.Title, StringComparer.OrdinalIgnoreCase).ToList();
            await MoveListAsync(sourceList.Parameter, destinationList.Parameter.GroupId,
                siblings.IndexOf(destinationList.Parameter) + (insertAfter ? 1 : 0)).ConfigureAwait(false);
        }
    }

    private async Task MoveListAsync(AccountTaskList list, Guid? destinationGroupId, int destinationIndex)
    {
        if (_taskMutationService is null || list.IsOutlookDefaultList && destinationGroupId is not null)
            return;
        var originalPlacements = TaskLists.ToDictionary(
            candidate => candidate.Id,
            candidate => (candidate.GroupId, candidate.SortOrder, candidate.RemoteOrder));
        var oldGroupId = list.GroupId;
        var destination = TaskLists.Where(candidate => candidate.MailAccountId == list.MailAccountId && candidate.GroupId == destinationGroupId && candidate.Id != list.Id)
            .OrderBy(candidate => candidate.SortOrder).ThenBy(candidate => candidate.Title, StringComparer.OrdinalIgnoreCase).ToList();
        destinationIndex = Math.Clamp(destinationIndex, 0, destination.Count);
        destination.Insert(destinationIndex, list);
        list.GroupId = destinationGroupId;

        for (var index = 0; index < destination.Count; index++)
            destination[index].SortOrder = index;
        if (oldGroupId != destinationGroupId)
        {
            var oldSiblings = TaskLists.Where(candidate => candidate.MailAccountId == list.MailAccountId && candidate.GroupId == oldGroupId && candidate.Id != list.Id)
                .OrderBy(candidate => candidate.SortOrder).ThenBy(candidate => candidate.Title, StringComparer.OrdinalIgnoreCase).ToList();
            for (var index = 0; index < oldSiblings.Count; index++)
                oldSiblings[index].SortOrder = index;
        }

        var movedIndex = destination.IndexOf(list);
        var midpoint = TryGetRemoteOrderBetween(
            movedIndex > 0 ? destination[movedIndex - 1].RemoteOrder : null,
            movedIndex + 1 < destination.Count ? destination[movedIndex + 1].RemoteOrder : null);
        if (midpoint.HasValue)
        {
            list.RemoteOrder = midpoint.Value.ToString("O");
        }
        else
        {
            var baseOrder = DateTimeOffset.UtcNow;
            for (var index = 0; index < destination.Count; index++)
                destination[index].RemoteOrder = baseOrder.AddSeconds(index).ToString("O");
        }

        // Reflect the hierarchy move before any provider request can yield. Both drag/drop and
        // the context command arrive here, so they share the same immediate presentation path.
        SyncShellMenuItems();

        var requests = new List<TaskActionRequest>();
        foreach (var affectedList in TaskLists.Where(candidate =>
                     !originalPlacements.TryGetValue(candidate.Id, out var original) ||
                     original.GroupId != candidate.GroupId ||
                     original.SortOrder != candidate.SortOrder ||
                     !string.Equals(original.RemoteOrder, candidate.RemoteOrder, StringComparison.Ordinal)))
        {
            var request = await CreateListPlacementRequestAsync(
                affectedList,
                affectedList.GroupId,
                affectedList.SortOrder).ConfigureAwait(false);
            if (request is not null)
                requests.Add(request);
        }

        if (requests.Count == 0 || await QueueRequestsAsync(list.MailAccountId, requests).ConfigureAwait(false))
            return;

        await ExecuteUIThread(() =>
        {
            foreach (var candidate in TaskLists)
            {
                if (!originalPlacements.TryGetValue(candidate.Id, out var original))
                    continue;

                candidate.GroupId = original.GroupId;
                candidate.SortOrder = original.SortOrder;
                candidate.RemoteOrder = original.RemoteOrder;
            }

            SyncShellMenuItems();
        }).ConfigureAwait(false);
    }

    private async Task<bool> QueueListPlacementAsync(AccountTaskList list, Guid? groupId, int sortOrder)
    {
        var request = await CreateListPlacementRequestAsync(list, groupId, sortOrder).ConfigureAwait(false);
        return request is null || await QueueMutationAsync(request).ConfigureAwait(false);
    }

    private async Task<TaskActionRequest> CreateListPlacementRequestAsync(AccountTaskList list, Guid? groupId, int sortOrder)
    {
        if (list.IsOutlookDefaultList && groupId is not null)
            return null;

        var original = await _taskMutationService.GetTaskListAsync(list.Id).ConfigureAwait(false)
            ?? RequestEntityCloner.TaskList(list);
        var desired = RequestEntityCloner.TaskList(list);
        desired.GroupId = groupId;
        desired.SortOrder = sortOrder;
        desired.RemoteOrder ??= DateTimeOffset.UtcNow.AddSeconds(sortOrder).ToString("O");
        desired.PendingMutation = desired.SourceKind == TaskSourceKind.Outlook ? TaskPendingMutation.Update : TaskPendingMutation.None;
        desired.ModifiedAtUtc = DateTime.UtcNow;
        return new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateListPlacement,
            List: desired,
            OriginalList: original);
    }

    private async Task ReorderGroupAsync(AccountTaskListGroup source, AccountTaskListGroup target, bool insertAfter)
    {
        var groups = TaskListGroups.Where(group => group.MailAccountId == source.MailAccountId)
            .OrderBy(group => group.SortOrder).ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase).ToList();
        var originalOrders = groups.ToDictionary(group => group.Id, group => (group.SortOrder, group.RemoteOrder));
        groups.Remove(source);
        groups.Insert(Math.Max(0, groups.IndexOf(target) + (insertAfter ? 1 : 0)), source);
        var sourceIndex = groups.IndexOf(source);
        var midpoint = TryGetRemoteOrderBetween(
            sourceIndex > 0 ? groups[sourceIndex - 1].RemoteOrder : null,
            sourceIndex + 1 < groups.Count ? groups[sourceIndex + 1].RemoteOrder : null);
        if (midpoint.HasValue)
        {
            source.RemoteOrder = midpoint.Value.ToString("O");
        }
        else
        {
            var baseOrder = DateTimeOffset.UtcNow;
            for (var index = 0; index < groups.Count; index++)
                groups[index].RemoteOrder = baseOrder.AddSeconds(index).ToString("O");
        }
        for (var index = 0; index < groups.Count; index++)
        {
            var original = await _taskMutationService.GetTaskListGroupsAsync(groups[index].MailAccountId).ConfigureAwait(false) ?? [];
            var originalGroup = RequestEntityCloner.TaskListGroup(
                original.FirstOrDefault(item => item.Id == groups[index].Id) ?? groups[index]);
            groups[index].SortOrder = index;
            var desired = RequestEntityCloner.TaskListGroup(groups[index]);
            desired.PendingMutation = desired.SourceKind == TaskSourceKind.Outlook ? TaskPendingMutation.Update : TaskPendingMutation.None;
            if (!await QueueMutationAsync(new TaskActionRequest(
                desired.MailAccountId,
                TaskSynchronizerOperation.UpdateGroup,
                Group: desired,
                OriginalGroup: originalGroup)).ConfigureAwait(false))
            {
                foreach (var group in groups)
                {
                    if (originalOrders.TryGetValue(group.Id, out var order))
                        (group.SortOrder, group.RemoteOrder) = order;
                }

                return;
            }
        }
        await ExecuteUIThread(() =>
        {
            ReconcileTaskListGroups(groups);
            SyncShellMenuItems();
        }).ConfigureAwait(false);
    }

    private static DateTimeOffset NextRemoteOrder(IEnumerable<string> values)
    {
        var latest = values.Select(ParseRemoteOrder).Where(value => value.HasValue)
            .Select(value => value.Value).DefaultIfEmpty(DateTimeOffset.UtcNow).Max();
        return latest.AddSeconds(1);
    }

    private static DateTimeOffset? TryGetRemoteOrderBetween(string previousValue, string nextValue)
    {
        var previous = ParseRemoteOrder(previousValue);
        var next = ParseRemoteOrder(nextValue);
        if (previous.HasValue && next.HasValue)
        {
            var previousTicks = previous.Value.UtcTicks;
            var nextTicks = next.Value.UtcTicks;
            return nextTicks - previousTicks > 1
                ? new DateTimeOffset(previousTicks + ((nextTicks - previousTicks) / 2), TimeSpan.Zero)
                : null;
        }
        if (previous.HasValue)
            return previous.Value.AddSeconds(1);
        if (next.HasValue)
            return next.Value.AddSeconds(-1);
        return DateTimeOffset.UtcNow;
    }

    private static DateTimeOffset? ParseRemoteOrder(string value)
        => DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUniversalTime() : null;

    [RelayCommand]
    private async Task DeleteListAsync()
    {
        if (!CanDeleteSelectedList)
            return;

        var list = SelectedList;

        // Deleting a list removes its tasks on every signed-in device and cannot be undone,
        // so it is confirmed rather than executed on a single click.
        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            Translator.ToDoPage_DeleteListConfirmBody,
            string.Format(Translator.ToDoPage_DeleteListConfirmTitle, list.Title),
            Translator.ToDoPage_DeleteList).ConfigureAwait(false);

        if (!confirmed)
            return;

        RememberDeletedLastLocalList(list);
        await QueueMutationAsync(new TaskActionRequest(
            list.MailAccountId,
            TaskSynchronizerOperation.DeleteList,
            List: list,
            OriginalList: list)).ConfigureAwait(false);
    }

    /// <summary>
    /// Renames the selected list through the same dialog the shell menu uses, so there is one
    /// rename experience wherever a list is renamed from.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRenameSelectedList))]
    private async Task RenameSelectedListAsync()
    {
        if (SelectedList is null || !CanRenameSelectedList)
            return;

        var title = await _dialogService.ShowTextInputDialogAsync(
            SelectedList.Title,
            Translator.ToDoPage_RenameList,
            Translator.ToDoPage_ListNamePrompt,
            Translator.FolderOperation_Rename).ConfigureAwait(false);

        await RenameListAsync(title).ConfigureAwait(false);
    }

    /// <summary>Commits a new list title. Ignores an unchanged or empty name.</summary>
    [RelayCommand]
    private async Task RenameListAsync(string title)
    {
        if (SelectedList is null || !CanRenameSelectedList)
            return;

        var trimmed = title?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed == SelectedList.Title)
            return;

        var original = RequestEntityCloner.TaskList(SelectedList);
        var desired = RequestEntityCloner.TaskList(SelectedList);
        desired.Title = trimmed;

        await QueueMutationAsync(new TaskActionRequest(
            desired.MailAccountId,
            TaskSynchronizerOperation.UpdateList,
            List: desired,
            OriginalList: original)).ConfigureAwait(false);
    }

    /// <summary>
    /// Placeholder command. The menu entry exists so the capability is discoverable and
    /// accessible, but there is no print pipeline behind it yet.
    /// </summary>
    [RelayCommand]
    private void PrintList()
        => _dialogService.InfoBarMessage(Translator.ToDoPage_PrintList, Translator.ToDoPage_NotAvailableYet, InfoBarMessageType.Information);

    /// <summary>Placeholder command. See <see cref="PrintList"/>.</summary>
    [RelayCommand]
    private void EmailList()
        => _dialogService.InfoBarMessage(Translator.ToDoPage_EmailList, Translator.ToDoPage_NotAvailableYet, InfoBarMessageType.Information);

    [RelayCommand]
    private Task Synchronize() => RequestTaskSynchronizationAsync(Accounts.Where(CanSynchronizeTasks).ToList());

    private async Task SynchronizeAccountAsync(Guid accountId)
    {
        var account = Accounts.FirstOrDefault(candidate => candidate.Id == accountId);
        if (account is null || !CanSynchronizeTasks(account))
            return;

        await RequestTaskSynchronizationAsync([account]);
        RefreshShellSynchronizationState();
    }

    private Task RequestTaskSynchronizationAsync(List<MailAccount> accounts)
    {
        foreach (var account in accounts)
        {
            Messenger.Send(new Wino.Core.Domain.Messaging.Server.NewTaskSynchronizationRequested(new TaskSynchronizationOptions
            {
                AccountId = account.Id,
                Type = TaskSynchronizationType.Delta,
                IsUserInitiated = true
            }));
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private async Task CreateCalendarEventAsync()
    {
        var item = SelectedTask;
        if (item is null)
            return;
        if (_connectedItems is not null)
        {
            await _connectedItems.ScheduleTimeForTaskAsync(item.Task).ConfigureAwait(false);
            return;
        }
        var calendars = await _calendarService.GetAccountCalendarsAsync(item.Task.MailAccountId).ConfigureAwait(false);
        var calendar = calendars.FirstOrDefault(entry => !entry.IsReadOnly);
        if (calendar is null)
            return;
        var title = item.Title ?? string.Empty;
        var notes = string.IsNullOrWhiteSpace(item.Notes) ? string.Empty : $"<p>{WebUtility.HtmlEncode(item.Notes).Replace("\r\n", "<br/>").Replace("\n", "<br/>")}</p>";
        var args = new CalendarEventComposeNavigationArgs
        {
            SelectedCalendarId = calendar.Id,
            Title = title,
            NotesHtml = notes,
            IsAllDay = item.DueDate.HasValue,
            StartDate = item.DueDate ?? DateTime.Now,
            EndDate = item.DueDate?.AddDays(1) ?? DateTime.Now.AddHours(1)
        };
        await ExecuteUIThread(() =>
            _navigationService.ChangeApplicationMode(WinoApplicationMode.Calendar, new ShellModeActivationContext { Parameter = args }))
            .ConfigureAwait(false);
    }

    private async Task RefreshCalendarEventAvailabilityAsync(TaskItemViewModel item)
    {
        if (item is null)
        {
            await ExecuteUIThread(() => CanCreateCalendarEvent = false).ConfigureAwait(false);
            return;
        }

        var calendars = await _calendarService.GetAccountCalendarsAsync(item.Task.MailAccountId).ConfigureAwait(false);
        var canCreate = calendars.Any(calendar => !calendar.IsReadOnly);
        await ExecuteUIThread(() =>
        {
            if (SelectedTask?.Id == item.Id)
                CanCreateCalendarEvent = canCreate;
        }).ConfigureAwait(false);
    }

    /// <summary>Queues the request; false when the app lock refused it, after telling the user.</summary>
    private Task<bool> QueueMutationAsync(TaskActionRequest request)
        => QueueRequestsAsync(request.MailAccountId, (IRequestBase[])[request]);

    private async Task QueueMutationsAsync(IReadOnlyList<TaskActionRequest> requests)
    {
        foreach (var accountRequests in requests.GroupBy(request => request.MailAccountId))
        {
            if (!await QueueRequestsAsync(accountRequests.Key, accountRequests.Cast<IRequestBase>().ToArray()).ConfigureAwait(false))
                return;
        }
    }

    private async Task<bool> QueueRequestsAsync(Guid accountId, IReadOnlyList<IRequestBase> requests)
    {
        try
        {
            await _requestDelegator.ExecuteAsync(accountId, requests).ConfigureAwait(false);
            return true;
        }
        catch (AppLockedException ex)
        {
            _dialogService.InfoBarMessage(Translator.AppLock_LockedTitle, ex.Message, InfoBarMessageType.Warning);
            return false;
        }
    }

    private TaskSourceKind ResolveTaskSource(MailAccount account)
        => account.TaskIntegrationSource switch
        {
            AccountIntegrationSource.Provider when account.IsTaskAccessGranted
                => _providers.GetTraits(account.ProviderType).ProviderTaskSource ?? TaskSourceKind.Local,
            AccountIntegrationSource.Dav when account.IsTaskAccessGranted => TaskSourceKind.CalDav,
            _ => TaskSourceKind.Local
        };

    private AccountTaskList GetWritableDestinationList()
        => TaskLists
            .Where(list => !list.IsReadOnly)
            .OrderByDescending(list => list.IsDefault)
            .ThenBy(list => list.MailAccountId)
            .ThenBy(list => list.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(list => list.Id)
            .FirstOrDefault();

    private async Task<AccountTaskList> ResolveNewTaskDestinationAsync()
    {
        var writableLists = TaskLists.Where(list => !list.IsReadOnly).ToList();
        var preferredId = _preferencesService.TaskCreationBehavior switch
        {
            NewItemDestinationBehavior.Specific => _preferencesService.SpecificTaskListId,
            NewItemDestinationBehavior.LastUsed => _preferencesService.LastUsedTaskListId,
            _ => null
        };
        var preferred = preferredId.HasValue
            ? writableLists.FirstOrDefault(list => list.Id == preferredId.Value)
            : null;

        if (_preferencesService.TaskCreationBehavior == NewItemDestinationBehavior.Specific && preferred is null)
        {
            _preferencesService.TaskCreationBehavior = NewItemDestinationBehavior.AskEachTime;
            _preferencesService.SpecificTaskListId = null;
        }

        // With one list there is nothing to ask.
        if (writableLists.Count == 1)
            return writableLists[0];

        if (_preferencesService.TaskCreationBehavior == NewItemDestinationBehavior.AskEachTime)
            return await _dialogService.ShowTaskListPickerDialogAsync(writableLists, Accounts.ToList());

        return preferred ?? GetWritableDestinationList();
    }

    private void ApplyPreferredStartView()
    {
        _isCompletionScopeExplicit = false;
        _completedInViewTaskIds.Clear();
        ClearEmptyAccountSurface();
        SelectedList = null;
        switch (_preferencesService?.ToDoStartView ?? ToDoStartView.MyDay)
        {
            case ToDoStartView.Planned:
                SelectedView = TaskViewKind.Planned;
                break;
            case ToDoStartView.AllTasks:
                SelectedView = TaskViewKind.All;
                break;
            case ToDoStartView.SpecificList:
                SelectedList = TaskLists.FirstOrDefault(list => list.Id == _preferencesService.ToDoStartTaskListId);
                if (SelectedList is null)
                {
                    _preferencesService.ToDoStartView = ToDoStartView.MyDay;
                    _preferencesService.ToDoStartTaskListId = null;
                    SelectedView = TaskViewKind.MyDay;
                }
                else
                {
                    _selectedAccountId = SelectedList.MailAccountId;
                    SelectedView = TaskViewKind.All;
                }
                break;
            default:
                SelectedView = TaskViewKind.MyDay;
                break;
        }

        RestoreSurfaceViewState(SelectedView, SelectedList);

        if (SelectedList is null)
        {
            _selectedAccountId = _openAccountIdAtLeave is { } openAccountId && Accounts.Any(account => account.Id == openAccountId)
                ? openAccountId
                : null;
        }
    }

    /// <summary>
    /// The reload creates a list for an account that has no list on this device, so a new account starts with
    /// one. When the user deletes that account's last such list, the account is remembered and gets no
    /// replacement; a list the user creates later is unaffected.
    /// </summary>
    private void RememberDeletedLastLocalList(AccountTaskList list)
    {
        if (_preferencesService is null || list.SourceKind != TaskSourceKind.Local ||
            TaskLists.Any(other => other.Id != list.Id && other.MailAccountId == list.MailAccountId && other.SourceKind == TaskSourceKind.Local))
        {
            return;
        }

        var accountIds = GetDeletedLocalListAccountIds();
        if (accountIds.Add(list.MailAccountId))
            _preferencesService.DeletedLocalTaskListAccountIds = string.Join(',', accountIds);
    }

    private HashSet<Guid> GetDeletedLocalListAccountIds()
        => (_preferencesService?.DeletedLocalTaskListAccountIds ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToHashSet();

    private static bool RequiresLocalFallbackList(MailAccount account)
        => account.IsTaskAccessEnabled &&
           (account.TaskIntegrationSource == AccountIntegrationSource.Local ||
           !account.IsTaskAccessGranted ||
           account.IsTaskReauthorizationRequired);

    private string ResolveListName(AccountTask task)
        => TaskLists.FirstOrDefault(list => list.Id == task.TaskListId)?.Title ?? string.Empty;

    public async Task SelectPresentationSurfaceAsync(TaskViewKind view, AccountTaskList list)
    {
        SelectSurface(view, list, false);
        await ReloadTasksAsync();
    }

    private void SelectSurface(TaskViewKind view, AccountTaskList list, bool reload = true)
    {
        var leftEmptyAccount = ClearEmptyAccountSurface();

        if (list is null && _selectedAccountId is not null)
        {
            _selectedAccountId = null;
            SyncShellMenuItems();
        }

        if (SelectedList?.Id == list?.Id && (list is not null || SelectedView == view))
        {
            if (leftEmptyAccount)
            {
                UpdateSelectedMenuItemReference();
                if (reload) _ = ReloadTasksAsync();
            }

            return;
        }

        _completedInViewTaskIds.Clear();
        _suppressSurfaceReloadDepth++;
        _isCompletionScopeExplicit = false;
        try
        {
            SelectedList = list;
            SelectedView = list is null ? view : TaskViewKind.All;
            RestoreSurfaceViewState(SelectedView, list);
            if (list is not null)
                IsImportantTasksFilterSelected = false;
        }
        finally
        {
            _suppressSurfaceReloadDepth--;
        }

        UpdateSelectedMenuItemReference();
        if (reload) _ = ReloadTasksAsync();
    }

    private void SelectEmptyAccountSurface(Guid accountId)
    {
        _suppressSurfaceReloadDepth++;
        try
        {
            SelectedList = null;
            SelectedView = TaskViewKind.All;
        }
        finally
        {
            _suppressSurfaceReloadDepth--;
        }

        _emptyAccountId = accountId;
        _selectedAccountId = accountId;
        _isCompletionScopeExplicit = false;
        _completedInViewTaskIds.Clear();
        NotifyEmptyAccountSurfaceChanged();
        SyncShellMenuItems();
        _ = ReloadTasksAsync();
    }

    private bool ClearEmptyAccountSurface()
    {
        if (_emptyAccountId is null)
            return false;

        _emptyAccountId = null;
        NotifyEmptyAccountSurfaceChanged();
        return true;
    }

    private void NotifyEmptyAccountSurfaceChanged()
    {
        OnPropertyChanged(nameof(IsEmptyAccountSelected));
        OnPropertyChanged(nameof(SelectedSurfaceTitle));
        OnPropertyChanged(nameof(SelectedSurfaceSubtitle));
        OnPropertyChanged(nameof(HasSurfaceSubtitle));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateBody));
        OnPropertyChanged(nameof(CanCreateTask));
        OnPropertyChanged(nameof(IsQuickAddVisible));
    }

    private void ReconcileLoadedTasks(IReadOnlyList<AccountTask> tasks, bool showListName)
    {
        var desiredIds = new HashSet<Guid>();
        _taskOrder.Clear();

        foreach (var task in tasks.Where(TaskMatchesCurrentSurface))
        {
            desiredIds.Add(task.Id);
            _taskOrder.Add(task.Id);

            if (!_taskItems.TryGetValue(task.Id, out var item))
            {
                item = new TaskItemViewModel(task, ResolveListName(task));
                _taskItems.Add(task.Id, item);
            }
            else
            {
                item.ApplySnapshot(task);
                item.ListName = ResolveListName(task);
            }

            item.ShowListName = showListName;
        }

        foreach (var taskId in _taskItems.Keys.Where(taskId => !desiredIds.Contains(taskId)).ToList())
            _taskItems.Remove(taskId);
    }

    private void ReconcileSuggestions(IReadOnlyList<AccountTask> suggestions)
    {
        for (var targetIndex = 0; targetIndex < suggestions.Count; targetIndex++)
        {
            var task = suggestions[targetIndex];
            var currentIndex = Suggestions.IndexOf(Suggestions.FirstOrDefault(item => item.Id == task.Id));
            if (currentIndex < 0)
            {
                Suggestions.Insert(targetIndex, new TaskItemViewModel(task, ResolveListName(task)) { ShowListName = true });
                continue;
            }

            if (currentIndex != targetIndex)
                Suggestions.Move(currentIndex, targetIndex);

            Suggestions[targetIndex].ApplySnapshot(task);
            Suggestions[targetIndex].ListName = ResolveListName(task);
            Suggestions[targetIndex].ShowListName = true;
        }

        while (Suggestions.Count > suggestions.Count)
            Suggestions.RemoveAt(Suggestions.Count - 1);
    }

    private bool TaskMatchesCurrentSurface(AccountTask task)
    {
        if (task is null || IsEmptyAccountSelected || _pendingDeletedListIds.ContainsKey(task.TaskListId))
            return false;

        if (SelectedList is not null)
            return task.TaskListId == SelectedList.Id;

        if (_preferencesService is null && task.IsCompleted)
            return false;

        return SelectedView switch
        {
            TaskViewKind.MyDay => MyDayCalendar.IsToday(task.MyDayDateUtc),
            TaskViewKind.Planned => task.DueDate.HasValue,
            TaskViewKind.Important => task.IsImportant,
            TaskViewKind.All => true,
            TaskViewKind.FlaggedMail => false,
            _ => false
        };
    }

    private bool MatchesFilter(AccountTask task)
    {
        if (string.IsNullOrWhiteSpace(FilterText))
            return true;

        var query = FilterText.Trim();
        return task.Title?.Contains(query, StringComparison.OrdinalIgnoreCase) == true ||
               task.Notes?.Contains(query, StringComparison.OrdinalIgnoreCase) == true;
    }

    private void ReconcileTaskGroups()
    {
        var visible = OrderVisibleTasks(_taskItems.Values.Where(IsTaskVisible)).ToList();
        var desiredGroups = SelectedList is not null
            ? visible.Count == 0
                ? []
                : new List<DesiredTaskGroup> { new(string.Empty, null, false, visible) }
            : visible
                .GroupBy(item => item.Task.MailAccountId)
                .OrderBy(group => GetAccountOrder(group.Key))
                .ThenBy(group => GetAccountName(group.Key), StringComparer.OrdinalIgnoreCase)
                .Select(group => new DesiredTaskGroup(
                    GetAccountName(group.Key),
                    group.Key,
                    true,
                    group.ToList()))
                .ToList();

        for (var targetIndex = 0; targetIndex < desiredGroups.Count; targetIndex++)
        {
            var desired = desiredGroups[targetIndex];
            var group = _taskGroups.FirstOrDefault(item => item.AccountId == desired.AccountId && item.ShowHeader == desired.ShowHeader);
            if (group is null)
            {
                group = new TaskGroup(desired.Key, desired.AccountId, desired.ShowHeader);
                _taskGroups.Insert(targetIndex, group);
            }
            else
            {
                group.UpdateHeader(desired.Key);
                var currentIndex = _taskGroups.IndexOf(group);
                if (currentIndex != targetIndex)
                    _taskGroups.Move(currentIndex, targetIndex);
            }

            ReconcileTaskGroupItems(group, desired.Items);
        }

        while (_taskGroups.Count > desiredGroups.Count)
            _taskGroups.RemoveAt(_taskGroups.Count - 1);

        if (SelectedTasks.Any(item => !_taskGroups.Any(group => group.Contains(item))))
            SetSelectedTasks(SelectedTasks.Where(item => _taskGroups.Any(group => group.Contains(item))).ToList());

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsTaskEmptyStateVisible));

        // The subtitle reports the counts, so it is only correct once the groups are.
        OnPropertyChanged(nameof(SelectedSurfaceSubtitle));
        OnPropertyChanged(nameof(HasSurfaceSubtitle));
    }

    private bool IsTaskVisible(TaskItemViewModel item)
    {
        if (!MatchesFilter(item.Task))
            return false;

        if (IsImportantTasksFilterSelected && !item.IsImportant)
            return false;

        if (_preferencesService is null)
        {
            return SelectedCompletionScope switch
            {
                TaskCompletionScope.Active => !item.IsCompleted,
                TaskCompletionScope.Completed => item.IsCompleted,
                _ => true
            };
        }

        // The default scope is Active. The completed-task preference only decides whether a task the user
        // completes on this surface stays in view; tasks that were already completed stay hidden.
        if (!_isCompletionScopeExplicit)
        {
            if (!item.IsCompleted)
                return true;

            if (!_completedInViewTaskIds.Contains(item.Id))
                return false;

            return (_preferencesService?.CompletedTaskTreatment ?? CompletedTaskTreatment.StayVisible) switch
            {
                CompletedTaskTreatment.StayVisible or CompletedTaskTreatment.MoveToBottom => true,
                CompletedTaskTreatment.HideAfterPeriod =>
                    item.Task.CompletedAtUtc >= DateTime.UtcNow.AddDays(-(int)(_preferencesService?.CompletedTaskHideDelay ?? CompletedTaskHideDelay.OneDay)),
                _ => false
            };
        }

        return SelectedCompletionScope switch
        {
            TaskCompletionScope.Active => !item.IsCompleted,
            TaskCompletionScope.Completed => item.IsCompleted,
            _ => true
        };
    }

    private IEnumerable<TaskItemViewModel> OrderVisibleTasks(IEnumerable<TaskItemViewModel> items)
    {
        var ordered = !_isCompletionScopeExplicit &&
                      _preferencesService?.CompletedTaskTreatment == CompletedTaskTreatment.MoveToBottom
            ? items.OrderBy(item => item.IsCompleted)
            : items.OrderBy(_ => 0);
        ordered = SelectedSort switch
        {
            TaskSortKind.Importance => ordered.ThenByDescending(item => item.IsImportant).ThenBy(item => item.DueDate ?? DateTime.MaxValue),
            TaskSortKind.MyDay => ordered.ThenByDescending(item => item.MyDayDateUtc ?? DateTime.MinValue).ThenBy(item => item.DueDate ?? DateTime.MaxValue),
            TaskSortKind.Alphabetical => ordered.ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase),
            TaskSortKind.CreationDate => ordered.ThenByDescending(item => item.Task.CreatedAtUtc),
            TaskSortKind.Manual => OrderManually(ordered),
            _ => ordered.ThenBy(item => item.DueDate ?? DateTime.MaxValue)
        };

        return ordered
            .ThenBy(item => item.Task.ModifiedAtUtc)
            .ThenBy(item => _taskOrder.IndexOf(item.Id));
    }

    private static IOrderedEnumerable<TaskItemViewModel> OrderManually(IEnumerable<TaskItemViewModel> items)
    {
        var ordered = items as IOrderedEnumerable<TaskItemViewModel> ?? items.OrderBy(_ => 0);
        return ordered
            .ThenBy(item => item.Task.ManualOrder ?? int.MaxValue)
            .ThenBy(item => item.Task.CreatedAtUtc)
            .ThenBy(item => item.Id);
    }

    private static void ReconcileTaskGroupItems(TaskGroup group, IReadOnlyList<TaskItemViewModel> desired)
    {
        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var desiredItem = desired[targetIndex];
            var currentIndex = group.IndexOf(group.FirstOrDefault(item => item.Id == desiredItem.Id));
            if (currentIndex < 0)
            {
                group.Insert(targetIndex, desiredItem);
                continue;
            }

            if (currentIndex != targetIndex)
                group.Move(currentIndex, targetIndex);

            if (!ReferenceEquals(group[targetIndex], desiredItem))
                group[targetIndex] = desiredItem;
        }

        while (group.Count > desired.Count)
            group.RemoveAt(group.Count - 1);
    }

    private void ReconcileAccounts(IReadOnlyList<MailAccount> accounts)
    {
        var desired = accounts.OrderBy(account => account.Order).ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase).ToList();
        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var account = desired[targetIndex];
            var currentIndex = Accounts.IndexOf(Accounts.FirstOrDefault(item => item.Id == account.Id));
            if (currentIndex < 0)
            {
                Accounts.Insert(targetIndex, account);
                continue;
            }

            if (currentIndex != targetIndex)
                Accounts.Move(currentIndex, targetIndex);
            Accounts[targetIndex] = account;

            if (_accountGroupMenuItems.TryGetValue(account.Id, out var header))
                header.UpdateAccount(account);
        }

        while (Accounts.Count > desired.Count)
            Accounts.RemoveAt(Accounts.Count - 1);

        // The title bar button is bound before the accounts arrive, so it has to be told
        // that there is now something to synchronize.
        RefreshShellSynchronizationState();
    }

    private void ReconcileTaskLists(IReadOnlyList<AccountTaskList> lists)
    {
        var desired = lists
            .OrderBy(list => GetAccountOrder(list.MailAccountId))
            .ThenBy(list => list.GroupId.HasValue)
            .ThenBy(list => list.SortOrder)
            .ThenByDescending(list => list.IsDefault)
            .ThenBy(list => list.Id)
            .ToList();

        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var list = desired[targetIndex];
            var currentIndex = TaskLists.IndexOf(TaskLists.FirstOrDefault(item => item.Id == list.Id));
            if (currentIndex < 0)
            {
                TaskLists.Insert(targetIndex, list);
                continue;
            }

            if (currentIndex != targetIndex)
                TaskLists.Move(currentIndex, targetIndex);
            TaskLists[targetIndex] = list;
        }

        while (TaskLists.Count > desired.Count)
            TaskLists.RemoveAt(TaskLists.Count - 1);
    }

    private void ReconcileTaskListGroups(IReadOnlyList<AccountTaskListGroup> groups)
    {
        var desired = groups
            .OrderBy(group => GetAccountOrder(group.MailAccountId))
            .ThenBy(group => group.SortOrder)
            .ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(group => group.Id)
            .ToList();

        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var group = desired[targetIndex];
            var currentIndex = TaskListGroups.IndexOf(TaskListGroups.FirstOrDefault(item => item.Id == group.Id));
            if (currentIndex < 0)
                TaskListGroups.Insert(targetIndex, group);
            else
            {
                if (currentIndex != targetIndex)
                    TaskListGroups.Move(currentIndex, targetIndex);
                TaskListGroups[targetIndex] = group;
            }
        }

        while (TaskListGroups.Count > desired.Count)
            TaskListGroups.RemoveAt(TaskListGroups.Count - 1);
    }

    private void SyncShellMenuItems()
    {
        if (ShellMenu?.Items is null)
            return;

        var desired = new List<IMenuItem>(GetShellMenuPrefix());
        var prefixCount = desired.Count;
        var activeAccountIds = new HashSet<Guid>();
        var activeListIds = new HashSet<Guid>();
        var accountRows = new Dictionary<Guid, IMenuItem>();
        IReadOnlyList<IMenuItem> selectedAccountChildren = [];
        var orderedAccounts = Accounts.OrderBy(account => account.Order).ThenBy(account => account.Name, StringComparer.OrdinalIgnoreCase).ToList();

        foreach (var account in orderedAccounts)
        {
            var accountLists = TaskLists.Where(list => list.MailAccountId == account.Id).ToList();
            // Ordering never keys on Title: a rename would move the item, and a moved item makes
            // NavigationView rebuild its container and drop the selection.
            var accountGroups = TaskListGroups.Where(group => group.MailAccountId == account.Id)
                .OrderBy(group => group.SortOrder)
                .ThenBy(group => group.Id)
                .ToList();
            activeAccountIds.Add(account.Id);
            if (!_accountGroupMenuItems.TryGetValue(account.Id, out var header))
            {
                header = new AccountTaskListAccountMenuItem(account, SynchronizeAccountAsync);
                _accountGroupMenuItems.Add(account.Id, header);
            }
            else
            {
                header.UpdateAccount(account);
            }

            var accountChildren = new List<IMenuItem>(accountGroups.Count + accountLists.Count);

            foreach (var group in accountGroups)
            {
                if (!_taskListGroupMenuItems.TryGetValue(group.Id, out var groupItem))
                {
                    groupItem = new AccountTaskListGroupMenuItem(group)
                    {
                        NewListRequested = CreateListInGroupAsync,
                        RenameRequested = RenameGroupAsync,
                        UngroupRequested = UngroupListsAsync,
                        DeleteRequested = DeleteGroupAsync,
                        DropRequested = HandleShellDropAsync
                    };
                    groupItem.PropertyChanged += TaskListGroupMenuItem_PropertyChanged;
                    _taskListGroupMenuItems.Add(group.Id, groupItem);
                }
                else
                {
                    groupItem.Update(group);
                }

                var childItems = accountLists
                    .Where(list => list.GroupId == group.Id)
                    .OrderBy(list => list.SortOrder)
                    .ThenBy(list => list.Id)
                    .Select(list => GetOrCreateListMenuItem(list, account, accountGroups, activeListIds))
                    .Cast<IMenuItem>()
                    .ToList();
                ApplyDesiredSubMenuItems(groupItem, childItems);
                accountChildren.Add(groupItem);
            }

            foreach (var list in accountLists.Where(list => list.GroupId is null)
                         .OrderBy(list => list.SortOrder)
                         .ThenByDescending(list => list.IsDefault)
                         .ThenBy(list => list.Id))
            {
                accountChildren.Add(GetOrCreateListMenuItem(list, account, accountGroups, activeListIds));
            }

            ApplyDesiredSubMenuItems(header.SubMenuItems, accountChildren);
            header.IsSelected = account.Id == _selectedAccountId;
            accountRows[account.Id] = header;

            if (header.IsSelected)
                selectedAccountChildren = accountChildren;
        }

        // Combining folders is a Mail behavior, so every group is a plain group here.
        var accountLayout = AccountLayoutBuilder.Build(orderedAccounts, _accountGroups);
        desired.AddRange(_accountGroupItems.Build(accountLayout, entry =>
            entry.Account is { } layoutAccount && accountRows.TryGetValue(layoutAccount.Id, out var row) ? row : null));

        foreach (var accountId in _accountGroupMenuItems.Keys.Where(id => !activeAccountIds.Contains(id)).ToList())
            _accountGroupMenuItems.Remove(accountId);
        foreach (var listId in _listMenuItems.Keys.Where(id => !activeListIds.Contains(id)).ToList())
            _listMenuItems.Remove(listId);
        var activeGroupIds = TaskListGroups.Select(group => group.Id).ToHashSet();
        foreach (var groupId in _taskListGroupMenuItems.Keys.Where(id => !activeGroupIds.Contains(id)).ToList())
        {
            _taskListGroupMenuItems[groupId].PropertyChanged -= TaskListGroupMenuItem_PropertyChanged;
            _taskListGroupMenuItems.Remove(groupId);
        }

        // Account selection is independent from NavigationView's selected smart view/list. The
        // custom account item renders this second selection while the selected account's task
        // hierarchy is projected as the only list section below all account rows.
        if (desired.Count > prefixCount)
        {
            desired.Insert(prefixCount, _smartViewSeparator);
            if (selectedAccountChildren.Count > 0)
            {
                desired.Add(_accountSeparator);
                desired.AddRange(selectedAccountChildren);
            }
        }

        ApplyDesiredMenuItems(desired);
        UpdateSelectedMenuItemReference();
    }

    /// <summary>
    /// The fixed head of the pane: the commands, then the smart views. Held in one place so the
    /// initial seed and every later reconcile agree on it.
    /// </summary>
    private IMenuItem[] GetShellMenuPrefix() => IsFlaggedMailAvailable
        ? [_newListMenuItem, _commandSeparator, _myDayMenuItem, _plannedMenuItem, _importantMenuItem, _flaggedMailMenuItem]
        : [_newListMenuItem, _commandSeparator, _myDayMenuItem, _plannedMenuItem, _importantMenuItem];

    private AccountTaskListMenuItem GetOrCreateListMenuItem(
        AccountTaskList list,
        MailAccount account,
        IReadOnlyList<AccountTaskListGroup> accountGroups,
        ISet<Guid> activeListIds)
    {
        activeListIds.Add(list.Id);
        if (!_listMenuItems.TryGetValue(list.Id, out var item))
        {
            item = new AccountTaskListMenuItem(list, account.Name)
            {
                RenameRequested = RenameListFromMenuAsync,
                RemoveFromGroupRequested = RemoveListFromGroupAsync,
                MoveToGroupRequested = MoveListToGroupAsync,
                DeleteRequested = DeleteListFromMenuAsync,
                DropRequested = HandleShellDropAsync
            };
            _listMenuItems.Add(list.Id, item);
        }

        item.Update(list, account.Name, accountGroups);
        return item;
    }

    private static void ApplyDesiredSubMenuItems(AccountTaskListGroupMenuItem group, IReadOnlyList<IMenuItem> desired)
    {
        ApplyDesiredSubMenuItems(group.SubMenuItems, desired);

        // Emptying or filling a group flips whether it can be deleted.
        group.NotifyChildrenChanged();
    }

    private static void ApplyDesiredSubMenuItems(ObservableCollection<IMenuItem> items, IReadOnlyList<IMenuItem> desired)
    {
        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var item = desired[targetIndex];
            var currentIndex = items.IndexOf(item);
            if (currentIndex < 0)
                items.Insert(targetIndex, item);
            else if (currentIndex != targetIndex)
                items.Move(currentIndex, targetIndex);
        }

        while (items.Count > desired.Count)
            items.RemoveAt(items.Count - 1);
    }

    private async void TaskListGroupMenuItem_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MenuItemBase.IsExpanded) ||
            sender is not AccountTaskListGroupMenuItem item ||
            _taskMutationService is null ||
            item.Parameter.IsExpanded == item.IsExpanded)
            return;

        item.Parameter.IsExpanded = item.IsExpanded;
        await _taskMutationService.UpdateTaskListGroupAsync(item.Parameter).ConfigureAwait(false);
    }

    private void ApplyDesiredMenuItems(IReadOnlyList<IMenuItem> desired)
    {
        for (var targetIndex = 0; targetIndex < desired.Count; targetIndex++)
        {
            var item = desired[targetIndex];
            var currentIndex = ShellMenu.Items.IndexOf(item);
            if (currentIndex < 0)
                ShellMenu.Items.Insert(targetIndex, item);
            else if (currentIndex != targetIndex)
                ShellMenu.Items.Move(currentIndex, targetIndex);
        }

        while (ShellMenu.Items.Count > desired.Count)
            ShellMenu.Items.RemoveAt(ShellMenu.Items.Count - 1);
    }

    private void ApplyMenuCounts()
    {
        var open = _menuCountTasks.Values.Where(task => !task.IsCompleted).ToList();
        _myDayMenuItem.Count = open.Count(task => MyDayCalendar.IsToday(task.MyDayDateUtc));
        _plannedMenuItem.Count = open.Count(task => task.DueDate.HasValue);
        _importantMenuItem.Count = open.Count(task => task.IsImportant);

        foreach (var (listId, item) in _listMenuItems)
            item.Count = open.Count(task => task.TaskListId == listId);
    }

    private void UpdateSelectedMenuItemReference()
    {
        object selected = IsEmptyAccountSelected
            ? null
            : SelectedList is not null
            ? _listMenuItems.GetValueOrDefault(SelectedList.Id)
            : SelectedView switch
            {
                TaskViewKind.MyDay => _myDayMenuItem,
                TaskViewKind.Planned => _plannedMenuItem,
                TaskViewKind.Important => _importantMenuItem,
                TaskViewKind.FlaggedMail when IsFlaggedMailAvailable => _flaggedMailMenuItem,
                _ => _myDayMenuItem
            };

        if (ReferenceEquals(_selectedMenuItem, selected))
            return;

        _selectedMenuItem = selected;
        OnPropertyChanged(nameof(IShellMenuProvider.SelectedMenuItem));
    }

    private int GetAccountOrder(Guid accountId)
        => Accounts.FirstOrDefault(account => account.Id == accountId)?.Order ?? int.MaxValue;

    private IReadOnlyList<AccountTask> MergePendingTasks(IReadOnlyList<AccountTask> stored)
        => stored
            .Where(task => !_pendingDeletedTaskIds.ContainsKey(task.Id) && !_pendingTaskStates.ContainsKey(task.Id))
            .Concat(_pendingTaskStates.Values)
            .Where(task => !_pendingDeletedListIds.ContainsKey(task.TaskListId))
            .ToList();

    private IReadOnlyList<AccountTaskList> MergePendingLists(IReadOnlyList<AccountTaskList> stored)
        => stored
            .Where(list => !_pendingDeletedListIds.ContainsKey(list.Id) && !_pendingListStates.ContainsKey(list.Id))
            .Concat(_pendingListStates.Values)
            .ToList();

    private string GetAccountName(Guid accountId)
        => Accounts.FirstOrDefault(account => account.Id == accountId)?.Name ?? Translator.ToDoPage_Accounts;

    private sealed record DesiredTaskGroup(
        string Key,
        Guid? AccountId,
        bool ShowHeader,
        IReadOnlyList<TaskItemViewModel> Items);

    private sealed record TaskReloadSnapshot(
        Guid? ListId,
        TaskViewKind View,
        TaskSortKind Sort,
        bool IsMyDaySelected,
        bool ShowListName,
        IReadOnlyList<AccountTask> PendingTasks,
        IReadOnlySet<Guid> PendingDeletedTaskIds);
}

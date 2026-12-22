using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using MoreLinq;
using Serilog;
using Windows.Foundation;
using Windows.System;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.AdvancedSearch;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.MailItem;
using Wino.Core.Domain.Models.Menus;
using Wino.Core.Domain.Models.Navigation;
using Wino.Mail.Controls.ContextFlyout;
using Wino.Mail.Controls.Core.SearchBar;
using Wino.Mail.Controls.SearchBar;
using Wino.Mail.ViewModels.Data;
using Wino.Mail.ViewModels.Messages;
using Wino.Mail.ViewModels.MenuItems.Contracts;
using Wino.Mail.ViewModels.Search;
using Wino.Mail.WinUI;
using Wino.Mail.WinUI.Controls;
using Wino.Mail.WinUI.Controls.ListView;
using Wino.Mail.WinUI.Helpers;
using Wino.Mail.WinUI.Interfaces;
using Wino.Mail.WinUI.Models;
using Wino.Mail.WinUI.Services;
using Wino.Mail.WinUI.Views;
using Wino.Core.Domain.Messaging.Client.Mails;
using Wino.Core.Domain.Messaging.Client.Shell;
using Wino.Core.Domain.Messaging.UI;
using Wino.Mail.WinUI.MenuFlyouts;
using Wino.Mail.WinUI.Views.Abstract;
using WinRT;

namespace Wino.Mail.WinUI.Views.Mail;

public sealed partial class MailListPage : MailListPageAbstract,
    IRecipient<ClearMailSelectionsRequested>,
    IRecipient<ActiveMailItemChangedEvent>,
    IRecipient<SelectMailItemContainerEvent>,
    IRecipient<ComposeDetachedDraftRequested>,
    IRecipient<DisposeRenderingFrameRequested>,
    IRecipient<WinoIntelligenceAccessChanged>,
    IRecipient<WinoIntelligenceEntitlementChanged>,
    IRecipient<ApplicationThemeChanged>,
    IHostedPopoutSource,
    IWinoFrameProvider,
    IInnerNavigationHost,
    IMailTitleBarSearchHost
{
    /// <summary>
    /// In a narrow window the reading pane covers the list, so going back means closing the
    /// reader rather than leaving the page.
    /// </summary>
    bool IInnerNavigationHost.CanNavigateBack
        => StatePersistenceService.IsReadingMail && StatePersistenceService.IsReaderNarrowed;

    Task<bool> IInnerNavigationHost.NavigateBackAsync(NavigationTransitionEffect effect)
    {
        StatePersistenceService.IsReadingMail = false;

        WeakReferenceMessenger.Default.Send(new ClearMailSelectionsRequested());
        WeakReferenceMessenger.Default.Send(new DisposeRenderingFrameRequested());

        return Task.FromResult(true);
    }

    // The search bar that opened the filter flyout, while it is open.
    private WinoSearchBar? _filterFlyoutSearchBar;
    private const double RENDERING_COLUMN_MIN_WIDTH = 375;
    private const int SELECTION_SETTLE_DELAY_MS = 120;
    private const int RENDERING_FRAME_RELEASE_DELAY_MS = 2000;
    private const int SELECT_MAIL_CONTAINER_MAX_ATTEMPTS = 40;
    private const int SELECT_MAIL_CONTAINER_RETRY_DELAY_MS = 50;
    private int _idleNavigationRequestVersion = 0;
    private int _mailActivationRequestVersion = 0;
    private int _mailContextRequestVersion = 0;
    private int _selectMailContainerRequestVersion = 0;
    private Task _mailContextFlyoutCleanupTask = Task.CompletedTask;

    /// <summary>
    /// True while the rendering frame hosts a composer for a draft that is not part of the
    /// mail listing. The reader panel has to stay visible even though nothing is selected.
    /// </summary>
    private bool _isDetachedComposerActive;

    private IPopoutClient? _activePopoutClient;
    private readonly Dictionary<FrameworkElement, HostedContentPopoutWindow> _hostedPopoutWindows = [];
    private PendingHostedPopoutNavigation? _pendingHostedPopoutNavigation;
    private CollectionViewSource MailCollectionViewSource
    {
        [DynamicWindowsRuntimeCast(typeof(CollectionViewSource))]
        get => (CollectionViewSource)Resources["MailCollectionViewSource"];
    }

    private IContactService ContactService { get; } = WinoApplication.Current.Services.GetRequiredService<IContactService>();
    private IFolderService FolderService { get; } = WinoApplication.Current.Services.GetRequiredService<IFolderService>();
    private IWinoAccountIntelligenceSnapshotService EntitlementService { get; } = WinoApplication.Current.Services.GetRequiredService<IWinoAccountIntelligenceSnapshotService>();
    private IMailDialogService MailDialogService { get; } = WinoApplication.Current.Services.GetRequiredService<IMailDialogService>();
    private IKeyboardShortcutService KeyboardShortcutService { get; } = WinoApplication.Current.Services.GetRequiredService<IKeyboardShortcutService>();

    private IStatePersistanceService StatePersistenceService { get; } = WinoApplication.Current.Services.GetService<IStatePersistanceService>() ?? throw new Exception($"Can't resolve {nameof(IStatePersistanceService)}");
    public ObservableCollection<TitleBarSearchSuggestion> SearchSuggestions { get; } = [];
    public SearchBarMode SearchMode => SearchBarMode.Mail;
    public string SearchText
    {
        get => ViewModel.SearchQuery;
        set => ViewModel.SearchQuery = value;
    }

    public string ContextFlyoutLanguage => MenuFlyoutLanguageHelper.GetLanguageTag(WinoApplication.Current.Services.GetRequiredService<IPreferencesService>().CurrentLanguage)
        ?? string.Empty;

    public MailListPage()
    {
        InitializeComponent();
        MailListView.GroupedViewSource = MailCollectionViewSource;
        MailListView.DragTargetResolver = mails => ViewModel.GetOperationTargets(MailOperation.Move, mails);
        MailListView.GroupedViewChanged += MailListViewGroupedViewChanged;
        RenderingFrame.Navigated += RenderingFrame_Navigated;
    }

    private void MailListViewGroupedViewChanged(object? sender, EventArgs e)
        => MailGroupNavigator.ItemsSource = MailCollectionViewSource.View?.CollectionGroups;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        Bindings.Update();

        if (ViewModel.ActiveFolder != null)
        {
            ViewModel.StatePersistenceService.CoreWindowTitle = $"{ViewModel.ActiveFolder.AssignedAccountName} - {ViewModel.ActiveFolder.FolderName}";
        }

        MailListView.MailDragStateChanged += MailListViewMailDragStateChanged;

        UpdateSelectAllButtonStatus();
        UpdateAdaptiveness();

        // Delegate to ViewModel.
        if (e.Parameter is NavigateMailFolderEventArgs folderNavigationArgs)
        {
            WeakReferenceMessenger.Default.Send(new ActiveMailFolderChangedEvent(folderNavigationArgs.BaseFolderMenuItem, folderNavigationArgs.FolderInitLoadAwaitTask));
        }
    }

    private void MailListPageLoaded(object sender, RoutedEventArgs e)
    {
        MailListViewGroupedViewChanged(this, EventArgs.Empty);

        // GoToState is a no-op until the page is in the live tree. A protocol launch from a toast
        // navigates and selects the mail before the window shows the page, so apply the layout again.
        UpdateAdaptiveness();
        ApplyMailListCardStyle();
    }

    public override void PrepareForClose()
    {
        base.PrepareForClose();

        // Mode switches clear Frame.Content without OnNavigatedFrom. The generated
        // listeners otherwise retain this ViewModel through the singleton preferences.
        Bindings.StopTracking();

        // The reading page is reused by the next mail list page, so its pop-out events would
        // keep this page, its ViewModel and every loaded mail alive.
        DetachPopoutClient();
    }

    protected override void ReleasePageResources()
    {
        ReleaseTemplateSelector("MailItemTemplateSelector");
        ReleaseTemplateSelector("MailGroupHeaderTemplateSelector");
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        _isDetachedComposerActive = false;

        InvalidatePendingIdleNavigation();
        InvalidatePendingMailActivation();
        InvalidatePendingMailContainerSelection();
        _mailContextRequestVersion++;
        if (MailContextFlyout.IsOpen)
        {
            MailContextFlyout.Hide();
        }
        PersonHubFlyout.Hide();
        PersonHubFlyout.Panel.ViewModel.Detach();
        DetachPopoutClient();

        this.Bindings.StopTracking();

        MailListView.MailDragStateChanged -= MailListViewMailDragStateChanged;
        SelectAllCheckbox.Checked -= SelectAllCheckboxChecked;
        SelectAllCheckbox.Unchecked -= SelectAllCheckboxUnchecked;
        ViewModel.SetDragState(false);

        MailListView.Cleanup();

        RenderingFrame.Navigate(typeof(IdlePage));
    }

    private void UpdateSelectAllButtonStatus()
    {
        // Check all checkbox if all is selected.
        // Unhook events to prevent selection overriding.

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            SelectAllCheckbox.Checked -= SelectAllCheckboxChecked;
            SelectAllCheckbox.Unchecked -= SelectAllCheckboxUnchecked;

            SelectAllCheckbox.IsChecked = ViewModel.IsAllItemsSelected;

            SelectAllCheckbox.Checked += SelectAllCheckboxChecked;
            SelectAllCheckbox.Unchecked += SelectAllCheckboxUnchecked;
        });
    }

    private async void FolderPivotChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var addedItem in e.AddedItems)
        {
            if (addedItem is FolderPivotViewModel pivotItem)
            {
                pivotItem.IsSelected = true;
            }
        }

        foreach (var removedItem in e.RemovedItems)
        {
            if (removedItem is FolderPivotViewModel pivotItem)
            {
                pivotItem.IsSelected = false;
            }
        }

        SelectAllCheckbox.IsChecked = false;
        SelectionModeToggle.IsChecked = false;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateFolderPivotAccessibility);

        MailListView.ClearSelection();

        // The page can be torn down while the selection settles, e.g. when switching app modes.
        if (!await MailListView.WaitForSelectionSyncAsync()) return;

        UpdateSelectAllButtonStatus();
        ViewModel.SelectedPivotChangedCommand.Execute(ViewModel.SelectedFolderPivot);
    }

    private void FolderPivotLoaded(object sender, RoutedEventArgs e) => UpdateFolderPivotAccessibility();

    // Without Focused and Other the pivot holds one item that only repeats the folder name, which
    // the message list's name already carries. It stays readable as a heading but is not a Tab stop.
    [DynamicWindowsRuntimeCast(typeof(ListViewItem))]
    private void UpdateFolderPivotAccessibility()
    {
        var isFolderTitle = FolderPivotSegmented.Items.Count < 2;

        for (var index = 0; index < FolderPivotSegmented.Items.Count; index++)
        {
            if (FolderPivotSegmented.ContainerFromIndex(index) is not ListViewItem container)
                continue;

            container.IsTabStop = !isFolderTitle;
            AutomationProperties.SetHeadingLevel(container, isFolderTitle ? AutomationHeadingLevel.Level2 : AutomationHeadingLevel.None);
        }
    }

    private async void SelectAllCheckboxChecked(object sender, RoutedEventArgs e)
    {
        MailListView.SelectAll();
        await MailListView.WaitForSelectionSyncAsync();
    }

    private void BackFromSnoozeHideClicked(object sender, RoutedEventArgs e)
        => ViewModel.HideBackFromSnoozeCommand.Execute(null);

    private async void SelectAllCheckboxUnchecked(object sender, RoutedEventArgs e)
    {
        MailListView.ClearSelection();
        await MailListView.WaitForSelectionSyncAsync();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void MailItemContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (sender is not FrameworkElement control)
            return;

        args.Handled = true;
        ShowMailContextMenu(control, args);
    }

    // Shift+F10 and the Menu key raise ContextRequested on the focused ListViewItem, which is an
    // ancestor of the row templates, so keyboard requests reach only the list.
    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    [DynamicWindowsRuntimeCast(typeof(global::Wino.Mail.Controls.MailListView.WinoMailListViewItem))]
    private void MailListViewContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        if (args.OriginalSource is not global::Wino.Mail.Controls.MailListView.WinoMailListViewItem container)
            return;

        args.Handled = true;
        ShowMailContextMenu(container.ContentTemplateRoot as FrameworkElement ?? container, args);
    }

    private async void ShowMailContextMenu(FrameworkElement control, ContextRequestedEventArgs args)
    {
        // A keyboard request has no pointer position; the menu then opens at the row's leading edge.
        var p = args.TryGetPosition(control, out var pointerPosition)
            ? pointerPosition
            : new Point(0, control.ActualHeight);

        // Context is requested from a single mail point, but we might have multiple selected items.
        // If the clicked mail is already selected, keep calculating against all selected mails.
        // Otherwise, target only the clicked mail/thread without activating it in the reader.

        var requestVersion = ++_mailContextRequestVersion;
        if (MailContextFlyout.IsOpen)
        {
            MailContextFlyout.Hide();
        }
        await _mailContextFlyoutCleanupTask;

        if (requestVersion != _mailContextRequestVersion)
        {
            return;
        }

        IReadOnlyList<MailItemViewModel> targetItems;
        MailItemViewModel? composeTargetItem;
        var row = ResolveMailListRow(control);
        var actionItem = row?.SourceItem as IMailListItem ?? ResolveMailListItem(control);

        if (row is { IsThreadHead: true })
        {
            targetItems = row.LeafItems.OfType<MailItemViewModel>().ToArray();
            composeTargetItem = row.SourceItem as MailItemViewModel;
        }
        else if (actionItem is MailItemViewModel mailItem)
        {
            targetItems = ViewModel.IsMailSelected(mailItem.UniqueId)
                ? ViewModel.SelectedItems.ToList()
                : [mailItem];
            composeTargetItem = mailItem;
        }
        else
        {
            return;
        }

        // A message the server holds until its send time has no menu; its sending is cancelled from the reader.
        if (targetItems.Any(item => item.IsServerScheduledSend)) return;

        var areAllPinned = targetItems.Any() && targetItems.All(item => item.MailCopy.IsPinned);
        var canShowPerson = !string.IsNullOrWhiteSpace(composeTargetItem?.FromAddress);
        var availableActions = ViewModel.GetAvailableMailActions(targetItems).ToList();
        var categoriesTask = ViewModel.GetAvailableCategoriesAsync(targetItems);
        var moveFoldersTask = TryGetMoveFolderHierarchyAsync(targetItems);

        await Task.WhenAll(categoriesTask, moveFoldersTask);

        if (requestVersion != _mailContextRequestVersion)
        {
            return;
        }

        var (availableCategories, assignedCategoryIds) = await categoriesTask;
        var moveFolders = await moveFoldersTask;
        var sourceFolderIds = targetItems
            .Select(item => item.MailCopy.AssignedFolder?.Id)
            .Where(folderId => folderId.HasValue)
            .Select(folderId => folderId!.Value)
            .ToHashSet();

        // The menu takes the pointer, so the row has to be told to keep its hover actions.
        MailListView.SetContextMenuOpenRow(row);

        MailContextFlyoutSelection? clickedAction;
        try
        {
            clickedAction = await GetMailContextActionFromFlyoutAsync(
                availableActions,
                availableCategories,
                assignedCategoryIds,
                moveFolders,
                sourceFolderIds,
                areAllPinned,
                canShowPerson,
                control,
                p.X,
                p.Y);
        }
        finally
        {
            MailListView.SetContextMenuOpenRow(null);
        }

        if (clickedAction == null) return;

#if DEBUG
        if (clickedAction.CreateTestNotification)
        {
            await ViewModel.CreateTestNotificationsAsync(targetItems);
            return;
        }

        if (clickedAction.OpenAssistant)
        {
            WeakReferenceMessenger.Default.Send(new Wino.Core.Domain.Messaging.UI.VoiceSelectionRequested(
                Wino.Core.Domain.Models.Voice.VoiceLocalSelection.ForMails(targetItems.Select(static item => item.MailCopy).ToList())));
            return;
        }
#endif

        if (clickedAction.ShowPerson)
        {
            if (composeTargetItem != null)
            {
                PersonHubFlyout.ShowFor(control, composeTargetItem.FromAddress, composeTargetItem.FromName,
                    composeTargetItem.SenderContact, composeTargetItem.MailCopy.AssignedAccount?.Id);
            }

            return;
        }

        if (clickedAction.PinState.HasValue)
        {
            await ViewModel.ChangePinnedStatusAsync(targetItems, clickedAction.PinState.Value);
            return;
        }

        if (clickedAction.Category != null)
        {
            await ViewModel.ToggleCategoryAssignmentAsync(clickedAction.Category, targetItems, clickedAction.IsCategoryAssignedToAll);
            return;
        }

        if (clickedAction.Operation == null)
            return;

        var operation = clickedAction.Operation.Operation;

        if (IsComposeContextOperation(operation))
        {
            await ViewModel.CreateDraftFromMailAsync(composeTargetItem, operation);
            return;
        }

        if (operation == MailOperation.RetryDraftUpload)
        {
            await ViewModel.RetryDraftUploadAsync(composeTargetItem);
            return;
        }

        var prepRequest = new MailOperationPreperationRequest(
            operation,
            targetItems.Select(a => a.MailCopy),
            moveTargetFolder: clickedAction.MoveTargetFolder)
        {
            SnoozeUntilUtc = clickedAction.SnoozeUntilUtc,
            StartSnoozeAtCustomTime = clickedAction.SnoozePickCustom
        };

        await ViewModel.ExecuteMailOperationAsync(prepRequest);
    }

    private async Task<IReadOnlyList<IMailItemFolder>?> TryGetMoveFolderHierarchyAsync(
        IReadOnlyCollection<MailItemViewModel> targetItems)
    {
        var accountIds = targetItems
            .Select(item => item.MailCopy.AssignedAccount?.Id)
            .Distinct()
            .ToList();

        if (accountIds.Count != 1 || !accountIds[0].HasValue)
            return null;

        try
        {
            // The move menu mirrors the navigation menu, so it uses the same shaping: shell order,
            // nested child folders, and the virtual Categories and More groups. Other accounts follow as groups.
            return await ViewModel.GetMoveTargetFoldersAsync(accountIds[0]!.Value, targetItems.Select(item => item.MailCopy).ToList());
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to load move folder hierarchy for account {AccountId}.", accountIds[0]);
            return null;
        }
    }

    private async Task<MailContextFlyoutSelection?> GetMailContextActionFromFlyoutAsync(
        IEnumerable<MailOperationMenuItem> availableActions,
        IReadOnlyList<MailCategory> availableCategories,
        IReadOnlyCollection<Guid> assignedCategoryIds,
        IReadOnlyList<IMailItemFolder>? moveFolders,
        IReadOnlySet<Guid> sourceFolderIds,
        bool areAllPinned,
        bool canShowPerson,
        UIElement showAtElement,
        double x,
        double y)
    {
        var closedSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        MailContextFlyoutSelection? selectedResult = null;
        _mailContextFlyoutCleanupTask = cleanupSource.Task;

        void OnClosed(object? sender, object args) => closedSource.TrySetResult();
        void OnSelected(MailContextFlyoutSelection selection) => selectedResult = selection;

        try
        {
            var menu = MailContextFlyoutBuilder.Build(
                availableActions,
                availableCategories,
                assignedCategoryIds,
                moveFolders,
                sourceFolderIds,
                areAllPinned,
                canShowPerson,
                KeyboardShortcutService,
                OnSelected);

            MailContextFlyout.ItemsSource = menu.Items;
            MailContextFlyout.HeaderItemsSource = menu.HeaderItems;
            MailContextFlyout.Closed += OnClosed;

            MailContextFlyout.ShowAt(showAtElement, new FlyoutShowOptions()
            {
                ShowMode = FlyoutShowMode.Standard,
                Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
                Position = new Point(x, y)
            });

            await closedSource.Task;
            return selectedResult;
        }
        finally
        {
            MailContextFlyout.Closed -= OnClosed;
            MailContextFlyout.ItemsSource = null;
            MailContextFlyout.HeaderItemsSource = null;
            cleanupSource.TrySetResult();
        }
    }

    private static bool IsComposeContextOperation(MailOperation operation)
        => operation is MailOperation.Reply or MailOperation.ReplyAll or MailOperation.Forward;


    async void IRecipient<ClearMailSelectionsRequested>.Receive(ClearMailSelectionsRequested message)
    {
        var returnFocusTo = GetReaderMailToReturnFocusTo();

        MailListView.ClearSelection();
        if (!await MailListView.WaitForSelectionSyncAsync() || returnFocusTo is not { } stableId)
            return;

        // In a narrow window the list becomes visible only after the reader closes, so a first
        // attempt can find its row not focusable yet.
        if (!MailListView.FocusItem(stableId))
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => MailListView.FocusItem(stableId));
    }

    // Closing the reader while it has keyboard focus unloads the focused element, and WinUI then
    // focuses the first control of the window. Focus goes back to the message the reader showed.
    [DynamicWindowsRuntimeCast(typeof(DependencyObject))]
    private Guid? GetReaderMailToReturnFocusTo()
    {
        if (!DispatcherQueue.HasThreadAccess ||
            XamlRoot is null ||
            FocusManager.GetFocusedElement(XamlRoot) is not DependencyObject focused)
            return null;

        for (var current = focused; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, RenderingFrame))
            {
                var snapshot = MailListView.SelectionSnapshot;
                return (snapshot.ActiveItem ?? snapshot.SelectedItems.LastOrDefault())?.StableId;
            }
        }

        return null;
    }

    void IRecipient<ActiveMailItemChangedEvent>.Receive(ActiveMailItemChangedEvent message)
    {
        int requestVersion = ++_mailActivationRequestVersion;

        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (requestVersion != _mailActivationRequestVersion) return;

            ApplyActiveMailItemChange(message.SelectedMailItemViewModel);
        });
    }

    private void ApplyActiveMailItemChange(MailItemViewModel? selectedMailItemViewModel)
    {
        // Selection drives the rendering frame from here on. Any detached composer is replaced.
        _isDetachedComposerActive = false;

        // No active mail item. Go to empty page.
        if (selectedMailItemViewModel == null)
        {
            _ = NavigateIdleWhenSelectionSettlesAsync();
        }
        else
        {
            InvalidatePendingIdleNavigation();

            // Navigate to composing page.
            if (selectedMailItemViewModel.IsDraft)
            {
                NavigationTransitionType composerPageTransition = NavigationTransitionType.None;

                // Dispose active rendering if there is any and go to composer.
                if (IsRenderingPageActive())
                {
                    // Remove the message from the reader before the composer replaces it.
                    if (RenderingFrame.Content is MailRenderingPage renderingPage)
                    {
                        _ = renderingPage.ClearRenderedContentAsync();
                    }
                }
                else if (IsComposingPageActive())
                {
                    // Composer is already active. Skip connected animation since the page
                    // will be reused in-place (no navigation occurs).
                    // NavigationService refreshes the existing composer with the selected item.
                }
                else
                    composerPageTransition = NavigationTransitionType.DrillIn;

                ViewModel.NavigationService.Navigate(WinoPage.ComposePage, selectedMailItemViewModel, NavigationReferenceFrame.RenderingFrame, composerPageTransition);
            }
            else
            {
                // Find the MIME and go to rendering page.

                ViewModel.NavigationService.Navigate(WinoPage.MailRenderingPage, selectedMailItemViewModel, NavigationReferenceFrame.RenderingFrame);
            }
        }

        UpdateAdaptiveness();
    }

    private bool IsRenderingPageActive() => RenderingFrame.Content is MailRenderingPage || RenderingFrame.Content is TestPage;
    private bool IsComposingPageActive() => RenderingFrame.Content is ComposePage;

    public Frame? GetFrame(NavigationReferenceFrame frameType)
        => frameType == NavigationReferenceFrame.RenderingFrame ? RenderingFrame : null;

    private void RenderingFrame_Navigated(object sender, NavigationEventArgs e)
    {
        AttachPopoutClient(RenderingFrame.Content as IPopoutClient);

        if (_pendingHostedPopoutNavigation != null
            && TryGetPendingHostedPopoutTarget(RenderingFrame.Content, _pendingHostedPopoutNavigation, out var hostedContent))
        {
            _ = ContinuePendingHostedPopoutNavigationAsync(hostedContent, _pendingHostedPopoutNavigation);
        }
    }

    private void AttachPopoutClient(IPopoutClient? client)
    {
        if (ReferenceEquals(_activePopoutClient, client))
            return;

        DetachPopoutClient();

        _activePopoutClient = client;
        if (_activePopoutClient != null)
        {
            _activePopoutClient.PopOutRequested += ActivePopoutClient_PopOutRequested;
            _activePopoutClient.HostActionRequested += ActivePopoutClient_HostActionRequested;
        }
    }

    private void DetachPopoutClient()
    {
        if (_activePopoutClient != null)
        {
            _activePopoutClient.PopOutRequested -= ActivePopoutClient_PopOutRequested;
            _activePopoutClient.HostActionRequested -= ActivePopoutClient_HostActionRequested;
            _activePopoutClient = null;
        }
    }

    private async void ActivePopoutClient_PopOutRequested(object? sender, PopOutRequestedEventArgs e)
    {
        await HostedContentPopoutCoordinator.PopOutCurrentContentAsync(this);
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private void ActivePopoutClient_HostActionRequested(object? sender, PopoutHostActionRequestedEventArgs e)
    {
        if (sender is FrameworkElement content)
        {
            HandleHostedClientAction(content, e);
        }
    }

    private void InvalidatePendingIdleNavigation()
    {
        unchecked
        {
            _idleNavigationRequestVersion++;
        }
    }

    private void InvalidatePendingMailActivation()
    {
        unchecked
        {
            _mailActivationRequestVersion++;
        }
    }

    private async Task NavigateIdleWhenSelectionSettlesAsync()
    {
        int requestVersion = ++_idleNavigationRequestVersion;

        await Task.Delay(SELECTION_SETTLE_DELAY_MS);

        if (requestVersion != _idleNavigationRequestVersion) return;
        if (ViewModel.SelectedItemsCount != 0) return;
        if (_isDetachedComposerActive) return;

        if (IsRenderingPageActive())
        {
            if (RenderingFrame.Content is MailRenderingPage renderingPage)
            {
                try
                {
                    await renderingPage.PrepareForIdleAsync();
                }
                catch (Exception ex) when (ex is ObjectDisposedException or COMException)
                {
                    // This task is fire-and-forget. A competing navigation can dispose the
                    // reader during the settle delay; the idle navigation below
                    // still has to run.
                    Log.Debug(ex, "Mail renderer was already disposed while preparing for idle.");
                }
            }
        }

        await Task.Delay(RENDERING_FRAME_RELEASE_DELAY_MS);

        if (requestVersion != _idleNavigationRequestVersion) return;
        if (ViewModel.SelectedItemsCount != 0) return;
        if (_isDetachedComposerActive) return;

        // Ensure rendering frame actually navigates away from Compose/Rendering pages.
        // Otherwise those pages keep their messenger registrations alive.
        ViewModel.NavigationService.Navigate(WinoPage.IdlePage, null, NavigationReferenceFrame.RenderingFrame, NavigationTransitionType.DrillIn);
        UpdateAdaptiveness();
    }

    public void Receive(SelectMailItemContainerEvent message)
    {
        if (message.MailUniqueId == Guid.Empty) return;

        var requestVersion = Interlocked.Increment(ref _selectMailContainerRequestVersion);

        _ = SelectMailItemContainerWhenReadyAsync(message, requestVersion);
    }

    private async Task SelectMailItemContainerWhenReadyAsync(SelectMailItemContainerEvent message, int requestVersion)
    {
        try
        {
            if (!await ViewModel.WaitForCurrentFolderInitializationAsync() ||
                !IsPendingMailContainerSelectionCurrent(requestVersion))
            {
                return;
            }

            for (var attempt = 0; attempt < SELECT_MAIL_CONTAINER_MAX_ATTEMPTS; attempt++)
            {
                if (!IsPendingMailContainerSelectionCurrent(requestVersion)) return;

                var shouldRetry = false;

                await DispatcherQueue.EnqueueAsync(async () =>
                {
                    if (!IsPendingMailContainerSelectionCurrent(requestVersion)) return;

                    if (ViewModel.MailCollection.Find(message.MailUniqueId) == null)
                    {
                        shouldRetry = true;
                        return;
                    }

                    await MailListView.SelectMailAsync(message.MailUniqueId, message.ScrollToItem);
                });

                if (!shouldRetry) return;

                await Task.Delay(SELECT_MAIL_CONTAINER_RETRY_DELAY_MS);
            }

            Log.Warning("Mail item container selection target was not found after retries. MailUniqueId: {MailUniqueId}", message.MailUniqueId);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to select mail item container. MailUniqueId: {MailUniqueId}", message.MailUniqueId);
        }
    }

    async void IRecipient<ComposeDetachedDraftRequested>.Receive(ComposeDetachedDraftRequested message)
    {
        if (message.Draft == null) return;

        // The draft is not listed, so there is nothing to select. Drop the current selection
        // and host the composer in the rendering frame on its own.
        InvalidatePendingMailContainerSelection();

        MailListView.ClearSelection();
        await MailListView.WaitForSelectionSyncAsync();

        // Clearing the selection reports a null active mail item, which would navigate the
        // rendering frame to the idle page. Discard that pending work before opening the composer.
        InvalidatePendingMailActivation();
        InvalidatePendingIdleNavigation();

        var composerPageTransition = NavigationTransitionType.None;

        if (IsRenderingPageActive())
        {
            // Remove the message from the reader before the composer replaces it.
            if (RenderingFrame.Content is MailRenderingPage renderingPage)
            {
                _ = renderingPage.ClearRenderedContentAsync();
            }
        }
        else if (!IsComposingPageActive())
        {
            composerPageTransition = NavigationTransitionType.DrillIn;
        }

        _isDetachedComposerActive = true;

        ViewModel.NavigationService.Navigate(WinoPage.ComposePage, message.Draft, NavigationReferenceFrame.RenderingFrame, composerPageTransition);

        UpdateAdaptiveness();
    }

    private bool IsPendingMailContainerSelectionCurrent(int requestVersion)
        => Volatile.Read(ref _selectMailContainerRequestVersion) == requestVersion;

    private void InvalidatePendingMailContainerSelection()
        => Interlocked.Increment(ref _selectMailContainerRequestVersion);

    private void MailListViewMailDragStateChanged(object? sender, MailDragStateChangedEventArgs e)
    {
        ViewModel.SetDragState(e.IsDragging, e.DraggedItemCount);
    }

    public async Task OnTitleBarSearchTextChangedAsync()
    {
        if (!string.IsNullOrWhiteSpace(SearchText))
            return;

        ViewModel.IsOnlineSearchButtonVisible = false;

        // Clearing the text keeps a filtered search on screen. It now runs on the filters alone.
        if (ViewModel.ActiveSearchFilterCount > 0)
        {
            if (!string.IsNullOrWhiteSpace(ViewModel.SearchCriteria.Query))
                await RunMailSearchAsync(string.Empty, GetCurrentSearchReach());

            return;
        }

        ViewModel.SetSearchCriteria(MailSearchCriteria.Empty, []);
        await ViewModel.PerformSearchAsync();
    }

    public void Receive(DisposeRenderingFrameRequested message)
    {
        _isDetachedComposerActive = false;

        InvalidatePendingMailContainerSelection();
        ViewModel.NavigationService.Navigate(WinoPage.IdlePage, null, NavigationReferenceFrame.RenderingFrame, NavigationTransitionType.DrillIn);
        UpdateAdaptiveness();
    }

    public void Receive(WinoIntelligenceAccessChanged message)
        => DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsPreparedForClose)
                Bindings.Update();
        });

    public void Receive(WinoIntelligenceEntitlementChanged message)
        => DispatcherQueue.TryEnqueue(async () => await ApplyIntelligenceEntitlementAsync(message.Entitlement.CanAccessSurfaces));

    public void Receive(ApplicationThemeChanged message)
        => DispatcherQueue.TryEnqueue(ApplyMailListCardStyle);

    /// <summary>
    /// The mail list "card" elevation (Translation + ThemeShadow) cannot be expressed as a
    /// ThemeResource, so a theme opts out of the floating look via the MailListCardFlat flag.
    /// The margin/padding/corner/border keys are handled declaratively in XAML.
    /// </summary>
    private void ApplyMailListCardStyle()
    {
        var flat = Application.Current.Resources.TryGetValue("MailListCardFlat", out var value)
                   && value is bool isFlat && isFlat;

        if (flat)
        {
            MailListContainer.Translation = Vector3.Zero;
            MailListContainer.Shadow = null;
        }
        else
        {
            MailListContainer.Translation = new Vector3(0f, 0f, 20f);
            MailListContainer.Shadow ??= new ThemeShadow();
        }
    }

    private async Task ApplyIntelligenceEntitlementAsync(bool canAccess)
    {
        if (IsPreparedForClose)
            return;

        await ViewModel.ApplyIntelligenceEntitlementAsync(canAccess);

        if (!IsPreparedForClose)
            Bindings.Update();
    }

    protected override void RegisterRecipients()
    {
        WeakReferenceMessenger.Default.Register<ClearMailSelectionsRequested>(this);
        WeakReferenceMessenger.Default.Register<ActiveMailItemChangedEvent>(this);
        WeakReferenceMessenger.Default.Register<SelectMailItemContainerEvent>(this);
        WeakReferenceMessenger.Default.Register<ComposeDetachedDraftRequested>(this);
        WeakReferenceMessenger.Default.Register<DisposeRenderingFrameRequested>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceAccessChanged>(this);
        WeakReferenceMessenger.Default.Register<WinoIntelligenceEntitlementChanged>(this);
        RegisterSearchResultAnnouncements();
        AttachAccessibilityMode();
        WeakReferenceMessenger.Default.Register<ApplicationThemeChanged>(this);
        _ = RefreshIntelligenceEntitlementAsync();
    }

    protected override void UnregisterRecipients()
    {
        WeakReferenceMessenger.Default.Unregister<ClearMailSelectionsRequested>(this);
        WeakReferenceMessenger.Default.Unregister<ActiveMailItemChangedEvent>(this);
        WeakReferenceMessenger.Default.Unregister<SelectMailItemContainerEvent>(this);
        WeakReferenceMessenger.Default.Unregister<ComposeDetachedDraftRequested>(this);
        WeakReferenceMessenger.Default.Unregister<DisposeRenderingFrameRequested>(this);
        WeakReferenceMessenger.Default.Unregister<WinoIntelligenceAccessChanged>(this);
        WeakReferenceMessenger.Default.Unregister<WinoIntelligenceEntitlementChanged>(this);
        UnregisterSearchResultAnnouncements();
        DetachAccessibilityMode();
        WeakReferenceMessenger.Default.Unregister<ApplicationThemeChanged>(this);
    }

    private async Task RefreshIntelligenceEntitlementAsync()
    {
        var entitlement = await EntitlementService.GetEntitlementAsync().ConfigureAwait(false);
        DispatcherQueue.TryEnqueue(async () => await ApplyIntelligenceEntitlementAsync(entitlement.CanAccessSurfaces));
    }

    private void PageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ViewModel.MaxMailListLength = e.NewSize.Width - RENDERING_COLUMN_MIN_WIDTH;

        StatePersistenceService.IsReaderNarrowed = e.NewSize.Width < StatePersistenceService.MailListPaneLength + RENDERING_COLUMN_MIN_WIDTH;

        UpdateAdaptiveness();
    }

    private void MailListSizerManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
    {
        StatePersistenceService.MailListPaneLength = ViewModel.MailListLength;
    }

    private void UpdateAdaptiveness()
    {
        bool isMultiSelectionEnabled = ViewModel.IsMultiSelectionModeEnabled;
        bool hasReaderSelection =
            _isDetachedComposerActive ||
            (ViewModel.HasSingleItemSelected && !isMultiSelectionEnabled) ||
            ViewModel.HasSingleFullySelectedThread;

        if (StatePersistenceService.IsReaderNarrowed)
        {
            if (hasReaderSelection)
            {
                VisualStateManager.GoToState(this, "NarrowRenderer", true);
            }
            else
            {
                VisualStateManager.GoToState(this, "NarrowMailList", true);
            }
        }
        else
        {
            if (hasReaderSelection)
            {
                VisualStateManager.GoToState(this, "BothPanelsMailSelected", true);
            }
            else
            {
                VisualStateManager.GoToState(this, "BothPanelsNoMailSelected", true);
            }
        }
    }



    private void MailListViewSelectionSnapshotChanged(
        object? sender,
        global::Wino.Mail.Controls.Core.MailListSelectionSnapshot snapshot)
    {
        ViewModel.ApplyMailSelectionSnapshot(snapshot);
        TrackActiveMailForAccessibility(snapshot);
        UpdateSelectAllButtonStatus();
        UpdateAdaptiveness();
    }


    private async void WinoListViewProcessKeyboardAccelerators(UIElement sender, ProcessKeyboardAcceleratorEventArgs args)
    {
        args.Handled = true;

        // AltGr arrives as Control+Alt, so Control with Alt is not Undo.
        if (args.Key == VirtualKey.Z && (args.Modifiers & (VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu)) == VirtualKeyModifiers.Control)
        {
            await ViewModel.UndoLatestQueuedActionCommand.ExecuteAsync(null);
        }
        else if (args.Key == VirtualKey.Delete)
        {
            if (!TryDeleteFocusedRowForAccessibility())
                ViewModel.ExecuteMailOperationCommand.Execute(MailOperation.SoftDelete);
        }
        else if (args.Key == VirtualKey.Escape)
        {
            MailListView.ClearSelection();
            await MailListView.WaitForSelectionSyncAsync();
        }
        else
        {
            args.Handled = false;
        }
    }

    private async void UndoKeyboardAcceleratorInvoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (global::Wino.Mail.WinUI.Helpers.AltGrKeys.IsAltGrChord(sender.Modifiers))
            return;

        await ViewModel.UndoLatestQueuedActionCommand.ExecuteAsync(null);
        args.Handled = true;
    }

    public async Task ClearMailSelectionAsync()
    {
        MailListView.ClearSelection();
        await MailListView.WaitForSelectionSyncAsync();
    }

    public string GetMailListAutomationName(IBaseFolderMenuItem? folder, bool isInSearchMode)
    {
        var listName = isInSearchMode ? Translator.SearchPivotName : folder?.FolderName;

        return string.IsNullOrWhiteSpace(listName)
            ? Translator.Accessibility_MailList
            : string.Format(Translator.Accessibility_MailListInFolder, listName);
    }

    private static IMailListItem? ResolveMailListItem(FrameworkElement element)
        => element.DataContext switch
        {
            global::Wino.Mail.Controls.Core.MailListRow row => row.SourceItem as IMailListItem,
            IMailListItem item => item,
            _ => null,
        };

    private static global::Wino.Mail.Controls.Core.MailListRow? ResolveMailListRow(
        DependencyObject? element)
    {
        for (var current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is global::Wino.Mail.Controls.MailListView.WinoMailListViewItem { Row: { } row })
            {
                return row;
            }

            if (current is FrameworkElement
                {
                    DataContext: global::Wino.Mail.Controls.Core.MailListRow dataRow
                })
            {
                return dataRow;
            }
        }

        return null;
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    internal void ThreadExpanderPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        // Mail & Calendar treats every row surface as a selection target while touch
        // multi-select is active; the chevron must not change thread structure.
        if (MailListView.IsTouchMultiSelectMode)
        {
            return;
        }

        switch ((sender as FrameworkElement)?.DataContext)
        {
            case global::Wino.Mail.Controls.Core.MailListRow
            {
                Kind: global::Wino.Mail.Controls.Core.MailListRowKind.ThreadHead
            } row:
                if (row.IsExpanded)
                {
                    MailListView.CollapseThreadFromExpander(row.ThreadKey);
                }
                else
                {
                    MailListView.ExpandThreadFromExpander(row.ThreadKey);
                }

                e.Handled = true;
                break;
        }
    }

    public void OnTitleBarSearchSuggestionChosen(TitleBarSearchSuggestion suggestion)
    {
    }

    public Task OnTitleBarSearchSubmittedAsync(string queryText, TitleBarSearchSuggestion? chosenSuggestion)
    {
        SearchText = queryText;

        if (ViewModel.PerformSearchCommand.CanExecute(null))
        {
            ViewModel.PerformSearchCommand.Execute(null);
        }

        return Task.CompletedTask;
    }

    private async void SearchHeaderItemClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem { Tag: string tag } ||
            !Enum.TryParse<MailSearchScope>(tag, out var scope) ||
            scope == ViewModel.SearchScope)
            return;

        ViewModel.SearchScope = scope;

        // A search on screen follows the new scope right away, with the reach it was run with.
        if (ViewModel.IsInSearchMode && ViewModel.SearchCriteria.IsActive)
            await RunMailSearchAsync(ViewModel.SearchCriteria.Query, GetCurrentSearchReach());
    }

    public Task OnMailSearchSubmittedAsync(SearchBarSubmittedEventArgs args)
        => RunMailSearchAsync(args.QueryText, args.Reach);

    private async Task RunMailSearchAsync(string query, SearchBarReach reach)
    {
        var scope = ViewModel.SearchScope;
        var activeFolders = ViewModel.ActiveFolder?.HandlingFolders.ToArray() ?? [];

        var folders = await MailSearchFolderResolver.ResolveAsync(
            scope,
            activeFolders,
            async accountId => await FolderService.GetFoldersAsync(accountId).ConfigureAwait(false)).ConfigureAwait(false);

        var criteria = MailSearchCriteriaFactory.Create(
            query,
            reach,
            scope,
            ViewModel.SearchFilters,
            DateTime.Now,
            folders.Select(folder => folder.Id).ToArray(),
            folders.Select(folder => folder.MailAccountId).Distinct().ToArray());

        await DispatcherQueue.EnqueueAsync(() =>
        {
            ViewModel.SetSearchCriteria(criteria, folders);
            if (ViewModel.PerformSearchCommand.CanExecute(null))
                ViewModel.PerformSearchCommand.Execute(null);
        });
    }

    private SearchBarReach GetCurrentSearchReach()
        => ViewModel.SearchCriteria.Reach == MailSearchReach.IncludeServer
            ? SearchBarReach.IncludeServer
            : SearchBarReach.DownloadedOnly;

    [DynamicWindowsRuntimeCast(typeof(FlyoutBase))]
    private void SearchFilterFlyoutOpening(object sender, object e)
    {
        // The search bar that opened the flyout holds the query text and the Local/Online choice.
        _filterFlyoutSearchBar = (sender as FlyoutBase)?.Target?.FindAscendant<WinoSearchBar>();

        var reach = _filterFlyoutSearchBar?.SearchReach ?? GetCurrentSearchReach();
        ViewModel.SearchFilterEditor.Load(
            ViewModel.SearchScope,
            _filterFlyoutSearchBar?.Text ?? SearchText,
            ViewModel.SearchFilters,
            reach == SearchBarReach.DownloadedOnly);
    }

    private void SearchFilterFlyoutClosed(object sender, object e) => _filterFlyoutSearchBar = null;

    private void AutomaticRepliesInfoBarClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
            ViewModel.AutomaticRepliesNotice.Dismiss();
    }

    private void SearchFilterCancelClicked(object sender, RoutedEventArgs e) => SearchFilterFlyout.Hide();

    private async void SearchFilterSearchClicked(object sender, RoutedEventArgs e) => await ApplySearchFilterEditorAsync();

    [DynamicWindowsRuntimeCast(typeof(TextBox))]
    private async void SearchFilterPanelKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Enter in a text field searches, as it does in the search box. Esc closes the flyout itself.
        if (e.Key != VirtualKey.Enter || e.OriginalSource is not TextBox)
            return;

        e.Handled = true;
        await ApplySearchFilterEditorAsync();
    }

    private async Task ApplySearchFilterEditorAsync()
    {
        var editor = ViewModel.SearchFilterEditor;
        var searchBar = _filterFlyoutSearchBar;
        var reach = searchBar?.SearchReach ?? GetCurrentSearchReach();
        var keywords = (editor.Keywords ?? string.Empty).Trim();

        ViewModel.SearchScope = editor.Scope;
        ViewModel.SearchFilters = editor.ToFilters();
        SearchFilterFlyout.Hide();

        // The keywords field edits the search box text, so the box shows what was searched.
        SearchText = keywords;
        if (searchBar is not null && searchBar.Text != keywords)
            searchBar.Text = keywords;

        await RunSearchOrCloseAsync(keywords, reach);
    }

    private async void SearchFilterChipRemoveClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: MailSearchFilterChip chip })
            return;

        ViewModel.SearchFilters = MailSearchFilterChip.Remove(ViewModel.SearchFilters, chip.Kind);
        await RunSearchOrCloseAsync(ViewModel.SearchCriteria.Query, GetCurrentSearchReach());
    }

    public event EventHandler? SearchTextReplaced;

    public static string GetAdvancedSearchChipRemoveText(string label)
        => string.Format(System.Globalization.CultureInfo.CurrentCulture, Translator.AdvancedSearch_RemoveChip, label);

    private async void AdvancedSearchChipRemoveClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AdvancedSearchChip chip })
            return;

        var query = ViewModel.GetQueryWithoutAdvancedSearchChip(chip);
        ViewModel.SearchQuery = query;
        SearchTextReplaced?.Invoke(this, EventArgs.Empty);
        await RunSearchOrCloseAsync(query, GetCurrentSearchReach());
    }

    private async void SearchFilterClearAllClicked(object sender, RoutedEventArgs e)
    {
        ViewModel.SearchFilters = MailSearchFilters.Empty;
        await RunSearchOrCloseAsync(ViewModel.SearchCriteria.Query, GetCurrentSearchReach());
    }

    /// <summary>Searches again, or returns to the folder when neither a query nor a filter is left.</summary>
    private async Task RunSearchOrCloseAsync(string query, SearchBarReach reach)
    {
        if (!string.IsNullOrWhiteSpace(query) || ViewModel.ActiveSearchFilterCount > 0)
        {
            await RunMailSearchAsync(query, reach);
            return;
        }

        ViewModel.SetSearchCriteria(MailSearchCriteria.Empty, []);
        await ViewModel.PerformSearchAsync();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public bool CanPopOutCurrentContent()
    {
        return RenderingFrame.Content is FrameworkElement
               && RenderingFrame.Content is IPopoutClient client
               && client.SupportsPopOut;
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public FrameworkElement? GetCurrentHostedContent()
    {
        return RenderingFrame.Content as FrameworkElement;
    }

    public HostedPopoutDescriptor CreatePopoutDescriptor(IPopoutClient client)
    {
        return client.GetPopoutDescriptor();
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    public FrameworkElement DetachHostedContent()
    {
        if (RenderingFrame.Content is not FrameworkElement content)
            throw new InvalidOperationException("RenderingFrame does not host detachable content.");

        _isDetachedComposerActive = false;

        InvalidatePendingIdleNavigation();
        DetachPopoutClient();
        RenderingFrame.Content = null;
        ViewModel.NavigationService.Navigate(WinoPage.IdlePage, null, NavigationReferenceFrame.RenderingFrame, NavigationTransitionType.None);

        return content;
    }

    public void OnHostedContentPoppedOut(FrameworkElement content, HostedContentPopoutWindow window, HostedPopoutDescriptor descriptor)
    {
        if (content is IPopoutClient client)
        {
            client.HostActionRequested -= ActivePopoutClient_HostActionRequested;
            client.HostActionRequested += ActivePopoutClient_HostActionRequested;
        }

        _hostedPopoutWindows[content] = window;
        MailListView.ClearSelection();
        _ = MailListView.WaitForSelectionSyncAsync();
        UpdateAdaptiveness();
    }

    public void OnHostedPopoutClosed(FrameworkElement content, HostedPopoutDescriptor descriptor)
    {
        if (_hostedPopoutWindows.Remove(content) && content is IPopoutClient hostedClient)
        {
            hostedClient.HostActionRequested -= ActivePopoutClient_HostActionRequested;
        }

        if (_pendingHostedPopoutNavigation?.SourceContent == content)
        {
            _pendingHostedPopoutNavigation = null;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (content is IPopoutClient client)
            {
                client.OnPopoutStateChanged(false);
            }

            WindowCleanupHelper.CleanupObject(content);
        });
    }

    private void HandleHostedClientAction(FrameworkElement content, PopoutHostActionRequestedEventArgs args)
    {
        if (!_hostedPopoutWindows.TryGetValue(content, out var hostedWindow))
            return;

        switch (args.ActionKind)
        {
            case PopoutHostActionKind.CloseHostedInstance:
                hostedWindow.Close();
                break;
            case PopoutHostActionKind.PopOutNextNavigation when args.TargetPageType != null:
                _pendingHostedPopoutNavigation = new PendingHostedPopoutNavigation(content, hostedWindow, args.TargetPageType, args.TargetMailUniqueId);
                break;
        }
    }

    [DynamicWindowsRuntimeCast(typeof(FrameworkElement))]
    private static bool TryGetPendingHostedPopoutTarget(object? currentContent, PendingHostedPopoutNavigation pendingHostedNavigation, out FrameworkElement hostedContent)
    {
        hostedContent = null!;

        if (currentContent is not FrameworkElement currentFrameworkElement || currentFrameworkElement.GetType() != pendingHostedNavigation.TargetPageType)
            return false;

        if (pendingHostedNavigation.TargetMailUniqueId.HasValue
            && currentFrameworkElement is ComposePage composePage
            && composePage.ViewModel.CurrentMailDraftItem?.MailCopy?.UniqueId != pendingHostedNavigation.TargetMailUniqueId.Value)
        {
            return false;
        }

        hostedContent = currentFrameworkElement;
        return true;
    }

    private void MultiSelectChecked(object sender, RoutedEventArgs e) => MailListView.SelectionMode = ListViewSelectionMode.Multiple;

    private void MultiSelectUnchecked(object sender, RoutedEventArgs e) => MailListView.SelectionMode = ListViewSelectionMode.Extended;

    private async Task ContinuePendingHostedPopoutNavigationAsync(FrameworkElement content, PendingHostedPopoutNavigation pendingHostedNavigation)
    {
        if (!ReferenceEquals(_pendingHostedPopoutNavigation, pendingHostedNavigation))
            return;

        _pendingHostedPopoutNavigation = null;

        var didPopOut = await HostedContentPopoutCoordinator.PopOutCurrentContentAsync(this);

        if (didPopOut)
        {
            pendingHostedNavigation.SourceWindow.Close();
        }
    }

    private sealed record PendingHostedPopoutNavigation(
        FrameworkElement SourceContent,
        HostedContentPopoutWindow SourceWindow,
        Type TargetPageType,
        Guid? TargetMailUniqueId);
}

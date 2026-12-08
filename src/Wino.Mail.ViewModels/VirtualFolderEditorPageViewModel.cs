using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Models.Navigation;
using Wino.Core.Domain.Presentation;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.ViewModels;

/// <summary>
/// Creates and edits a virtual folder: its name and look, the accounts and folders it searches, and its conditions.
/// Nothing is previewed or counted here; the folder is resolved when it is opened.
/// </summary>
public partial class VirtualFolderEditorPageViewModel : MailBaseViewModel
{
    private const string PresetInboxes = "inboxes";
    private const string PresetUnread = "unread";
    private const string PresetFlagged = "flagged";
    private const string PresetPerson = "person";
    private const string PresetCombine = "combine";
    private const string PresetAttachments = "attachments";

    private readonly IVirtualFolderService _virtualFolderService;
    private readonly IAccountService _accountService;
    private readonly IFolderService _folderService;
    private readonly IMailDialogService _dialogService;
    private VirtualFolderDefinition _editing;
    private bool _isLoading;

    public VirtualFolderEditorPageViewModel(IMessenger messenger,
                                            IVirtualFolderService virtualFolderService,
                                            IAccountService accountService,
                                            IFolderService folderService,
                                            IMailDialogService dialogService,
                                            INavigationService navigationService) : base(messenger)
    {
        _virtualFolderService = virtualFolderService;
        _accountService = accountService;
        _folderService = folderService;
        _dialogService = dialogService;
        NavigationService = navigationService;

        Conditions.CollectionChanged += (_, args) =>
        {
            foreach (var item in args.OldItems?.OfType<MailFilterConditionEditorItem>() ?? [])
                item.PropertyChanged -= ConditionPropertyChanged;
            foreach (var item in args.NewItems?.OfType<MailFilterConditionEditorItem>() ?? [])
                item.PropertyChanged += ConditionPropertyChanged;

            RefreshConjunctions();
            OnPropertyChanged(nameof(HasNoConditions));
            RefreshState();
        };
    }

    public INavigationService NavigationService { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph))]
    public partial AccountGroupIcon SelectedIcon { get; set; } = AccountGroupIcon.Folder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppearanceStatusText))]
    public partial string TextColorHex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AppearanceStatusText))]
    public partial string BackgroundColorHex { get; set; }

    [ObservableProperty]
    public partial bool IsAllAccounts { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNamedFolders))]
    [NotifyPropertyChangedFor(nameof(IsPickedFolders))]
    [NotifyPropertyChangedFor(nameof(IsAllFoldersNoteVisible))]
    public partial VirtualFolderSourceKindOption SelectedSourceKind { get; set; }

    [ObservableProperty]
    public partial string FolderNameMatch { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAllFoldersNoteVisible))]
    public partial bool IncludeJunkDeletedDrafts { get; set; }

    [ObservableProperty]
    public partial MailFilterMatchMode MatchMode { get; set; }

    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanSave { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew))]
    [NotifyPropertyChangedFor(nameof(IsExisting))]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    public partial bool HasMatchingFolders { get; set; }

    public bool IsNew => !IsEditing;
    public bool IsExisting => IsEditing;
    public WinoIconGlyph Glyph => AccountGroupIcons.GetGlyph(SelectedIcon);
    public bool IsNamedFolders => SelectedSourceKind?.Value == VirtualFolderSourceKind.NamedFolders;
    public bool IsPickedFolders => SelectedSourceKind?.Value == VirtualFolderSourceKind.PickedFolders;
    public bool IsAllFoldersNoteVisible => SelectedSourceKind?.Value == VirtualFolderSourceKind.AllFolders && !IncludeJunkDeletedDrafts;
    public bool HasNoConditions => Conditions.Count == 0;
    public bool HasNoPickedFolders => PickedFolders.Count == 0;

    public string AppearanceStatusText => string.IsNullOrWhiteSpace(TextColorHex) && string.IsNullOrWhiteSpace(BackgroundColorHex)
        ? Translator.VirtualFolderEditor_AppearanceDefault
        : Translator.VirtualFolderEditor_AppearanceCustom;

    public int SelectedMatchModeIndex
    {
        get => MatchMode == MailFilterMatchMode.Any ? 1 : 0;
        set
        {
            var mode = value == 1 ? MailFilterMatchMode.Any : MailFilterMatchMode.All;
            if (MatchMode != mode)
                MatchMode = mode;
        }
    }

    public ObservableCollection<VirtualFolderAccountOption> Accounts { get; } = [];
    public ObservableCollection<MailFilterConditionEditorItem> Conditions { get; } = [];
    public ObservableCollection<VirtualFolderPickedFolderItem> PickedFolders { get; } = [];
    public ObservableCollection<VirtualFolderMatchingFolderItem> MatchingFolders { get; } = [];

    public VirtualFolderSourceKindOption[] SourceKindOptions { get; } =
    [
        new(VirtualFolderSourceKind.Inbox, Translator.VirtualFolderEditor_SourceInbox),
        new(VirtualFolderSourceKind.Sent, Translator.VirtualFolderEditor_SourceSent),
        new(VirtualFolderSourceKind.Archive, Translator.VirtualFolderEditor_SourceArchive),
        new(VirtualFolderSourceKind.AllFolders, Translator.VirtualFolderEditor_SourceAllFolders),
        new(VirtualFolderSourceKind.NamedFolders, Translator.VirtualFolderEditor_SourceNamedFolders),
        new(VirtualFolderSourceKind.PickedFolders, Translator.VirtualFolderEditor_SourcePickedFolders)
    ];

    public VirtualFolderPresetOption[] Presets { get; } =
    [
        new(PresetInboxes, Translator.VirtualFolderEditor_PresetInboxes, Translator.VirtualFolderEditor_PresetInboxesDescription, WinoIconGlyph.Folder),
        new(PresetUnread, Translator.VirtualFolderEditor_PresetUnread, Translator.VirtualFolderEditor_PresetUnreadDescription, WinoIconGlyph.Mail),
        new(PresetFlagged, Translator.VirtualFolderEditor_PresetFlagged, Translator.VirtualFolderEditor_PresetFlaggedDescription, WinoIconGlyph.Flag),
        new(PresetPerson, Translator.VirtualFolderEditor_PresetPerson, Translator.VirtualFolderEditor_PresetPersonDescription, WinoIconGlyph.People),
        new(PresetCombine, Translator.VirtualFolderEditor_PresetCombine, Translator.VirtualFolderEditor_PresetCombineDescription, WinoIconGlyph.Folder),
        new(PresetAttachments, Translator.VirtualFolderEditor_PresetAttachments, Translator.VirtualFolderEditor_PresetAttachmentsDescription, WinoIconGlyph.Attachment)
    ];

    public MailFilterConditionFieldOption[] ConditionFields { get; } = VirtualFolderConditions.EditorFields
        .Select(field => new MailFilterConditionFieldOption(field, VirtualFolderConditions.GetFieldName(field)))
        .ToArray();

    public MailFilterConditionOperatorOption[] ConditionOperators { get; } =
    [
        new(MailFilterConditionOperator.Equals, Translator.MailFilterOperator_Equals),
        new(MailFilterConditionOperator.NotEquals, Translator.MailFilterOperator_NotEquals),
        new(MailFilterConditionOperator.Contains, Translator.MailFilterOperator_Contains),
        new(MailFilterConditionOperator.NotContains, Translator.MailFilterOperator_NotContains),
        new(MailFilterConditionOperator.StartsWith, Translator.MailFilterOperator_StartsWith),
        new(MailFilterConditionOperator.EndsWith, Translator.MailFilterOperator_EndsWith)
    ];

    public override async void OnNavigatedTo(NavigationMode mode, object? parameters)
    {
        base.OnNavigatedTo(mode, parameters);
        await LoadAsync(parameters);
    }

    public async Task LoadAsync(object parameter)
    {
        var context = parameter as VirtualFolderEditorNavigationParameter ?? new VirtualFolderEditorNavigationParameter(null, null);

        try
        {
            var accounts = (await _accountService.GetAccountsAsync().ConfigureAwait(false))
                .Where(account => account.IsMailAccessGranted)
                .ToList();
            var definition = context.VirtualFolderId is Guid id
                ? await _virtualFolderService.GetAsync(id).ConfigureAwait(false)
                : null;
            var accountNames = accounts.ToDictionary(account => account.Id, account => account.Name ?? account.Address ?? string.Empty);
            var pickedFolderIds = definition?.Sources.Where(source => source.FolderId != null).Select(source => source.FolderId.GetValueOrDefault()).ToList() ?? [];
            var existingFolderIds = pickedFolderIds.Count == 0
                ? new HashSet<Guid>()
                : (await _folderService.GetFoldersByIdsAsync(pickedFolderIds).ConfigureAwait(false)).Select(folder => folder.Id).ToHashSet();

            await ExecuteUIThread(() =>
            {
                _isLoading = true;
                try
                {
                    _editing = definition;
                    IsEditing = definition != null;

                    Accounts.Clear();
                    foreach (var account in accounts)
                    {
                        var option = new VirtualFolderAccountOption(account);
                        option.PropertyChanged += (_, args) =>
                        {
                            if (args.PropertyName == nameof(VirtualFolderAccountOption.IsChecked))
                                RefreshState();
                        };
                        Accounts.Add(option);
                    }

                    Conditions.Clear();
                    PickedFolders.Clear();
                    MatchingFolders.Clear();
                    HasMatchingFolders = false;

                    if (definition == null)
                    {
                        Name = string.Empty;
                        SelectedIcon = AccountGroupIcon.Folder;
                        TextColorHex = null;
                        BackgroundColorHex = null;
                        IncludeSubfolders = true;
                        IncludeJunkDeletedDrafts = false;
                        FolderNameMatch = string.Empty;
                        MatchMode = MailFilterMatchMode.All;
                        SelectedSourceKind = SourceKindOptions[0];

                        // A folder created from an account's folder page starts with that account only.
                        if (context.ContextAccountId is Guid contextAccountId && Accounts.Any(option => option.Id == contextAccountId))
                        {
                            IsAllAccounts = false;
                            foreach (var option in Accounts)
                                option.IsChecked = option.Id == contextAccountId;
                        }
                        else
                        {
                            IsAllAccounts = true;
                        }
                    }
                    else
                    {
                        var folder = definition.Folder;
                        Name = folder.Name;
                        SelectedIcon = AccountGroupIcons.Normalize(folder.Icon);
                        TextColorHex = folder.TextColorHex;
                        BackgroundColorHex = folder.BackgroundColorHex;
                        IsAllAccounts = folder.IsAllAccounts;
                        SelectedSourceKind = SourceKindOptions.FirstOrDefault(option => option.Value == folder.SourceKind) ?? SourceKindOptions[0];
                        FolderNameMatch = folder.FolderNameMatch ?? string.Empty;
                        IncludeSubfolders = folder.IncludeSubfolders;
                        IncludeJunkDeletedDrafts = folder.IncludeJunkDeletedDrafts;
                        MatchMode = folder.MatchMode;

                        var chosenAccountIds = definition.Sources.Where(source => source.FolderId == null).Select(source => source.AccountId).ToHashSet();
                        foreach (var option in Accounts)
                            option.IsChecked = chosenAccountIds.Contains(option.Id);

                        foreach (var source in definition.Sources.Where(source => source.FolderId != null))
                        {
                            PickedFolders.Add(new VirtualFolderPickedFolderItem(
                                source.AccountId,
                                source.FolderId.GetValueOrDefault(),
                                source.FolderName ?? string.Empty,
                                accountNames.GetValueOrDefault(source.AccountId) ?? string.Empty,
                                !existingFolderIds.Contains(source.FolderId.GetValueOrDefault())));
                        }

                        foreach (var condition in definition.Conditions.OrderBy(condition => condition.Order))
                            Conditions.Add(CreateConditionItem(condition.Field, condition.Operator, condition.Value));
                    }
                }
                finally
                {
                    _isLoading = false;
                }

                OnPropertyChanged(nameof(SelectedMatchModeIndex));
                OnPropertyChanged(nameof(HasNoPickedFolders));
                RefreshConjunctions();
                RefreshState();
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not load the virtual folder editor.");
        }
    }

    partial void OnNameChanged(string value) => RefreshState();
    partial void OnIsAllAccountsChanged(bool value) => RefreshState();
    partial void OnSelectedSourceKindChanged(VirtualFolderSourceKindOption value) => RefreshState();
    partial void OnFolderNameMatchChanged(string value) => RefreshState();

    partial void OnMatchModeChanged(MailFilterMatchMode value)
    {
        OnPropertyChanged(nameof(SelectedMatchModeIndex));
        RefreshConjunctions();
        RefreshState();
    }

    private void ConditionPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MailFilterConditionEditorItem.ConjunctionText) or nameof(MailFilterConditionEditorItem.ShowConjunction))
            return;

        RefreshState();
    }

    private void RefreshConjunctions()
    {
        var conjunction = MatchMode == MailFilterMatchMode.Any
            ? Translator.MailFilterEditor_ConjunctionOr
            : Translator.MailFilterEditor_ConjunctionAnd;

        for (var i = 0; i < Conditions.Count; i++)
        {
            Conditions[i].ShowConjunction = i > 0;
            Conditions[i].ConjunctionText = conjunction;
        }
    }

    private bool _hasAppliedPreset;

    private List<VirtualFolderAccountOption> ChosenAccounts => IsAllAccounts ? Accounts.ToList() : Accounts.Where(option => option.IsChecked).ToList();

    private void RefreshState()
    {
        if (_isLoading)
            return;

        var kind = SelectedSourceKind?.Value ?? VirtualFolderSourceKind.Inbox;

        CanSave = !string.IsNullOrWhiteSpace(Name)
                  && (IsAllAccounts || Accounts.Any(option => option.IsChecked))
                  && (kind != VirtualFolderSourceKind.NamedFolders || !string.IsNullOrWhiteSpace(FolderNameMatch))
                  && (kind != VirtualFolderSourceKind.PickedFolders || PickedFolders.Count > 0)
                  && !IsSaving;

        var isUntouched = IsNew && !_hasAppliedPreset && string.IsNullOrWhiteSpace(Name) && Conditions.Count == 0;
        SummaryText = isUntouched
            ? Translator.VirtualFolderEditor_EmptySummary
            : VirtualFolderConditions.GetSummary(BuildDefinition(), IsAllAccounts ? [] : ChosenAccounts.Select(option => option.Name).ToList());
    }

    public void ApplyPreset(VirtualFolderPresetOption preset)
    {
        if (preset == null || IsEditing)
            return;

        _hasAppliedPreset = true;
        _isLoading = true;
        try
        {
            Conditions.Clear();
            PickedFolders.Clear();
            IsAllAccounts = true;
            IncludeJunkDeletedDrafts = false;
            IncludeSubfolders = true;
            FolderNameMatch = string.Empty;
            MatchMode = MailFilterMatchMode.All;

            switch (preset.Key)
            {
                case PresetInboxes:
                    Name = Translator.VirtualFolderEditor_PresetInboxes;
                    SelectedIcon = AccountGroupIcon.Folder;
                    SelectedSourceKind = GetSourceKind(VirtualFolderSourceKind.Inbox);
                    break;
                case PresetUnread:
                    Name = Translator.VirtualFolderEditor_PresetUnread;
                    SelectedIcon = AccountGroupIcon.Mail;
                    SelectedSourceKind = GetSourceKind(VirtualFolderSourceKind.AllFolders);
                    Conditions.Add(CreateConditionItem(MailFilterConditionField.IsUnread, MailFilterConditionOperator.Equals, bool.TrueString));
                    break;
                case PresetFlagged:
                    Name = Translator.VirtualFolderEditor_PresetFlaggedName;
                    SelectedIcon = AccountGroupIcon.Flag;
                    SelectedSourceKind = GetSourceKind(VirtualFolderSourceKind.AllFolders);
                    Conditions.Add(CreateConditionItem(MailFilterConditionField.IsFlagged, MailFilterConditionOperator.Equals, bool.TrueString));
                    break;
                case PresetPerson:
                    Name = string.Empty;
                    SelectedIcon = AccountGroupIcon.People;
                    SelectedSourceKind = GetSourceKind(VirtualFolderSourceKind.Inbox);
                    Conditions.Add(CreateConditionItem(MailFilterConditionField.FromAddress, MailFilterConditionOperator.Equals, string.Empty));
                    break;
                case PresetCombine:
                    Name = string.Empty;
                    SelectedIcon = AccountGroupIcon.Folder;
                    SelectedSourceKind = GetSourceKind(VirtualFolderSourceKind.NamedFolders);
                    break;
                case PresetAttachments:
                    Name = Translator.VirtualFolderEditor_PresetAttachments;
                    SelectedIcon = AccountGroupIcon.Attachment;
                    SelectedSourceKind = GetSourceKind(VirtualFolderSourceKind.AllFolders);
                    Conditions.Add(CreateConditionItem(MailFilterConditionField.HasAttachments, MailFilterConditionOperator.Equals, bool.TrueString));
                    Conditions.Add(CreateConditionItem(MailFilterConditionField.Received, MailFilterConditionOperator.Equals, VirtualFolderConditions.Last30Days));
                    break;
            }
        }
        finally
        {
            _isLoading = false;
        }

        OnPropertyChanged(nameof(HasNoPickedFolders));
        RefreshConjunctions();
        RefreshState();
    }

    private VirtualFolderSourceKindOption GetSourceKind(VirtualFolderSourceKind kind)
        => SourceKindOptions.First(option => option.Value == kind);

    private MailFilterConditionEditorItem CreateConditionItem(MailFilterConditionField field, MailFilterConditionOperator conditionOperator, string value)
    {
        var item = new MailFilterConditionEditorItem
        {
            FieldOptions = ConditionFields,
            OperatorOptions = ConditionOperators,
            UsesVirtualFolderDefaults = true,
            SelectedField = ConditionFields.FirstOrDefault(option => option.Value == field) ?? ConditionFields[0],
            SelectedOperator = ConditionOperators.FirstOrDefault(option => option.Value == conditionOperator) ?? ConditionOperators[0],
            Value = value ?? string.Empty
        };

        if (item.IsChoiceField)
        {
            item.SelectedChoice = item.ChoiceOptions.FirstOrDefault(choice => string.Equals(choice.Value, value, StringComparison.OrdinalIgnoreCase))
                                  ?? item.ChoiceOptions.FirstOrDefault();
        }

        return item;
    }

    public void AddCondition()
        => Conditions.Add(CreateConditionItem(MailFilterConditionField.Subject, MailFilterConditionOperator.Contains, string.Empty));

    public void RemoveCondition(MailFilterConditionEditorItem item)
    {
        if (item != null)
            Conditions.Remove(item);
    }

    public void RemovePickedFolder(VirtualFolderPickedFolderItem item)
    {
        if (item == null)
            return;

        PickedFolders.Remove(item);
        OnPropertyChanged(nameof(HasNoPickedFolders));
        RefreshState();
    }

    /// <summary>Asks for one folder in each chosen account; a cancelled account adds nothing.</summary>
    public async Task PickFoldersAsync()
    {
        foreach (var account in ChosenAccounts)
        {
            var folder = await _dialogService.PickFolderAsync(account.Id, PickFolderReason.Any, _folderService, string.Format(Translator.VirtualFolderEditor_PickFolderTitle, account.Name));

            if (folder == null || PickedFolders.Any(item => item.FolderId == folder.Id))
                continue;

            PickedFolders.Add(new VirtualFolderPickedFolderItem(account.Id, folder.Id, folder.ResolvedDisplayName, account.Name));
        }

        OnPropertyChanged(nameof(HasNoPickedFolders));
        RefreshState();
    }

    /// <summary>The folders "Folders named…" matches now in the chosen accounts, for the hint.</summary>
    public async Task LoadMatchingFoldersAsync()
    {
        if (!IsNamedFolders || string.IsNullOrWhiteSpace(FolderNameMatch))
        {
            MatchingFolders.Clear();
            HasMatchingFolders = false;
            return;
        }

        try
        {
            var definition = BuildDefinition();
            var resolution = await _virtualFolderService.ResolveAsync(definition);
            var accountNames = Accounts.ToDictionary(option => option.Id, option => option.Name);

            var paths = new Dictionary<Guid, Dictionary<string, MailItemFolder>>();
            foreach (var accountId in resolution.Folders.Select(folder => folder.MailAccountId).Distinct())
            {
                var accountFolders = await _folderService.GetFoldersAsync(accountId);
                paths[accountId] = accountFolders
                    .Where(folder => !string.IsNullOrEmpty(folder.RemoteFolderId))
                    .GroupBy(folder => folder.RemoteFolderId)
                    .ToDictionary(group => group.Key, group => group.First());
            }

            MatchingFolders.Clear();

            foreach (var folder in resolution.Folders)
                MatchingFolders.Add(new VirtualFolderMatchingFolderItem(
                    accountNames.GetValueOrDefault(folder.MailAccountId) ?? string.Empty,
                    GetFolderPath(folder, paths.GetValueOrDefault(folder.MailAccountId))));

            HasMatchingFolders = MatchingFolders.Count > 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not list the folders a virtual folder matches by name.");
        }
    }

    /// <summary>"Billing / Invoices": a subfolder found by name is shown under its parents.</summary>
    private static string GetFolderPath(MailItemFolder folder, Dictionary<string, MailItemFolder>? byRemoteId)
    {
        var names = new List<string> { folder.ResolvedDisplayName };
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var parentId = folder.ParentRemoteFolderId;

        while (byRemoteId != null &&
               !string.IsNullOrEmpty(parentId) &&
               visited.Add(parentId) &&
               byRemoteId.TryGetValue(parentId, out var parent))
        {
            names.Insert(0, parent.ResolvedDisplayName);
            parentId = parent.ParentRemoteFolderId;
        }

        return string.Join(" / ", names);
    }

    public async Task ChooseIconAndColorsAsync()
    {
        var appearance = await _dialogService.ShowVirtualFolderAppearanceDialogAsync(new VirtualFolderAppearance(SelectedIcon, TextColorHex, BackgroundColorHex), Name);

        if (appearance == null)
            return;

        SelectedIcon = appearance.Icon;
        TextColorHex = appearance.TextColorHex;
        BackgroundColorHex = appearance.BackgroundColorHex;
    }

    private VirtualFolderDefinition BuildDefinition()
    {
        var id = _editing?.Folder.Id ?? Guid.Empty;
        var kind = SelectedSourceKind?.Value ?? VirtualFolderSourceKind.Inbox;

        var folder = new VirtualFolder
        {
            Id = id,
            Name = Name?.Trim() ?? string.Empty,
            Icon = SelectedIcon,
            TextColorHex = string.IsNullOrWhiteSpace(TextColorHex) ? null : TextColorHex,
            BackgroundColorHex = string.IsNullOrWhiteSpace(BackgroundColorHex) ? null : BackgroundColorHex,
            Order = _editing?.Folder.Order ?? 0,
            IsAllAccounts = IsAllAccounts,
            SourceKind = kind,
            FolderNameMatch = kind == VirtualFolderSourceKind.NamedFolders ? FolderNameMatch?.Trim() : null,
            IncludeSubfolders = IncludeSubfolders,
            IncludeJunkDeletedDrafts = IncludeJunkDeletedDrafts,
            MatchMode = MatchMode
        };

        var conditions = Conditions
            .Where(item => item.SelectedField != null && item.SelectedOperator != null)
            .Select((item, index) => new VirtualFolderCondition
            {
                Id = Guid.NewGuid(),
                VirtualFolderId = id,
                Order = index,
                Field = item.SelectedField.Value,
                Operator = item.SelectedOperator.Value,
                Value = item.Value?.Trim() ?? string.Empty
            })
            .ToList();

        var sources = new List<VirtualFolderSource>();

        if (!IsAllAccounts)
        {
            sources.AddRange(Accounts.Where(option => option.IsChecked).Select(option => new VirtualFolderSource
            {
                Id = Guid.NewGuid(),
                VirtualFolderId = id,
                AccountId = option.Id
            }));
        }

        if (kind == VirtualFolderSourceKind.PickedFolders)
        {
            sources.AddRange(PickedFolders.Select(item => new VirtualFolderSource
            {
                Id = Guid.NewGuid(),
                VirtualFolderId = id,
                AccountId = item.AccountId,
                FolderId = item.FolderId,
                FolderName = item.FolderName
            }));
        }

        return new VirtualFolderDefinition(folder, conditions, sources, _editing?.AccountStates ?? []);
    }

    public async Task SaveAsync()
    {
        if (!CanSave || IsSaving)
            return;

        if (Conditions.Any(item => item.IsTextField && string.IsNullOrWhiteSpace(item.Value)))
        {
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, Translator.VirtualFolderEditor_ValueRequired, InfoBarMessageType.Warning);
            return;
        }

        var definition = BuildDefinition();

        IsSaving = true;
        try
        {
            await _virtualFolderService.SaveAsync(definition);
            NavigationService.GoBack();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not save virtual folder {VirtualFolderId}.", definition.Folder.Id);
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
        finally
        {
            IsSaving = false;
            RefreshState();
        }
    }

    public async Task DeleteAsync()
    {
        if (_editing == null)
            return;

        var confirmed = await _dialogService.ShowConfirmationDialogAsync(
            string.Format(Translator.VirtualFolders_DeleteMessage, _editing.Folder.Name),
            Translator.VirtualFolders_DeleteTitle,
            Translator.Buttons_Delete);

        if (!confirmed)
            return;

        try
        {
            await _virtualFolderService.DeleteAsync(_editing.Folder.Id);
            NavigationService.GoBack();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not delete virtual folder {VirtualFolderId}.", _editing.Folder.Id);
            _dialogService.InfoBarMessage(Translator.GeneralTitle_Error, ex.Message, InfoBarMessageType.Error);
        }
    }

    public void Cancel() => NavigationService.GoBack();
}

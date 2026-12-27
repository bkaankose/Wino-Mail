#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Exceptions;
using Wino.Core.Domain.Extensions;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models.MailFileImport;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// State of the mail file import dialog: reads the file, then offers its folders, the receiving account and the name
/// of the folder above the imported ones. Call <see cref="LoadAsync"/> on the UI thread.
/// </summary>
public sealed partial class MailFileImportDialogModel : ObservableObject
{
    private readonly IMailFileImportService _importService;
    private readonly string _filePath;

    public MailFileImportDialogModel(IMailFileImportService importService, string filePath)
    {
        _importService = importService ?? throw new ArgumentNullException(nameof(importService));
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        RootFolderName = Path.GetFileNameWithoutExtension(filePath);
    }

    public ObservableCollection<MailFileImportFolderItem> Folders { get; } = [];

    public ObservableCollection<MailFileImportAccountItem> Accounts { get; } = [];

    [ObservableProperty]
    public partial bool IsReading { get; set; }

    [ObservableProperty]
    public partial bool IsReady { get; set; }

    /// <summary>Why nothing can be imported: the file, its content or the accounts.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = string.Empty;

    public bool HasError => ErrorMessage.Length > 0;

    [ObservableProperty]
    public partial MailFileImportAccountItem? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string RootFolderName { get; set; }

    [ObservableProperty]
    public partial string SelectedCountText { get; set; } = string.Empty;

    /// <summary>Set when the account does not download mail as old as the picked folders hold.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRangeNotice))]
    public partial string RangeNotice { get; set; } = string.Empty;

    public bool HasRangeNotice => RangeNotice.Length > 0;

    [ObservableProperty]
    public partial bool HasOtherItems { get; set; }

    [ObservableProperty]
    public partial bool CanImport { get; set; }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        IsReading = true;

        try
        {
            var content = await _importService.ReadContentAsync(_filePath, cancellationToken);
            var accounts = await _importService.GetTargetAccountsAsync();

            if (cancellationToken.IsCancellationRequested)
                return;

            foreach (var folder in content.Folders)
                AddFolder(folder, null, 0);

            if (Folders.Count == 0)
            {
                ErrorMessage = Translator.MailFileImport_NoMail;
                return;
            }

            foreach (var account in accounts)
                Accounts.Add(new MailFileImportAccountItem(account));

            if (Accounts.Count == 0)
            {
                ErrorMessage = Translator.MailFileImport_NoAccounts;
                return;
            }

            HasOtherItems = content.OtherItemCount > 0;
            SelectedAccount = Accounts[0];
            IsReady = true;
            Update();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (MailFileImportFileException ex)
        {
            ErrorMessage = ex.Error == MailFileImportFileError.InUse ? Translator.MailFileImport_FileInUse : Translator.MailFileImport_FileUnreadable;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Preparing the mail file import failed.");
            ErrorMessage = Translator.MailFileImport_FileUnreadable;
        }
        finally
        {
            IsReading = false;
        }
    }

    public MailFileImportRequest? CreateRequest()
        => CanImport && SelectedAccount is { } account
            ? new MailFileImportRequest(_filePath, GetPickedFolders().Select(folder => folder.Id).ToList(), account.Account.Id, RootFolderName.Trim())
            : null;

    partial void OnSelectedAccountChanged(MailFileImportAccountItem? value) => Update();

    partial void OnRootFolderNameChanged(string value) => Update();

    private void AddFolder(MailFileImportFolder folder, MailFileImportFolderItem? parent, int depth)
    {
        if (!HasMail(folder))
            return;

        // Deleted mail is offered, but nobody expects it to come along.
        var item = new MailFileImportFolderItem(folder, depth, isSelected: !folder.IsDeletedItems && parent?.IsSelected != false);
        item.PropertyChanged += FolderPropertyChanged;
        Folders.Add(item);
        parent?.Children.Add(item);

        foreach (var child in folder.Children)
            AddFolder(child, item, depth + 1);
    }

    private static bool HasMail(MailFileImportFolder folder) => folder.MailCount > 0 || folder.Children.Any(HasMail);

    private IEnumerable<MailFileImportFolder> GetPickedFolders()
        => Folders.Where(item => item.IsSelected && item.Folder.MailCount > 0).Select(item => item.Folder);

    private void FolderPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MailFileImportFolderItem.IsSelected))
            Update();
    }

    private void Update()
    {
        if (!IsReady)
            return;

        var picked = GetPickedFolders().ToList();
        SelectedCountText = string.Format(Translator.MailFileImport_SelectedCount, picked.Sum(folder => folder.MailCount).ToString("N0"));
        CanImport = picked.Count > 0 && SelectedAccount != null && !string.IsNullOrWhiteSpace(RootFolderName);

        var account = SelectedAccount?.Account;
        var cutoff = account?.GetMailSynchronizationCutoffUtc(account.InitialSynchronizationRange);

        RangeNotice = cutoff is { } cutoffUtc && picked.Any(folder => folder.OldestMailUtc < cutoffUtc)
            ? string.Format(Translator.MailFileImport_RangeNotice, account!.Name, cutoffUtc.ToLocalTime().ToString("d"))
            : string.Empty;
    }
}

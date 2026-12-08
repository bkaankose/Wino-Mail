using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels.Data;

/// <summary>A choice of the editor's Folders list.</summary>
public sealed record VirtualFolderSourceKindOption(VirtualFolderSourceKind Value, string DisplayName)
{
    public override string ToString() => DisplayName;
}

/// <summary>A starting point of a new virtual folder.</summary>
public sealed record VirtualFolderPresetOption(string Key, string Title, string Description, WinoIconGlyph Glyph);

/// <summary>An account the editor can search.</summary>
public sealed partial class VirtualFolderAccountOption : ObservableObject
{
    public VirtualFolderAccountOption(MailAccount account)
    {
        Account = account;
    }

    public MailAccount Account { get; }

    public Guid Id => Account.Id;

    public string Name => Account.Name ?? Account.Address ?? string.Empty;

    public string Address => Account.Address ?? string.Empty;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    public override string ToString() => Name;
}

/// <summary>A folder picked for "Pick folders…", stored with its name at pick time.</summary>
/// <remarks><paramref name="IsMissing"/>: the folder was deleted or renamed since it was picked.</remarks>
public sealed record VirtualFolderPickedFolderItem(Guid AccountId, Guid FolderId, string FolderName, string AccountName, bool IsMissing = false)
{
    public string DisplayText => IsMissing
        ? string.Format(Translator.VirtualFolderEditor_PickedFolderMissing, FolderName, AccountName)
        : $"{FolderName} · {AccountName}";

    public override string ToString() => DisplayText;
}

/// <summary>A folder that "Folders named…" matches now, for the hint flyout.</summary>
public sealed record VirtualFolderMatchingFolderItem(string AccountName, string FolderName)
{
    public override string ToString() => $"{AccountName}: {FolderName}";
}

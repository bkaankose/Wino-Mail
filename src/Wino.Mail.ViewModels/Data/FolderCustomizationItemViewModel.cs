using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Core.Domain.Presentation;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// A row on the Folder Customization page: a real folder of the account, or a virtual folder.
/// A virtual folder placed in the account's folder list has a row in Pinned and a dimmed row in the Virtual folders section.
/// </summary>
public partial class FolderCustomizationItemViewModel : ObservableObject
{
    public MailItemFolder? Folder { get; }

    public VirtualFolderDefinition? VirtualFolder { get; }

    [ObservableProperty]
    public partial bool IsHidden { get; set; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    /// <summary>The list is flat, so a shared folder carries its owner's name.</summary>
    public string FolderName => Folder?.QualifiedDisplayName ?? VirtualFolder?.Folder.Name ?? string.Empty;
    public bool IsSystemFolder => Folder?.IsSystemFolder ?? false;
    public SpecialFolderType SpecialFolderType => Folder?.SpecialFolderType ?? SpecialFolderType.Other;
    public MailFolderScope Scope => Folder?.Scope ?? MailFolderScope.Personal;
    public bool IsContainer => Folder?.IsContainer ?? false;
    public bool IsSharedOwnerNode => Folder?.IsSharedOwnerNode ?? false;
    public bool IsInSharedMailbox => Folder?.IsInSharedMailbox ?? false;
    public SpecialFolderType RoleInMailbox => Folder?.RoleInMailbox ?? SpecialFolderType.Other;

    public WinoIconGlyph Glyph => VirtualFolder != null
        ? AccountGroupIcons.GetGlyph(VirtualFolder.Folder.Icon)
        : Folder != null ? SpecialFolderGlyphs.GetGlyphOrFolder(Folder) : WinoIconGlyph.Folder;

    /// <summary>A level of a shared tree can only be hidden, which hides everything below it.</summary>
    public bool CanPinAndRename => Folder is { IsContainer: false };

    /// <summary>A shared mailbox added to the account is the one level of a shared tree that moves between the top of the folder list and More.</summary>
    public bool CanPin => Folder != null && (CanPinAndRename || Folder.IsSharedMailboxContainer);

    /// <summary>A local color is offered where the server does not own folder colors, and not for a level of a shared tree.</summary>
    public bool CanChangeColor { get; }

    public string? BackgroundColorHex => Folder != null ? Folder.BackgroundColorHex : VirtualFolder?.Folder.BackgroundColorHex;

    public string? TextColorHex => Folder != null ? Folder.TextColorHex : VirtualFolder?.Folder.TextColorHex;

    public bool HasColor => !string.IsNullOrEmpty(BackgroundColorHex) || (IsVirtual && !string.IsNullOrEmpty(TextColorHex));

    public string ColorAutomationName => string.Format(Translator.FolderCustomization_ColorAutomationName, FolderName);

    public bool IsVirtual => VirtualFolder != null;

    public Guid VirtualFolderId => VirtualFolder?.Folder.Id ?? Guid.Empty;

    public string Summary { get; } = string.Empty;

    /// <summary>The row of a virtual folder placed in the account's folder list, inside Pinned.</summary>
    public bool IsPlacedRow { get; }

    /// <summary>Whether the virtual folder sits in this account's folder list instead of the shared block.</summary>
    public bool IsInAccountList { get; }

    public bool DrawsFromAccount { get; }

    /// <summary>Why a row of the Virtual folders section is dimmed; empty when it is not.</summary>
    public string StateTag => !IsVirtual || IsPlacedRow
        ? string.Empty
        : IsInAccountList
            ? Translator.FolderCustomization_VirtualStateInAccountList
            : DrawsFromAccount ? string.Empty : Translator.FolderCustomization_VirtualStateNotInAccount;

    public bool HasStateTag => StateTag.Length > 0;

    public bool IsDimmed => HasStateTag;

    /// <summary>Rows of the Virtual folders section offer the account actions only when the folder sits in the shared block and draws from the account.</summary>
    public bool HasVirtualBlockActions => IsVirtual && !IsPlacedRow && !IsInAccountList && DrawsFromAccount;

    public bool CanEditVirtualFolder => IsVirtual && !IsPlacedRow && !IsInAccountList;

    public bool IsRealFolder => !IsVirtual;

    public string MoveUpAutomationName => string.Format(Translator.VirtualFolders_MoveUpAutomationName, FolderName);
    public string MoveDownAutomationName => string.Format(Translator.VirtualFolders_MoveDownAutomationName, FolderName);
    public string EditAutomationName => string.Format(Translator.VirtualFolders_EditAutomationName, FolderName);

    public FolderCustomizationItemViewModel(MailItemFolder folder, bool canChangeColor = false)
    {
        Folder = folder;
        IsHidden = folder.IsHidden;
        CanChangeColor = canChangeColor && !folder.IsContainer;
    }

    public FolderCustomizationItemViewModel(VirtualFolderDefinition virtualFolder, string summary, Guid accountId, bool isPlacedRow)
    {
        VirtualFolder = virtualFolder;
        Summary = summary;
        IsPlacedRow = isPlacedRow;

        var state = virtualFolder.GetAccountState(accountId);
        IsHidden = state?.IsHidden ?? false;
        IsInAccountList = state?.IsInFolderList ?? false;
        DrawsFromAccount = virtualFolder.DrawsFrom(accountId);
    }

    public void NotifyFolderNameChanged()
    {
        OnPropertyChanged(nameof(FolderName));
        OnPropertyChanged(nameof(ColorAutomationName));
    }

    public void NotifyColorChanged()
    {
        OnPropertyChanged(nameof(BackgroundColorHex));
        OnPropertyChanged(nameof(TextColorHex));
        OnPropertyChanged(nameof(HasColor));
    }

    // List rows without an explicit automation name are announced by ToString(), which was the type name.
    public override string ToString() => FolderName;
}

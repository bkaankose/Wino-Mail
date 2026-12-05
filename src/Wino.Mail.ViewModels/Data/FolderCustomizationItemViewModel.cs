using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Mail;
using Wino.Core.Domain.Enums;

namespace Wino.Mail.ViewModels.Data;

/// <summary>
/// Per-folder row shown on the Folder Customization page. Wraps the underlying
/// <see cref="MailItemFolder"/> entity and exposes observable flags for binding.
/// </summary>
public partial class FolderCustomizationItemViewModel : ObservableObject
{
    public MailItemFolder Folder { get; }

    [ObservableProperty]
    public partial bool IsHidden { get; set; }

    /// <summary>The list is flat, so a shared folder carries its owner's name.</summary>
    public string FolderName => Folder.QualifiedDisplayName;
    public bool IsSystemFolder => Folder.IsSystemFolder;
    public SpecialFolderType SpecialFolderType => Folder.SpecialFolderType;
    public MailFolderScope Scope => Folder.Scope;
    public bool IsContainer => Folder.IsContainer;
    public bool IsSharedOwnerNode => Folder.IsSharedOwnerNode;
    public bool IsInSharedMailbox => Folder.IsInSharedMailbox;
    public SpecialFolderType RoleInMailbox => Folder.RoleInMailbox;

    /// <summary>A level of a shared tree can only be hidden, which hides everything below it.</summary>
    public bool CanPinAndRename => !Folder.IsContainer;

    /// <summary>A shared mailbox added to the account is the one level of a shared tree that moves between the top of the folder list and More.</summary>
    public bool CanPin => CanPinAndRename || Folder.IsSharedMailboxContainer;

    /// <summary>A local color is offered where the server does not own folder colors, and not for a level of a shared tree.</summary>
    public bool CanChangeColor { get; }

    public string BackgroundColorHex => Folder.BackgroundColorHex;

    public string TextColorHex => Folder.TextColorHex;

    public bool HasColor => !string.IsNullOrEmpty(Folder.BackgroundColorHex);

    public string ColorAutomationName => string.Format(Translator.FolderCustomization_ColorAutomationName, FolderName);

    public FolderCustomizationItemViewModel(MailItemFolder folder, bool canChangeColor = false)
    {
        Folder = folder;
        IsHidden = folder.IsHidden;
        CanChangeColor = canChangeColor && !folder.IsContainer;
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

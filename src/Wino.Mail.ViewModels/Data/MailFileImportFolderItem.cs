#nullable enable
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Models.MailFileImport;

namespace Wino.Mail.ViewModels.Data;

/// <summary>One folder row of the mail file import dialog. The rows are one flat list in tree order.</summary>
public sealed partial class MailFileImportFolderItem : ObservableObject
{
    public MailFileImportFolderItem(MailFileImportFolder folder, int depth, bool isSelected)
    {
        Folder = folder;
        Depth = depth;
        IsSelected = isSelected;
    }

    public MailFileImportFolder Folder { get; }

    public int Depth { get; }

    public List<MailFileImportFolderItem> Children { get; } = [];

    /// <summary>Picking a folder picks the folders in it too; each of them can still be changed alone.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public string Name => Folder.Name;

    public string MailCountText => Folder.MailCount.ToString("N0");

    public override string ToString() => $"{Name}, {MailCountText}";

    partial void OnIsSelectedChanged(bool value)
    {
        foreach (var child in Children)
            child.IsSelected = value;
    }
}

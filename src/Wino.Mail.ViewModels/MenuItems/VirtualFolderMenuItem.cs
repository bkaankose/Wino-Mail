using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;
using Wino.Mail.ViewModels.MenuItems.Contracts;

namespace Wino.Mail.ViewModels.MenuItems;

/// <summary>
/// A saved search over folders of one or more accounts. Its folders are resolved again whenever it is shown or opened,
/// so it is never a move target and never takes part in lookups by real folder id.
/// </summary>
public sealed partial class VirtualFolderMenuItem : MenuItemBase, IBaseFolderMenuItem
{
    private IReadOnlyList<IMailItemFolder> _handlingFolders = [];

    [ObservableProperty]
    public partial int UnreadItemCount { get; set; }

    public VirtualFolderMenuItem(VirtualFolderDefinition definition, VirtualFolderResolution resolution, IMenuItem? parentMenuItem = null)
        : base(definition.Folder.Id, parentMenuItem)
    {
        Definition = definition;
        ApplyResolution(resolution);
    }

    public VirtualFolderDefinition Definition { get; }
    public VirtualFolderQuery Query { get; private set; } = null!;
    public IReadOnlyList<Guid> AccountIds { get; private set; } = [];
    public IReadOnlyList<VirtualFolderMissingSource> MissingSources { get; private set; } = [];

    public Guid VirtualFolderId => Definition.Folder.Id;
    public string FolderName => Definition.Folder.Name ?? string.Empty;
    public WinoIconGlyph IconGlyph => AccountGroupIcons.GetGlyph(Definition.Folder.Icon);
    public string? TextColorHex => Definition.Folder.TextColorHex;
    public string? BackgroundColorHex => Definition.Folder.BackgroundColorHex;
    public bool HasTextColor => !string.IsNullOrWhiteSpace(TextColorHex);
    public bool HasBackgroundColor => !string.IsNullOrWhiteSpace(BackgroundColorHex);
    public bool HasColors => HasTextColor || HasBackgroundColor;
    public bool IsSynchronizationEnabled => true;
    public SpecialFolderType SpecialFolderType => SpecialFolderType.Other;
    public IEnumerable<IMailItemFolder> HandlingFolders => _handlingFolders;
    public ObservableCollection<IMenuItem> SubMenuItems { get; } = [];
    public bool IsMoveTarget => false;
    public bool IsSelectable => true;
    public bool IsSticky => false;
    public bool IsSystemFolder => false;
    public bool ShowUnreadCount => true;
    public string AssignedAccountName => string.Empty;

    /// <summary>Whether the searched folders span more than one account or folder; the mail list then labels each row.</summary>
    public bool SpansSeveralFolders => _handlingFolders.Count > 1;
    public bool SpansSeveralAccounts => _handlingFolders.Select(folder => folder.MailAccountId).Distinct().Skip(1).Any();

    public void ApplyResolution(VirtualFolderResolution resolution)
    {
        _handlingFolders = resolution.Folders.Cast<IMailItemFolder>().ToList();
        AccountIds = resolution.AccountIds;
        MissingSources = resolution.MissingSources;
        Query = Definition.CreateQuery(resolution.AccountIds);

        OnPropertyChanged(nameof(HandlingFolders));
        OnPropertyChanged(nameof(MissingSources));
    }

    public void UpdateFolder(IMailItemFolder folder)
    {
    }
}

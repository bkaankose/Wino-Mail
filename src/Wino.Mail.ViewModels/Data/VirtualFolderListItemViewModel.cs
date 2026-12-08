using System;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Accounts;
using Wino.Core.Domain.Models.Folders;

namespace Wino.Mail.ViewModels.Data;

/// <summary>A virtual folder on the Settings › Virtual folders page.</summary>
public sealed partial class VirtualFolderListItemViewModel : ObservableObject
{
    public VirtualFolderListItemViewModel(VirtualFolderDefinition definition, string summary)
    {
        Definition = definition;
        Summary = summary;
    }

    public VirtualFolderDefinition Definition { get; }

    public Guid Id => Definition.Folder.Id;
    public string Name => Definition.Folder.Name;
    public string Summary { get; }
    public WinoIconGlyph Glyph => AccountGroupIcons.GetGlyph(Definition.Folder.Icon);
    public string TextColorHex => Definition.Folder.TextColorHex;
    public string BackgroundColorHex => Definition.Folder.BackgroundColorHex;
    public bool HasColors => !string.IsNullOrWhiteSpace(TextColorHex) || !string.IsNullOrWhiteSpace(BackgroundColorHex);

    [ObservableProperty]
    public partial bool CanMoveUp { get; set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; set; }

    public string MoveUpAutomationName => string.Format(Translator.VirtualFolders_MoveUpAutomationName, Name);
    public string MoveDownAutomationName => string.Format(Translator.VirtualFolders_MoveDownAutomationName, Name);
    public string EditAutomationName => string.Format(Translator.VirtualFolders_EditAutomationName, Name);
    public string DeleteAutomationName => string.Format(Translator.VirtualFolders_DeleteAutomationName, Name);

    public override string ToString() => Name;
}

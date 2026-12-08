#nullable enable

using Wino.Core.Domain;
using Wino.Core.Domain.Entities.Shared;
using Wino.Mail.ViewModels.Data;

namespace Wino.Mail.WinUI.Models;

/// <summary>One tile of the virtual folder editor's account picker: "All accounts" (no option) or one account.</summary>
public sealed partial class VirtualFolderAccountChoice
{
    private VirtualFolderAccountChoice(VirtualFolderAccountOption? option)
    {
        Option = option;
    }

    public static VirtualFolderAccountChoice AllAccounts { get; } = new(null);

    public static VirtualFolderAccountChoice For(VirtualFolderAccountOption option) => new(option);

    public VirtualFolderAccountOption? Option { get; }

    public bool IsAllAccounts => Option is null;

    public bool IsAccount => Option is not null;

    public MailAccount? Account => Option?.Account;

    public string Name => Option?.Name ?? Translator.VirtualFolderEditor_AllAccounts;

    public string Address => Option?.Address ?? string.Empty;

    public string AutomationName => Option is null || string.IsNullOrEmpty(Option.Address) || Option.Address == Option.Name
        ? Name
        : $"{Name}, {Option.Address}";
}

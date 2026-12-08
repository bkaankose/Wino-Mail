namespace Wino.Core.Domain.Enums;

/// <summary>
/// How the Mail navigation pane shows accounts and their folders. Stored in preferences: append new values, never reorder.
/// </summary>
public enum MailFolderNavigationStyle
{
    /// <summary>Selecting an account shows its folders below the accounts.</summary>
    OneAccount = 0,

    /// <summary>Every account expands to show its folders in one list.</summary>
    Tree = 1,
}

namespace Wino.Core.Domain.Enums;

/// <summary>
/// Which folders of a mail account synchronize, including folders the server creates later.
/// </summary>
public enum FolderSynchronizationMode
{
    SystemFolders = 0,
    AllFolders = 1
}

namespace Wino.Core.Domain.Enums;

/// <summary>Which folders of a virtual folder's accounts it searches. Stored as int; append only.</summary>
public enum VirtualFolderSourceKind
{
    Inbox,
    Sent,
    Archive,
    AllFolders,
    NamedFolders,
    PickedFolders
}

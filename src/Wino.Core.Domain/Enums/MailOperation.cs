namespace Wino.Core.Domain.Enums;

// Synchronizer requests.
public enum MailSynchronizerOperation
{
    MarkRead,
    Move,
    Delete, // Hard delete.
    CreateDraft,
    Send,
    ChangeFlag,
    ChangeJunkState,
    AlwaysMoveTo,
    MoveToFocused,
    Archive,
    UpdateCategories,
    SendReadReceipt,
    CancelScheduledSend,
    SendUnsubscribeMail,
}

public enum FolderSynchronizerOperation
{
    RenameFolder,
    EmptyFolder,
    MarkFolderRead,
    DeleteFolder,
    CreateSubFolder,
    CreateRootFolder,
    MoveFolder,
}

public enum CalendarSynchronizerOperation
{
    CreateEvent,
    UpdateEvent,
    ChangeStartAndEndDate,
    DeleteEvent,
    AcceptEvent,
    DeclineEvent,
    TentativeEvent,
}

public enum CategorySynchronizerOperation
{
    CreateCategory,
    UpdateCategory,
    DeleteCategory,
}

// UI requests
public enum MailOperation
{
    None,
    Archive,
    UnArchive,
    SoftDelete,
    HardDelete,
    Move,
    MoveToJunk,
    MoveToFocused,
    MoveToOther,
    AlwaysMoveToOther,
    AlwaysMoveToFocused,
    SetFlag,
    ClearFlag,
    MarkAsRead,
    MarkAsUnread,
    MarkAsNotJunk,
    Seperator,
    Ignore,
    Reply,
    ReplyAll,
    Zoom,
    SaveAs,
    SaveAsPdf,
    SaveAsEml,
    Find,
    Forward,
    DarkEditor,
    LightEditor,
    Print,
    ViewMessageSource,
    DiscardLocalDraft,
    Navigate, // For toast activation
    RetryDraftUpload,
    CreateTask,
    CreateEvent,
    Snooze,
    Unsnooze,
    StopIgnoring,
    BlockSender,
    UnblockSender,
    FollowUp,
    CancelFollowUp,
    ReadAloud,
    StopReadAloud
}

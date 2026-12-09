namespace Wino.Core.Domain.Enums;

public enum MimeBackfillState
{
    Disabled,
    WaitingForInitialSync,
    Running,
    Paused,
    Completed
}

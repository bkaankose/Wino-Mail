namespace Wino.Core.Domain.Enums;

public enum MailSnoozeKind
{
    Snooze = 0,

    /// <summary>A sent message got no reply by its reminder time; the row is created already due.</summary>
    FollowUp = 1
}

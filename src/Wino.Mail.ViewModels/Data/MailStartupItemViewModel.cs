using System;

namespace Wino.Mail.ViewModels.Data;

/// <summary>An account, a combined group or a virtual folder that Mail can open at startup.</summary>
public sealed class MailStartupItemViewModel(Guid entityId, string title)
{
    public Guid EntityId { get; } = entityId;

    public string Title { get; } = title;
}

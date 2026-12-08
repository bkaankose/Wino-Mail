namespace Wino.Core.Domain.Messaging.UI;

/// <summary>A virtual folder was created, changed, reordered, placed, hidden or deleted.</summary>
public record VirtualFoldersChanged : UIMessageBase<VirtualFoldersChanged>;

namespace Wino.Core.Domain.Messaging.Client.Shell;

/// <summary>
/// Closes a shown or queued <see cref="InfoBarMessageRequested"/> whose <see cref="InfoBarMessageRequested.CloseKey"/>
/// is <paramref name="CloseKey"/>. A head without a keyed message bar ignores it.
/// </summary>
public record InfoBarCloseRequested(string CloseKey);

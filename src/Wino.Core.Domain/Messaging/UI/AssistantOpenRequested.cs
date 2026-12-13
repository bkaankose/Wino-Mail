namespace Wino.Core.Domain.Messaging.UI;

/// <summary>Opens Wino Assistant for typing with <paramref name="Text"/> already in the box.</summary>
public sealed record AssistantOpenRequested(string Text);

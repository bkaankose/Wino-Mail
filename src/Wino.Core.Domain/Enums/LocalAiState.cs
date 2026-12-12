namespace Wino.Core.Domain.Enums;

/// <summary>Whether Wino's local AI features can run now. Model downloads are not part of it.</summary>
public enum LocalAiState
{
    Available,
    TurnedOff,
    NotEntitled,
    Unsupported,
    RuntimeFailed
}

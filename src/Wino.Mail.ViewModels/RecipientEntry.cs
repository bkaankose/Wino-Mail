#nullable enable
namespace Wino.Mail.ViewModels;

/// <summary>
/// One entry of typed or pasted recipient text (<see cref="ComposeRecipientRules.ParseList"/>). An invalid entry keeps
/// its text so the field can give it back for fixing.
/// </summary>
public readonly record struct RecipientEntry(string Text, bool IsValid, string Address, string? Name);

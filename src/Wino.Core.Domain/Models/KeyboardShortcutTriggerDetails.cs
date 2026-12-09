using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;

namespace Wino.Core.Domain.Models;

public class KeyboardShortcutTriggerDetails
{
    public Guid ShortcutId { get; init; }
    public WinoApplicationMode Mode { get; init; }
    public KeyboardShortcutAction Action { get; init; }
    public string Key { get; init; } = string.Empty;
    public ModifierKeys ModifierKeys { get; init; }
    public KeyboardShortcutInputContext InputContext { get; init; }
    public bool Handled { get; set; }
    public object Sender { get; init; }
    public object Origin { get; init; }

    /// <summary>
    /// The mail a list row holds when keyboard focus is on that row and it is outside the selection (Accessibility mode,
    /// arrow keys that only move focus). Mail actions then act on it instead of the selection. Null otherwise.
    /// </summary>
    public IReadOnlyList<Guid> FocusedItemIds { get; init; }
}

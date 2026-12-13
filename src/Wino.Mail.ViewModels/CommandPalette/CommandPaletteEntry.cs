#nullable enable
using System;
using System.Collections.Generic;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Models.Settings;
using Wino.Mail.Controls.Core.AccountIcon;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>The group a non-folder entry is listed under.</summary>
internal enum CommandPaletteGroup
{
    Folders,
    GoTo,
    QuickActions,
    Create,
    Settings,
    Calendar,
    Assistant
}

/// <summary>A palette account: its folders in pane order and what its header shows.</summary>
internal sealed class CommandPaletteAccount
{
    public required Guid Id { get; init; }
    public required string Name { get; init; }
    public required string Address { get; init; }
    public required IAccountIconInfo Icon { get; init; }
    public List<CommandPaletteEntry> Folders { get; } = [];
}

/// <summary>One searchable item of the index. Rows are built from it for every query.</summary>
internal sealed class CommandPaletteEntry
{
    public required string Id { get; init; }
    public required CommandPaletteItemKind Kind { get; init; }
    public required CommandPaletteGroup Group { get; init; }
    public required string Title { get; set; }
    public string Subtitle { get; init; } = string.Empty;

    /// <summary>Extra words that match but are not shown (settings keywords, synonyms).</summary>
    public string Keywords { get; init; } = string.Empty;

    public WinoIconGlyph Glyph { get; init; }
    public string ShortcutText { get; init; } = string.Empty;
    public string DisabledReason { get; init; } = string.Empty;

    /// <summary>The row shows its subtitle only while searching (settings pages show their breadcrumb then).</summary>
    public bool ShowsSubtitleOnlyWhenSearching { get; init; }

    /// <summary>A settings page or a setting, listed under the # prefix.</summary>
    public bool IsSettingsEntry { get; init; }

    public bool IsToggle { get; init; }
    public bool IsChoice { get; init; }
    public List<CommandPaletteOption> Options { get; set; } = [];

    /// <summary>The <see cref="SettingsSearchEntry.PreferenceKey"/> or action key the service reads and writes.</summary>
    public string Key { get; init; } = string.Empty;

    public WinoPage? Page { get; init; }
    public WinoApplicationMode? Mode { get; init; }
    public DateTime? Date { get; init; }
    public string AssistantText { get; init; } = string.Empty;

    public CommandPaletteAccount? Account { get; init; }
    public Guid FolderId { get; init; }
    public SpecialFolderType SpecialFolderType { get; init; }
    public bool IsSticky { get; init; }

    /// <summary>The folder's place in the account's pane order.</summary>
    public int FolderOrder { get; init; }

    public int UnreadCount { get; init; }

    public bool CanPin => Kind is not (CommandPaletteItemKind.Date or CommandPaletteItemKind.Assistant);
}

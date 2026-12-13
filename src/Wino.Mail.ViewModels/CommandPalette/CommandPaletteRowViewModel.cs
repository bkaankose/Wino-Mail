#nullable enable
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Mail.Controls.Core.AccountIcon;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// One row of the palette list: a group header (an account header carries the account's icon and address), the
/// "Suggested" divider, or an item. Only item rows can be selected; toggle and choice rows change in place.
/// </summary>
public sealed partial class CommandPaletteRowViewModel : ObservableObject
{
    private CommandPaletteRowViewModel(string title)
    {
        Title = title;
        ShortcutText = string.Empty;
    }

    internal CommandPaletteRowViewModel(CommandPaletteEntry entry, string subtitle, IAccountIconInfo? accountBadge, bool isPinned)
    {
        Entry = entry;
        Id = entry.Id;
        Kind = entry.Kind;
        Title = entry.Title;
        Subtitle = subtitle;
        Glyph = entry.Glyph;
        AccountIcon = accountBadge;
        UnreadCount = entry.UnreadCount;
        ShortcutText = entry.ShortcutText;
        DisabledReason = entry.DisabledReason;
        IsEnabled = string.IsNullOrEmpty(entry.DisabledReason);
        CanPin = entry.CanPin;
        IsPinned = isPinned;
        IsToggle = entry.IsToggle;
        IsChoice = entry.IsChoice;
        Options = entry.Options;
    }

    internal static CommandPaletteRowViewModel Header(string title, IAccountIconInfo? accountIcon = null, string accountAddress = "")
        => new(title) { IsHeader = true, AccountIcon = accountIcon, AccountAddress = accountAddress };

    internal static CommandPaletteRowViewModel Section(string title) => new(title) { IsSectionHeader = true };

    internal CommandPaletteEntry? Entry { get; }

    /// <summary>A group title row: Pinned, Recent, an account, Go to, Quick actions, Create, Settings, Calendar or Wino Assistant.</summary>
    public bool IsHeader { get; private init; }

    /// <summary>The divider above the suggested groups when nothing is typed.</summary>
    public bool IsSectionHeader { get; private init; }

    public bool IsItem => !IsHeader && !IsSectionHeader;

    /// <summary>An account group's header; it shows <see cref="AccountIcon"/> and <see cref="AccountAddress"/>.</summary>
    public bool IsAccountHeader => IsHeader && AccountIcon is not null;

    public string Id { get; } = string.Empty;

    public CommandPaletteItemKind Kind { get; }

    [ObservableProperty]
    public partial string Title { get; internal set; }

    public string Subtitle { get; } = string.Empty;

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    public WinoIconGlyph Glyph { get; }

    /// <summary>The account's avatar on an account header, and the small badge of a folder row in Pinned and Recent.</summary>
    public IAccountIconInfo? AccountIcon { get; private init; }

    public bool HasAccountIcon => AccountIcon is not null;

    /// <summary>The account's address on an account header.</summary>
    public string AccountAddress { get; private init; } = string.Empty;

    public int UnreadCount { get; }

    public bool HasUnreadCount => UnreadCount > 0;

    /// <summary>The configured keyboard shortcut that runs the same command, written for the platform.</summary>
    public string ShortcutText { get; }

    public bool HasShortcut => !string.IsNullOrEmpty(ShortcutText);

    /// <summary>False when the row is listed but cannot run now; the footer shows <see cref="DisabledReason"/>.</summary>
    public bool IsEnabled { get; } = true;

    public string DisabledReason { get; } = string.Empty;

    /// <summary>Dates and the Wino Assistant row cannot be pinned.</summary>
    public bool CanPin { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PinToolTip))]
    public partial bool IsPinned { get; internal set; }

    public string PinToolTip => IsPinned ? Translator.CommandPalette_Unpin : Translator.CommandPalette_Pin;

    public bool IsToggle { get; }

    [ObservableProperty]
    public partial bool IsOn { get; internal set; }

    public bool IsChoice { get; }

    /// <summary>The head shows the inline list of <see cref="Options"/> while this is true.</summary>
    [ObservableProperty]
    public partial bool IsEditingChoice { get; internal set; }

    public List<CommandPaletteOption> Options { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedOptionTitle))]
    public partial CommandPaletteOption? SelectedOption { get; internal set; }

    public string SelectedOptionValue => SelectedOption?.Value ?? string.Empty;

    public string SelectedOptionTitle => SelectedOption?.Title ?? string.Empty;

    /// <summary>Mirrors <see cref="CommandPaletteViewModel.Selected"/> for heads that draw selection themselves.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }

    partial void OnSelectedOptionChanged(CommandPaletteOption? value) => OnPropertyChanged(nameof(SelectedOptionValue));

    public override string ToString() => Title;
}

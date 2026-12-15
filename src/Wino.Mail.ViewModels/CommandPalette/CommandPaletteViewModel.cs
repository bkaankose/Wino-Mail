#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;
using Wino.Core.Domain.Models;

namespace Wino.Mail.ViewModels.CommandPalette;

/// <summary>
/// The palette window's state on every head: the text, the flat row list with its headers, the selection (always an
/// item row, the first one after each change of the text) and the footer. The head forwards keys from the text box
/// through <see cref="HandleKey"/>, clicks through <see cref="ActivateAsync"/>, and shows an inline list for a choice
/// while <see cref="IsEditingChoice"/>.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject
{
    private const int PageSize = 8;
    private const string FooterSeparator = "   ";

    private readonly ICommandPaletteService _service;
    private readonly IDispatcher _dispatcher;
    private readonly IShortcutPlatformService _shortcutPlatform;
    private readonly ILogger _logger = Log.ForContext<CommandPaletteViewModel>();
    private CancellationTokenSource? _queryCancellation;
    private int _queryVersion;
    private bool _suppressQuery;
    private CommandPaletteRowViewModel? _editingRow;

    public CommandPaletteViewModel(ICommandPaletteService service, IDispatcher dispatcher, IShortcutPlatformService shortcutPlatform)
    {
        _service = service;
        _dispatcher = dispatcher;
        _shortcutPlatform = shortcutPlatform;
    }

    /// <summary>The palette asks its host to close: a command ran, Esc on an empty box, or Enter on an inline choice.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A choice row entered editing; the head shows its inline list and focuses it.</summary>
    public event EventHandler<CommandPaletteRowViewModel>? ChoiceEditRequested;

    /// <summary>Focus goes back to the text box (Esc on an inline choice).</summary>
    public event EventHandler? FocusSearchRequested;

    public string Placeholder => Translator.CommandPalette_Placeholder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeLabel), nameof(HasScope), nameof(EmptyText))]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>The scope chip for a leading &gt; (Quick actions), @ (Accounts and folders) or # (Settings); empty otherwise.</summary>
    public string ScopeLabel => CommandPaletteService.SplitScope(Query).Scope switch
    {
        '>' => Translator.CommandPalette_GroupQuickActions,
        '@' => Translator.CommandPalette_ScopeFolders,
        '#' => Translator.CommandPalette_GroupSettings,
        _ => string.Empty
    };

    public bool HasScope => ScopeLabel.Length > 0;

    /// <summary>Headers and items in display order. The instance never changes; its contents are replaced on each query.</summary>
    public ObservableCollection<CommandPaletteRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterText), nameof(HasFooterWarning), nameof(FooterHints), nameof(FooterHintItems))]
    public partial CommandPaletteRowViewModel? Selected { get; set; }

    /// <summary>A one-off message for the footer, such as the pin limit or a disabled row's reason; cleared when the selection moves.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FooterText), nameof(HasFooterWarning))]
    public partial string FooterMessage { get; private set; } = string.Empty;

    /// <summary>The footer: the current message, the selected row's disabled reason, or the key hints.</summary>
    public string FooterText
        => FooterMessage.Length > 0 ? FooterMessage
            : Selected is { IsEnabled: false } disabled ? disabled.DisabledReason
            : FooterHints;

    /// <summary>The footer shows a message or a reason rather than the hints.</summary>
    public bool HasFooterWarning => FooterMessage.Length > 0 || Selected is { IsEnabled: false };

    public string FooterHints => string.Join(FooterSeparator, FooterHintItems);

    /// <summary>The key hints one by one, for heads that lay them out as separate labels.</summary>
    public List<string> FooterHintItems
    {
        get
        {
            var isMac = _shortcutPlatform.PrimaryCommandModifier == ModifierKeys.Command;
            var hints = new List<string>
            {
                Translator.CommandPalette_HintMove,
                Translator.CommandPalette_HintRun,
                string.Format(Translator.CommandPalette_HintPin, _service.FormatGesture(new HotKeyGesture("P", _shortcutPlatform.PrimaryCommandModifier)))
            };

            var showsReorder = Query.Length == 0 && Selected is { IsPinned: true };
            if (showsReorder)
                hints.Add(string.Format(Translator.CommandPalette_HintReorder, isMac ? "⌥↑↓" : "Alt+↑↓"));

            hints.Add(Translator.CommandPalette_HintScope);
            hints.Add(Query.Length > 0 ? Translator.CommandPalette_HintClear : Translator.CommandPalette_HintClose);

            // The footer is one line; the reorder hint takes the place of the prefix hint so the line still fits.
            if (!showsReorder)
                hints.Add(Translator.CommandPalette_HintPrefixes);

            return hints;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    public partial bool IsEmpty { get; private set; }

    public string EmptyText => string.Format(Translator.CommandPalette_NoMatches, Query);

    [ObservableProperty]
    public partial bool IsEditingChoice { get; private set; }

    /// <summary>Resets the text and rebuilds the index, then lists the rows for an empty box. Call before showing the window.</summary>
    public async Task OpenAsync()
    {
        EndChoiceEdit(focusSearch: false);
        FooterMessage = string.Empty;
        SetQuerySilently(string.Empty);

        try
        {
            await _service.RefreshIndexAsync();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not build the command palette index.");
        }

        await RefreshAsync(selectId: null);
    }

    /// <summary>Clears the palette after its window hides.</summary>
    public void Reset()
    {
        EndChoiceEdit(focusSearch: false);
        FooterMessage = string.Empty;
        SetQuerySilently(string.Empty);
    }

    partial void OnQueryChanged(string value)
    {
        OnPropertyChanged(nameof(FooterHints));
        OnPropertyChanged(nameof(FooterHintItems));
        OnPropertyChanged(nameof(FooterText));

        if (_suppressQuery)
            return;

        FooterMessage = string.Empty;
        EndChoiceEdit(focusSearch: false);
        _ = RefreshAsync(selectId: null);
    }

    partial void OnSelectedChanged(CommandPaletteRowViewModel? oldValue, CommandPaletteRowViewModel? newValue)
    {
        if (oldValue is not null)
            oldValue.IsSelected = false;

        if (newValue is not null)
            newValue.IsSelected = true;

        FooterMessage = string.Empty;
    }

    /// <summary>Handles a key from the text box (or from an inline choice). True when the head should not process it further.</summary>
    public bool HandleKey(CommandPaletteKey key)
    {
        if (IsEditingChoice)
        {
            switch (key)
            {
                case CommandPaletteKey.Escape:
                    EndChoiceEdit(focusSearch: true);
                    return true;
                case CommandPaletteKey.Enter:
                    EndChoiceEdit(focusSearch: false);
                    CloseRequested?.Invoke(this, EventArgs.Empty);
                    return true;
                default:
                    return false;
            }
        }

        switch (key)
        {
            case CommandPaletteKey.Up:
                MoveSelection(-1);
                return true;
            case CommandPaletteKey.Down:
                MoveSelection(1);
                return true;
            case CommandPaletteKey.PageUp:
                MoveSelection(-PageSize);
                return true;
            case CommandPaletteKey.PageDown:
                MoveSelection(PageSize);
                return true;
            case CommandPaletteKey.Enter:
                if (Selected is { } selected)
                    _ = ActivateAsync(selected);
                return true;
            case CommandPaletteKey.Escape:
                if (Query.Length > 0)
                    Query = string.Empty;
                else
                    CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            case CommandPaletteKey.Tab:
                if (Selected?.Entry is { Kind: CommandPaletteItemKind.Folder, Account: { } account })
                    Query = "@" + account.Name + " ";
                return true;
            case CommandPaletteKey.TogglePin:
                if (Selected is { } toPin)
                    _ = TogglePinAsync(toPin);
                return true;
            case CommandPaletteKey.MovePinUp:
                _ = MovePinAsync(-1);
                return true;
            case CommandPaletteKey.MovePinDown:
                _ = MovePinAsync(1);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Runs a row (Enter or a click). A disabled row shows its reason, a toggle flips and stays, a choice starts
    /// editing; anything else closes the palette and runs.
    /// </summary>
    public async Task ActivateAsync(CommandPaletteRowViewModel row)
    {
        if (!row.IsItem)
            return;

        Selected = row;

        if (!row.IsEnabled)
        {
            FooterMessage = row.DisabledReason;
            return;
        }

        if (row.IsChoice)
        {
            BeginChoiceEdit(row);
            return;
        }

        if (row.IsToggle)
        {
            await _service.ExecuteAsync(row);
            return;
        }

        CloseRequested?.Invoke(this, EventArgs.Empty);
        await _service.ExecuteAsync(row);
    }

    /// <summary>Pins or unpins a row. A ninth pin is refused with a footer message.</summary>
    public async Task TogglePinAsync(CommandPaletteRowViewModel row)
    {
        if (!row.IsItem || !row.CanPin)
            return;

        if (!await _service.TogglePinAsync(row))
        {
            FooterMessage = string.Format(Translator.CommandPalette_PinLimit, ICommandPaletteUsageService.MaximumPins);
            return;
        }

        await RefreshAsync(selectId: row.Id);
    }

    /// <summary>Moves the selected pin up or down. Only with an empty box, where pins are listed first.</summary>
    public async Task MovePinAsync(int delta)
    {
        if (Query.Length > 0 || Selected is not { IsPinned: true } row)
            return;

        await _service.MovePinAsync(row, delta);
        await RefreshAsync(selectId: row.Id);
    }

    /// <summary>Applies a value of the choice being edited at once; editing continues until Enter or Esc.</summary>
    public async Task ApplyChoiceAsync(CommandPaletteRowViewModel row, string value)
    {
        var languageId = Core.Domain.Models.Settings.SettingsSearchIds.Setting(nameof(IPreferencesService.CurrentLanguage));
        var languageChanged = row.Id == languageId && row.SelectedOptionValue != value;

        await _service.SetChoiceAsync(row, value);

        if (!languageChanged)
            return;

        // Every title is in the new language now, so the rows are built again and editing moves to the new row.
        OnPropertyChanged(string.Empty);
        await RefreshAsync(selectId: row.Id);
        if (Selected is { IsChoice: true } refreshed && refreshed.Id == row.Id)
            BeginChoiceEdit(refreshed);
    }

    /// <summary>Leaves the inline choice; the head returns focus to the text box.</summary>
    public void EndChoiceEdit() => EndChoiceEdit(focusSearch: true);

    private void EndChoiceEdit(bool focusSearch)
    {
        if (_editingRow is { } row)
            row.IsEditingChoice = false;

        _editingRow = null;
        if (!IsEditingChoice)
            return;

        IsEditingChoice = false;
        if (focusSearch)
            FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    private void BeginChoiceEdit(CommandPaletteRowViewModel row)
    {
        if (_editingRow is { } previous && previous != row)
            previous.IsEditingChoice = false;

        _editingRow = row;
        row.IsEditingChoice = true;
        IsEditingChoice = true;
        ChoiceEditRequested?.Invoke(this, row);
    }

    private void MoveSelection(int delta)
    {
        var items = Rows.Where(row => row.IsItem).ToList();
        if (items.Count == 0)
            return;

        var current = Selected is null ? -1 : items.IndexOf(Selected);
        var target = current < 0 ? (delta > 0 ? 0 : items.Count - 1) : Math.Clamp(current + delta, 0, items.Count - 1);
        Selected = items[target];
    }

    private void SetQuerySilently(string value)
    {
        _suppressQuery = true;
        try
        {
            Query = value;
        }
        finally
        {
            _suppressQuery = false;
        }
    }

    private async Task RefreshAsync(string? selectId)
    {
        _queryCancellation?.Cancel();
        var cancellation = _queryCancellation = new CancellationTokenSource();
        var version = ++_queryVersion;
        var text = Query;

        List<CommandPaletteRowViewModel> rows;
        try
        {
            rows = await _service.QueryAsync(text, cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The command palette query failed.");
            rows = [];
        }

        await _dispatcher.ExecuteOnUIThread(() =>
        {
            if (version != _queryVersion)
                return;

            SyncRows(rows);

            var items = Rows.Where(row => row.IsItem).ToList();
            Selected = (selectId is null ? null : items.FirstOrDefault(row => row.Id == selectId)) ?? items.FirstOrDefault();
            IsEmpty = items.Count == 0 && text.Trim().Length > 0;
        });
    }

    // Rows that stay are kept as the same instances and only the difference is applied, so the list does not
    // rebuild every visible row on each keystroke.
    private void SyncRows(List<CommandPaletteRowViewModel> target)
    {
        var targetKeys = new HashSet<string>(target.Select(RowKey), StringComparer.Ordinal);
        for (var i = Rows.Count - 1; i >= 0; i--)
        {
            if (!targetKeys.Contains(RowKey(Rows[i])))
                Rows.RemoveAt(i);
        }

        for (var i = 0; i < target.Count; i++)
        {
            var key = RowKey(target[i]);
            if (i < Rows.Count && RowKey(Rows[i]) == key)
            {
                CopyState(target[i], Rows[i]);
                continue;
            }

            var existing = -1;
            for (var j = i + 1; j < Rows.Count; j++)
            {
                if (RowKey(Rows[j]) == key)
                {
                    existing = j;
                    break;
                }
            }

            if (existing >= 0)
            {
                Rows.Move(existing, i);
                CopyState(target[i], Rows[i]);
            }
            else
                Rows.Insert(i, target[i]);
        }

        while (Rows.Count > target.Count)
            Rows.RemoveAt(Rows.Count - 1);
    }

    private static void CopyState(CommandPaletteRowViewModel source, CommandPaletteRowViewModel kept)
    {
        kept.IsOn = source.IsOn;
        kept.SelectedOption = source.SelectedOption is { } option
            ? kept.Options.FirstOrDefault(candidate => candidate.Value == option.Value) ?? option
            : null;
    }

    private static string RowKey(CommandPaletteRowViewModel row)
        => row.IsSectionHeader ? "s|" + row.Title
            : row.IsHeader ? "h|" + row.Title + "|" + row.AccountAddress
            : string.Join('|', "i", row.Id, row.Title, row.Subtitle, row.UnreadCount, row.DisabledReason, row.IsPinned, row.ShortcutText);
}

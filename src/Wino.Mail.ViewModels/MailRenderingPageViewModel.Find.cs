#nullable enable
using System;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wino.Core.Domain;
using Wino.Core.Domain.Enums;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels;

public partial class MailRenderingPageViewModel
{
    private readonly IKeyboardShortcutService? _keyboardShortcutService;

    /// <summary>Set by a head whose reader can search the shown message. Without it the Find command does not appear.</summary>
    public IMailMessageFinder? MessageFinder { get; set; }

    /// <summary>Raised when the find box should take focus, also when it is already open.</summary>
    public event EventHandler? FocusFindRequested;

    [ObservableProperty]
    public partial bool IsFindVisible { get; set; }

    [ObservableProperty]
    public partial string FindQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FindStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasNoFindMatches { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(FindNextCommand))]
    [NotifyCanExecuteChangedFor(nameof(FindPreviousCommand))]
    public partial int FindMatchCount { get; set; }

    private bool CanMoveFind => FindMatchCount > 0;

    public bool CanOpenFind => MessageFinder is not null && !IsLoadingMailContent && initializedMimeMessageInformation is not null;

    /// <summary>
    /// True when the user gave Ctrl+F to a Mail shortcut. That shortcut wins; Find stays in the command bar and on F3.
    /// </summary>
    public bool IsFindShortcutTakenByUser()
        => _keyboardShortcutService?.EnabledShortcutsSnapshot.Any(shortcut =>
               shortcut.Mode == WinoApplicationMode.Mail &&
               shortcut.ModifierKeys == ModifierKeys.Control &&
               string.Equals(shortcut.Key?.Trim(), "F", StringComparison.OrdinalIgnoreCase)) == true;

    public void OpenFind()
    {
        if (!CanOpenFind)
            return;

        if (!IsFindVisible)
        {
            IsFindVisible = true;

            if (FindQuery.Length > 0)
                RunFind(MailFindDirection.Start);
        }

        FocusFindRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanMoveFind))]
    private void FindNext() => RunFind(MailFindDirection.Next);

    [RelayCommand(CanExecute = nameof(CanMoveFind))]
    private void FindPrevious() => RunFind(MailFindDirection.Previous);

    [RelayCommand]
    private void CloseFind()
    {
        if (!IsFindVisible)
            return;

        MessageFinder?.ClearFind(keepSelection: true);
        IsFindVisible = false;
        SetFindResult(new MailFindResult(-1, 0), FindQuery);
    }

    /// <summary>Runs the open query again from the start after the same message was drawn again.</summary>
    public void RefreshFind()
    {
        if (IsFindVisible && FindQuery.Length > 0)
            RunFind(MailFindDirection.Start);
    }

    partial void OnFindQueryChanged(string value)
    {
        if (!IsFindVisible)
            return;

        if (string.IsNullOrEmpty(value))
        {
            MessageFinder?.ClearFind(keepSelection: false);
            SetFindResult(new MailFindResult(-1, 0), string.Empty);
            return;
        }

        RunFind(MailFindDirection.Start);
    }

    private void RunFind(MailFindDirection direction)
    {
        var query = FindQuery;

        if (MessageFinder is not { } finder || string.IsNullOrEmpty(query))
            return;

        SetFindResult(finder.Find(query, direction), query);
    }

    private void SetFindResult(MailFindResult result, string query)
    {
        FindMatchCount = result.Count;
        HasNoFindMatches = IsFindVisible && query.Length > 0 && result.Count == 0;

        FindStatusText = !IsFindVisible || query.Length == 0
            ? string.Empty
            : result.Count == 0
                ? Translator.Composer_FindNoMatches
                : string.Format(Translator.Composer_FindMatchCount, Math.Max(result.CurrentIndex, 0) + 1, result.Count);
    }

    private void ResetFind()
    {
        IsFindVisible = false;
        FindQuery = string.Empty;
        SetFindResult(new MailFindResult(-1, 0), string.Empty);
    }
}

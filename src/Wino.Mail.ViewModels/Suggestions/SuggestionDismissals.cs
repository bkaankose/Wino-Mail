#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Wino.Core.Domain.Interfaces;

namespace Wino.Mail.ViewModels.Suggestions;

/// <summary>
/// The suggestion cards the user dismissed, so a card stays away when its message is opened again or the app
/// restarts. Kept as one small setting (the newest <see cref="Capacity"/> keys); nothing about it is synchronized.
/// </summary>
public sealed class SuggestionDismissals(IConfigurationService configuration)
{
    public const int Capacity = 400;

    private const string SettingKey = "DismissedMailSuggestions";
    private const char Separator = '\n';

    private readonly object _gate = new();
    private List<string>? _keys;

    public static string KeyFor(Guid mailUniqueId, MailSuggestionViewModel suggestion)
    {
        ArgumentNullException.ThrowIfNull(suggestion);
        return $"{mailUniqueId:N}|{suggestion.Key}".Replace(Separator, ' ');
    }

    public bool IsDismissed(Guid mailUniqueId, MailSuggestionViewModel suggestion)
    {
        var key = KeyFor(mailUniqueId, suggestion);
        lock (_gate)
            return Load().Contains(key);
    }

    public void Dismiss(Guid mailUniqueId, MailSuggestionViewModel suggestion)
    {
        var key = KeyFor(mailUniqueId, suggestion);
        lock (_gate)
        {
            var keys = Load();
            if (keys.Contains(key))
                return;

            keys.Add(key);
            if (keys.Count > Capacity)
                keys.RemoveRange(0, keys.Count - Capacity);

            configuration.Set(SettingKey, string.Join(Separator, keys));
        }
    }

    private List<string> Load()
        => _keys ??= (configuration.Get(SettingKey, string.Empty) ?? string.Empty)
            .Split(Separator, StringSplitOptions.RemoveEmptyEntries)
            .ToList();
}

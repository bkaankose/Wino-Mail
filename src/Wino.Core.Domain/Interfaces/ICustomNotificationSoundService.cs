#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Wino.Core.Domain.Models.Notifications;

namespace Wino.Core.Domain.Interfaces;

/// <summary>The custom sound rules for received mail and the sound files the user chose for them.</summary>
public interface ICustomNotificationSoundService
{
    IReadOnlyList<CustomNotificationSoundRule> GetRules();

    /// <summary>Stores the rules in this order and deletes every copied sound file that none of them uses.</summary>
    void SaveRules(IReadOnlyList<CustomNotificationSoundRule> rules);

    /// <summary>Copies a sound file into the app's sound folder.</summary>
    /// <returns>The name of the copy, for <see cref="CustomNotificationSoundRule.SoundFileName"/>.</returns>
    Task<string> ImportSoundFileAsync(string sourcePath, CancellationToken cancellationToken = default);

    /// <summary>The full path of a copied sound file, or null when it is not on this device.</summary>
    string? GetSoundFilePath(string? fileName);

    /// <summary>The address the platform plays a copied sound file from, or null when it is not on this device.</summary>
    Uri? GetSoundFileUri(string? fileName);
}

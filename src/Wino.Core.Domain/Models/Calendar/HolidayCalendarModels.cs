#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wino.Core.Domain.Models.Calendar;

/// <summary>A country in the holiday list, with its name in the app's language.</summary>
public sealed record HolidayCountry(string Code, string DisplayName, string Url);

/// <summary>A calendar file the user picked: the name to suggest and the iCalendar text.</summary>
public sealed record CalendarFile(string SuggestedName, string Content);

/// <summary>What the user chose in the import dialog.</summary>
public sealed record CalendarFileImportChoice(string Name, bool AllowChanges);

/// <summary>The list of holiday calendars Wino publishes. The calendars themselves stay on Google's servers.</summary>
public sealed class HolidayCalendarManifest
{
    public const int SupportedVersion = 1;
    public const string DefaultLanguage = "en";
    public const string LanguagePlaceholder = "{language}";
    public const string CalendarHost = "calendar.google.com";

    [JsonPropertyName("version")]
    public int Version { get; set; }

    /// <summary>Languages Google offers, in the spelling its links use ("pl", "pt_br").</summary>
    [JsonPropertyName("languages")]
    public List<string> Languages { get; set; } = [];

    [JsonPropertyName("countries")]
    public List<HolidayCalendarManifestCountry> Countries { get; set; } = [];

    /// <summary>
    /// Reads the manifest. Entries without a two-letter code or an accepted link are left out. Throws
    /// <see cref="JsonException"/> when the text is no manifest of a version this app knows or has no usable entry.
    /// </summary>
    public static HolidayCalendarManifest Parse(string json)
    {
        var manifest = JsonSerializer.Deserialize(json, HolidayCalendarJsonContext.Default.HolidayCalendarManifest);
        if (manifest is not { Version: SupportedVersion })
            throw new JsonException("The holiday calendar list has an unknown version.");

        manifest.Languages ??= [];
        manifest.Countries = (manifest.Countries ?? [])
            .Where(country => country != null && IsCountryCode(country.Code) && TryCreateLink(country.Url, DefaultLanguage, out _))
            .DistinctBy(country => country.Code, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return manifest.Countries.Count > 0
            ? manifest
            : throw new JsonException("The holiday calendar list has no usable country.");
    }

    /// <summary>The link language for an app culture such as "pt-BR", or English when Google has none.</summary>
    public string ResolveLanguage(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        var full = culture.Name.Replace('-', '_');
        return Languages.FirstOrDefault(language => string.Equals(language, full, StringComparison.OrdinalIgnoreCase))
            ?? Languages.FirstOrDefault(language => string.Equals(language, culture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase))
            ?? DefaultLanguage;
    }

    /// <summary>Fills in the language. Only https links to Google Calendar on the default port are accepted.</summary>
    public static bool TryCreateLink(string? url, string language, out Uri link)
    {
        link = null!;
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Replace(LanguagePlaceholder, Uri.EscapeDataString(language), StringComparison.Ordinal), UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(uri.Host, CalendarHost, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            uri.UserInfo.Length > 0)
        {
            return false;
        }

        link = uri;
        return true;
    }

    private static bool IsCountryCode(string? code) => code is { Length: 2 } && code.All(char.IsAsciiLetter);
}

public sealed class HolidayCalendarManifestCountry
{
    /// <summary>ISO 3166-1 alpha-2 code. The app shows the country's name in its own language.</summary>
    [JsonPropertyName("code")]
    public string Code { get; set; } = string.Empty;

    /// <summary>The English name, shown when the device does not know the code.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>The Google Calendar ICS link with <see cref="HolidayCalendarManifest.LanguagePlaceholder"/>.</summary>
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;
}

[JsonSerializable(typeof(HolidayCalendarManifest))]
internal sealed partial class HolidayCalendarJsonContext : JsonSerializerContext;

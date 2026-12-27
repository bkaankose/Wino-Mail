#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;

namespace Wino.Core.Services.Mcp;

internal enum McpToolLevel
{
    Read,
    Change
}

internal sealed record McpToolDefinition(
    string Name,
    string Title,
    string Description,
    string InputSchema,
    McpToolLevel Level,
    bool IsDestructive,
    bool IsOpenWorld,
    Func<McpCall, Task<McpToolResult>> Run);

internal readonly record struct McpToolResult(string Text, bool IsError)
{
    /// <summary>A result the user has to act on first; the AI app repeats the call afterwards.</summary>
    public bool IsNeedsFix { get; init; }

    public static McpToolResult Fail(string text) => new(text, true);

    public static McpToolResult Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }

        return new McpToolResult(Encoding.UTF8.GetString(stream.ToArray()), false);
    }

    public static McpToolResult Status(string status, string? detail = null) => Json(writer =>
    {
        writer.WriteString("status", status);
        if (detail is not null)
            writer.WriteString("detail", detail);
    });

    public static McpToolResult Done(string? detail = null) => Status("done", detail);

    public static McpToolResult NeedsFix(string detail, params string[] missing) => Json(writer =>
    {
        writer.WriteString("status", "needs_fix");
        if (missing.Length > 0)
        {
            writer.WriteStartArray("missing");
            foreach (var name in missing)
                writer.WriteStringValue(name);
            writer.WriteEndArray();
        }

        writer.WriteString("detail", detail);
    }) with { IsNeedsFix = true };
}

/// <summary>A wrong or missing input, with a sentence that tells the AI app what to do next.</summary>
internal sealed class McpInputException(string message) : Exception(message);

/// <summary>Typed access to a tool's input; a wrong value becomes an <see cref="McpInputException"/>.</summary>
internal readonly struct McpToolArgs(IDictionary<string, JsonElement>? arguments)
{
    /// <summary>The input with its names in order, so the same call always reads the same.</summary>
    public string Canonical()
    {
        if (arguments is null)
            return string.Empty;

        var builder = new StringBuilder();
        foreach (var (name, value) in arguments.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            builder.Append(name).Append('=').Append(value.GetRawText()).Append('\n');
        return builder.ToString();
    }

    public bool Has(string name) => arguments is not null && arguments.ContainsKey(name);

    private bool TryGet(string name, out JsonElement value)
    {
        if (arguments is not null && arguments.TryGetValue(name, out value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
            return true;

        value = default;
        return false;
    }

    public string? String(string name) => Text(name) is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    /// <summary>The text as given, also when it is empty; null when it is left out.</summary>
    public string? Text(string name)
    {
        if (!TryGet(name, out var value))
            return null;

        return value.ValueKind == JsonValueKind.String ? value.GetString() : throw new McpInputException($"'{name}' must be a text.");
    }

    public string RequiredString(string name) => String(name) ?? throw new McpInputException($"'{name}' is required.");

    public Guid? Id(string name)
    {
        if (String(name) is not { } text)
            return null;

        return Guid.TryParse(text, out var id) ? id : throw new McpInputException($"'{name}' is not a Wino id. Use the ids that Wino's tools return.");
    }

    public Guid RequiredId(string name) => Id(name) ?? throw new McpInputException($"'{name}' is required.");

    public List<Guid> RequiredIds(string name, int maximum)
    {
        var ids = Strings(name).Select(text => Guid.TryParse(text, out var id) ? id : throw new McpInputException($"'{text}' in '{name}' is not a Wino id.")).Distinct().ToList();
        if (ids.Count == 0)
            throw new McpInputException($"'{name}' needs at least one id.");
        if (ids.Count > maximum)
            throw new McpInputException($"'{name}' takes at most {maximum} ids. Make more than one call.");
        return ids;
    }

    public List<string> Strings(string name)
    {
        if (!TryGet(name, out var value))
            return [];

        if (value.ValueKind == JsonValueKind.String)
            return string.IsNullOrWhiteSpace(value.GetString()) ? [] : [value.GetString()!.Trim()];
        if (value.ValueKind != JsonValueKind.Array)
            throw new McpInputException($"'{name}' must be a list of texts.");

        var list = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new McpInputException($"'{name}' must be a list of texts.");
            if (!string.IsNullOrWhiteSpace(item.GetString()))
                list.Add(item.GetString()!.Trim());
        }

        return list;
    }

    public List<MailboxAddress> Addresses(string name)
    {
        var addresses = new List<MailboxAddress>();
        foreach (var text in Strings(name))
        {
            if (!InternetAddressList.TryParse(text, out var parsed) || !parsed.Mailboxes.Any() || parsed.Mailboxes.Any(static mailbox => !IsAddress(mailbox.Address)))
                throw new McpInputException($"'{text}' in '{name}' is not an email address. Ask the user for the right address.");

            foreach (var mailbox in parsed.Mailboxes)
            {
                if (!addresses.Exists(known => string.Equals(known.Address, mailbox.Address, StringComparison.OrdinalIgnoreCase)))
                    addresses.Add(mailbox);
            }
        }

        return addresses;
    }

    private static bool IsAddress(string? address)
    {
        var at = address?.LastIndexOf('@') ?? -1;
        return at > 0 && at < address!.Length - 1 && !address.Contains(' ');
    }

    public bool? Bool(string name)
    {
        if (!TryGet(name, out var value))
            return null;

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new McpInputException($"'{name}' must be true or false.")
        };
    }

    public int? Int(string name, int minimum, int maximum)
    {
        if (!TryGet(name, out var value))
            return null;

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number < minimum || number > maximum)
            throw new McpInputException($"'{name}' must be a whole number from {minimum} to {maximum}.");
        return number;
    }

    /// <summary>An ISO 8601 date or date and time as the user's local time; one without an offset already is.</summary>
    public DateTime? Date(string name) => Date(name, out _);

    public DateTime? Date(string name, out bool isDay)
    {
        isDay = false;
        if (String(name) is not { } text)
            return null;

        isDay = DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day);
        if (isDay)
            return day.ToDateTime(TimeOnly.MinValue);
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
            return DateTime.SpecifyKind(parsed.LocalDateTime, DateTimeKind.Unspecified);

        throw new McpInputException($"'{name}' must be an ISO 8601 date, for example 2027-01-08 or 2027-01-08T09:30.");
    }

    public DateTime RequiredDate(string name) => Date(name) ?? throw new McpInputException($"'{name}' is required.");
}

#nullable enable
using System;
using System.Text;

namespace Wino.Core.Domain.Models.Organizations;

/// <summary>
/// SPF, DKIM and DMARC results the member's own mail server stamped in the topmost <c>Authentication-Results</c>
/// header. Wino never checks them itself, and a sender can add forged headers below the server's, so only the first is read.
/// </summary>
public sealed record SenderAuthenticationResults(string? Spf, string? Dkim, string? Dmarc)
{
    public static readonly SenderAuthenticationResults None = new(null, null, null);

    private static readonly string[] KnownResults = ["pass", "fail", "softfail", "none", "neutral", "temperror", "permerror"];

    /// <summary>The server could not verify the sender: DMARC failed, or SPF failed without a passing DKIM signature.</summary>
    public bool IsUnverified
        => Dmarc == "fail" || (Spf == "fail" && Dkim != "pass");

    public bool HasAny => Spf is not null || Dkim is not null || Dmarc is not null;

    /// <summary>
    /// Parses the value of the first <c>Authentication-Results</c> header (RFC 8601); null or empty gives
    /// <see cref="None"/>. Only the leading <c>method=result</c> of each result counts. Comments and properties are
    /// skipped, so results quoted inside an <c>arc=pass (… dmarc=pass …)</c> comment can't hide the server's own.
    /// </summary>
    public static SenderAuthenticationResults Parse(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
            return None;

        var parts = StripComments(headerValue).Split(';');
        string? spf = null, dkim = null, dmarc = null;

        // The first part is the server's authserv-id.
        for (var index = 1; index < parts.Length; index++)
        {
            var part = parts[index].Trim();
            var equals = part.IndexOf('=');
            if (equals <= 0)
                continue;

            var method = part[..equals].Trim().ToLowerInvariant();
            var slash = method.IndexOf('/');
            if (slash >= 0)
                method = method[..slash];

            var value = part[(equals + 1)..].TrimStart();
            var end = 0;
            while (end < value.Length && char.IsLetter(value[end]))
                end++;

            var result = Normalize(value[..end]);
            if (result is null)
                continue;

            switch (method)
            {
                case "spf":
                    spf ??= result;
                    break;
                case "dkim":
                    // Several signatures: any pass counts as a pass.
                    dkim = dkim == "pass" ? dkim : result;
                    break;
                case "dmarc":
                    dmarc ??= result;
                    break;
            }
        }

        return new SenderAuthenticationResults(spf, dkim, dmarc);
    }

    /// <summary>The header without its parenthesized comments, which can nest; quoted strings are kept as they are.</summary>
    internal static string StripComments(string value)
    {
        var builder = new StringBuilder(value.Length);
        var depth = 0;
        var quoted = false;

        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];

            if (character == '\\' && index + 1 < value.Length)
            {
                if (depth == 0)
                    builder.Append(character).Append(value[index + 1]);
                index++;
                continue;
            }

            if (depth == 0 && character == '"')
                quoted = !quoted;

            if (!quoted)
            {
                if (character == '(')
                {
                    depth++;
                    continue;
                }

                if (character == ')' && depth > 0)
                {
                    depth--;
                    continue;
                }
            }

            if (depth == 0)
                builder.Append(character);
        }

        return builder.ToString();
    }

    private static string? Normalize(string value)
    {
        var lower = value.ToLowerInvariant();
        return Array.IndexOf(KnownResults, lower) >= 0 ? lower : null;
    }
}

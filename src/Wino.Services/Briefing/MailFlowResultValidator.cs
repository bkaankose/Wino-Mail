#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Wino.Mail.Contracts.Flow;
using Wino.Mail.Contracts.Intelligence;

namespace Wino.Services.Briefing;

/// <summary>What the device sent with one mail, which the answer is checked against.</summary>
/// <param name="LinkNumbers">The numbers of the links the device sent; an action names one of them or 0.</param>
/// <param name="OpenItemIds">The ids of the open items the device sent; update and close name one of them.</param>
public sealed record MailFlowCheckContext(
    IReadOnlySet<int> LinkNumbers,
    IReadOnlySet<string> OpenItemIds,
    MailFlowFolder Folder,
    bool IsOutgoing);

/// <param name="Result">The checked result with every invalid part dropped; null when the whole answer was rejected.</param>
/// <param name="RejectCode">Why the whole answer was rejected; null when it was kept.</param>
/// <param name="DroppedCodes">One code per dropped part. Codes only: no text of the mail or the answer.</param>
public sealed record MailFlowCheckedResult(MailFlowResult? Result, string? RejectCode, IReadOnlyList<string> DroppedCodes);

/// <summary>
/// Checks a decrypted mail flow answer against the contract before anything of it is used. A part that breaks a rule is
/// dropped on its own and named by a code; an answer whose shape is not the contract's is rejected whole. Nothing is
/// repaired or guessed.
/// </summary>
public static class MailFlowResultValidator
{
    public const int MaxQuoteChars = 120;
    public const int MaxTextChars = MailFlowLimits.MaxItemTextChars;
    public const int MaxNoteChars = MailFlowLimits.MaxNoteChars;
    public const int MaxFieldChars = 200;
    public const int MinCodeChars = 4;
    public const int MaxCodeChars = 12;
    public const int MaxCodeMinutes = 2880;

    private static readonly string[] RootProperties = ["route", "labels", "priority", "note", "actions", "items"];
    private static readonly string[] CommonActionProperties = ["type", "id", "quote", "link"];
    private static readonly string[] DateTimeFormats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF"];

    public static MailFlowCheckedResult Check(ReadOnlySpan<byte> json, MailFlowCheckContext context)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json.ToArray());
        }
        catch (JsonException)
        {
            return Reject("json");
        }

        using (document)
        {
            return Check(document.RootElement, context);
        }
    }

    private static MailFlowCheckedResult Check(JsonElement root, MailFlowCheckContext context)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return Reject("shape.root");

        foreach (var property in root.EnumerateObject())
        {
            if (!RootProperties.Contains(property.Name, StringComparer.Ordinal))
                return Reject("shape.property");
        }

        if (!root.TryGetProperty("route", out var routeElement) || !TryEnum(routeElement, MailFlowJsonContext.Default.MailFlowRoute, out var route))
            return Reject("shape.route");
        if (!root.TryGetProperty("priority", out var priorityElement) || !TryEnum(priorityElement, MailFlowJsonContext.Default.MailPriority, out var priority))
            return Reject("shape.priority");
        if (!root.TryGetProperty("labels", out var labelsElement) || labelsElement.ValueKind != JsonValueKind.Array)
            return Reject("shape.labels");
        if (!root.TryGetProperty("actions", out var actionsElement) || actionsElement.ValueKind != JsonValueKind.Array)
            return Reject("shape.actions");
        if (!root.TryGetProperty("items", out var itemsElement) || itemsElement.ValueKind != JsonValueKind.Array)
            return Reject("shape.items");

        string? note = null;
        if (root.TryGetProperty("note", out var noteElement) && noteElement.ValueKind != JsonValueKind.Null)
        {
            if (noteElement.ValueKind != JsonValueKind.String)
                return Reject("shape.note");
            note = noteElement.GetString();
        }

        var dropped = new List<string>();

        var labels = new List<MailSmartLabel>();
        foreach (var element in labelsElement.EnumerateArray())
        {
            if (!TryEnum(element, MailFlowJsonContext.Default.MailSmartLabel, out var label))
                dropped.Add("label.unknown");
            else if (!context.Folder.Labels)
                dropped.Add("label.off");
            else if (!labels.Contains(label))
                labels.Add(label);
        }

        if (note is not null && (string.IsNullOrWhiteSpace(note) || note.Length > MaxNoteChars))
        {
            dropped.Add("note.invalid");
            note = null;
        }

        var actions = new List<MailFlowAction>();
        var actionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in actionsElement.EnumerateArray())
        {
            if (route == MailFlowRoute.Stop)
            {
                dropped.Add("action.route");
                continue;
            }

            if (actions.Count >= MailFlowLimits.MaxActions)
            {
                dropped.Add("action.limit");
                continue;
            }

            if (ReadAction(element, context, out var code) is not { } action)
            {
                dropped.Add(code);
                continue;
            }

            if (!actionIds.Add(action.Id))
            {
                dropped.Add("action.idDuplicate");
                continue;
            }

            actions.Add(action);
        }

        var kept = actions.ToDictionary(static action => action.Id, StringComparer.Ordinal);
        var operations = new List<MailFlowItemOperation>();
        var openedActions = new HashSet<string>(StringComparer.Ordinal);
        var touchedItems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in itemsElement.EnumerateArray())
        {
            if (route != MailFlowRoute.Full || !context.Folder.Briefing)
            {
                dropped.Add("op.route");
                continue;
            }

            if (operations.Count >= MailFlowLimits.MaxItemOperations)
            {
                dropped.Add("op.limit");
                continue;
            }

            if (ReadOperation(element, context, kept, out var code) is not { } operation)
            {
                dropped.Add(code);
                continue;
            }

            var unique = operation switch
            {
                MailFlowOpenItemOperation open => openedActions.Add(open.ActionId),
                MailFlowUpdateItemOperation update => touchedItems.Add(update.ItemId),
                MailFlowCloseItemOperation close => touchedItems.Add(close.ItemId),
                _ => false,
            };
            if (!unique)
            {
                dropped.Add("op.duplicate");
                continue;
            }

            operations.Add(operation);
        }

        return new MailFlowCheckedResult(new MailFlowResult(route, labels, priority, note, actions, operations), null, dropped);
    }

    private static MailFlowAction? ReadAction(JsonElement element, MailFlowCheckContext context, out string code)
    {
        code = "action.shape";
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        if (!element.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String
            || !MailFlowActionTypeIds.TryParse(typeElement.GetString(), out var type))
        {
            code = "action.type";
            return null;
        }

        code = "action.direction." + MailFlowActionTypeIds.Get(type);
        if (type == MailFlowActionType.ReplyExpected && context.IsOutgoing || type == MailFlowActionType.WaitingForAnswer && !context.IsOutgoing)
            return null;

        code = "action.property." + MailFlowActionTypeIds.Get(type);
        var allowed = FieldsOf(type);
        foreach (var property in element.EnumerateObject())
        {
            if (!CommonActionProperties.Contains(property.Name, StringComparer.Ordinal) && !allowed.Contains(property.Name, StringComparer.Ordinal))
                return null;
        }

        code = "action.id";
        if (!TryText(element, "id", MailFlowLimits.MaxIdChars, out var id))
            return null;

        code = "action.quote";
        if (!TryText(element, "quote", MaxQuoteChars, out var quote))
            return null;

        code = "action.link";
        if (!element.TryGetProperty("link", out var linkElement) || !linkElement.TryGetInt32(out var link)
            || link != 0 && !context.LinkNumbers.Contains(link))
        {
            return null;
        }

        code = "action.field." + MailFlowActionTypeIds.Get(type);
        return type switch
        {
            MailFlowActionType.OneTimeCode
                => TryText(element, "code", MaxCodeChars, out var otp) && otp.Length >= MinCodeChars && !otp.Any(char.IsWhiteSpace)
                   && TryOptionalInt(element, "expiresInMinutes", 0, MaxCodeMinutes, out var minutes)
                    ? new MailFlowOneTimeCode(id, quote, link, otp, minutes)
                    : null,
            MailFlowActionType.ReplyExpected
                => TryText(element, "text", MaxTextChars, out var text) && TryOptionalDate(element, "dueDate", out var due)
                    ? new MailFlowReplyExpected(id, quote, link, text, due)
                    : null,
            MailFlowActionType.WaitingForAnswer
                => TryText(element, "text", MaxTextChars, out var text) && TryOptionalDate(element, "dueDate", out var due)
                    ? new MailFlowWaitingForAnswer(id, quote, link, text, due)
                    : null,
            MailFlowActionType.Task
                => TryText(element, "text", MaxTextChars, out var text) && TryOptionalDate(element, "dueDate", out var due)
                    ? new MailFlowTask(id, quote, link, text, due)
                    : null,
            MailFlowActionType.CalendarEvent
                => TryText(element, "title", MaxTextChars, out var title)
                   && TryOptionalDateTime(element, "start", out var start) && start is { } eventStart
                   && TryOptionalDateTime(element, "end", out var end) && (end is null || end >= eventStart)
                   && TryOptionalText(element, "location", MaxFieldChars, out var location)
                    ? new MailFlowCalendarEvent(id, quote, link, title, eventStart, end, location)
                    : null,
            MailFlowActionType.PaymentDue
                => TryOptionalAmount(element, "amount", out var amount)
                   && TryOptionalText(element, "currency", 3, out var currency) && (currency is null || IsCurrency(currency))
                   && TryOptionalDate(element, "dueDate", out var due)
                   && TryOptionalText(element, "payee", MaxFieldChars, out var payee)
                    ? new MailFlowPaymentDue(id, quote, link, amount, currency, due, payee)
                    : null,
            MailFlowActionType.Shipment
                => TryOptionalText(element, "carrier", MaxFieldChars, out var carrier)
                   && TryText(element, "trackingNumber", MaxFieldChars, out var tracking)
                    ? new MailFlowShipment(id, quote, link, carrier, tracking)
                    : null,
            MailFlowActionType.Booking
                => element.TryGetProperty("kind", out var kindElement) && TryEnum(kindElement, MailFlowJsonContext.Default.BookingKind, out var kind)
                   && TryOptionalText(element, "reference", MaxFieldChars, out var reference)
                   && TryOptionalDateTime(element, "start", out var start)
                   && TryOptionalDateTime(element, "end", out var end) && (start is null || end is null || end >= start)
                    ? new MailFlowBooking(id, quote, link, kind, reference, start, end)
                    : null,
            MailFlowActionType.Order
                => TryOptionalText(element, "merchant", MaxFieldChars, out var merchant)
                   && TryOptionalText(element, "orderNumber", MaxFieldChars, out var orderNumber)
                    ? new MailFlowOrder(id, quote, link, merchant, orderNumber)
                    : null,
            MailFlowActionType.SecurityNotice
                => element.TryGetProperty("event", out var eventElement) && TryEnum(eventElement, MailFlowJsonContext.Default.SecurityEventKind, out var securityEvent)
                    ? new MailFlowSecurityNotice(id, quote, link, securityEvent)
                    : null,
            _ => null,
        };
    }

    private static string[] FieldsOf(MailFlowActionType type) => type switch
    {
        MailFlowActionType.OneTimeCode => ["code", "expiresInMinutes"],
        MailFlowActionType.ReplyExpected or MailFlowActionType.WaitingForAnswer or MailFlowActionType.Task => ["text", "dueDate"],
        MailFlowActionType.CalendarEvent => ["title", "start", "end", "location"],
        MailFlowActionType.PaymentDue => ["amount", "currency", "dueDate", "payee"],
        MailFlowActionType.Shipment => ["carrier", "trackingNumber"],
        MailFlowActionType.Booking => ["kind", "reference", "start", "end"],
        MailFlowActionType.Order => ["merchant", "orderNumber"],
        MailFlowActionType.SecurityNotice => ["event"],
        _ => [],
    };

    private static MailFlowItemOperation? ReadOperation(
        JsonElement element,
        MailFlowCheckContext context,
        IReadOnlyDictionary<string, MailFlowAction> actions,
        out string code)
    {
        code = "op.shape";
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty("op", out var opElement) || opElement.ValueKind != JsonValueKind.String)
            return null;

        var op = opElement.GetString();
        string[] allowed = op switch
        {
            "open" => ["op", "actionId", "title"],
            "update" => ["op", "itemId", "title", "dueDate"],
            "close" => ["op", "itemId", "quote"],
            _ => [],
        };
        if (allowed.Length == 0)
        {
            code = "op.unknown";
            return null;
        }

        code = $"op.{op}.property";
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name, StringComparer.Ordinal))
                return null;
        }

        switch (op)
        {
            case "open":
                code = "op.open.actionId";
                if (!TryText(element, "actionId", MailFlowLimits.MaxIdChars, out var actionId) || !actions.ContainsKey(actionId))
                    return null;

                code = "op.open.title";
                return TryText(element, "title", MaxTextChars, out var openTitle) ? new MailFlowOpenItemOperation(actionId, openTitle) : null;

            case "update":
                code = "op.update.itemId";
                if (!TryText(element, "itemId", MailFlowLimits.MaxIdChars, out var updateId) || !context.OpenItemIds.Contains(updateId))
                    return null;

                code = "op.update.field";
                if (!TryOptionalText(element, "title", MaxTextChars, out var title) || !TryOptionalDate(element, "dueDate", out var due))
                    return null;

                code = "op.update.empty";
                return title is null && due is null ? null : new MailFlowUpdateItemOperation(updateId, title, due);

            default:
                code = "op.close.itemId";
                if (!TryText(element, "itemId", MailFlowLimits.MaxIdChars, out var closeId) || !context.OpenItemIds.Contains(closeId))
                    return null;

                code = "op.close.quote";
                return TryText(element, "quote", MaxQuoteChars, out var closeQuote) ? new MailFlowCloseItemOperation(closeId, closeQuote) : null;
        }
    }

    private static MailFlowCheckedResult Reject(string code) => new(null, code, []);

    /// <summary>A known enum value spelled exactly as the contract writes it; numbers and other spellings are not.</summary>
    private static bool TryEnum<T>(JsonElement element, JsonTypeInfo<T> typeInfo, out T value) where T : struct, Enum
    {
        value = default;
        if (element.ValueKind != JsonValueKind.String)
            return false;

        try
        {
            value = element.Deserialize(typeInfo);
        }
        catch (JsonException)
        {
            return false;
        }

        return Enum.IsDefined(value)
               && string.Equals(JsonSerializer.Serialize(value, typeInfo), element.GetRawText(), StringComparison.Ordinal);
    }

    private static bool TryText(JsonElement element, string name, int maxLength, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
            return false;

        var text = property.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maxLength)
            return false;

        value = text;
        return true;
    }

    /// <summary>Absent or null is no value; a value present must be a non-empty string within the length.</summary>
    private static bool TryOptionalText(JsonElement element, string name, int maxLength, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
            return true;

        if (property.ValueKind != JsonValueKind.String)
            return false;

        var text = property.GetString();
        if (string.IsNullOrWhiteSpace(text) || text.Length > maxLength)
            return false;

        value = text;
        return true;
    }

    private static bool TryOptionalInt(JsonElement element, string name, int min, int max, out int? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
            return true;

        if (property.ValueKind != JsonValueKind.Number || !property.TryGetInt32(out var number) || number < min || number > max)
            return false;

        value = number;
        return true;
    }

    private static bool TryOptionalDate(JsonElement element, string name, out DateOnly? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
            return true;

        if (property.ValueKind != JsonValueKind.String
            || !DateOnly.TryParseExact(property.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }

        value = date;
        return true;
    }

    /// <summary>A local date-time without an offset, as the contract writes it.</summary>
    private static bool TryOptionalDateTime(JsonElement element, string name, out DateTime? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
            return true;

        if (property.ValueKind != JsonValueKind.String
            || !DateTime.TryParseExact(property.GetString(), DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment))
        {
            return false;
        }

        value = DateTime.SpecifyKind(moment, DateTimeKind.Unspecified);
        return true;
    }

    private static bool TryOptionalAmount(JsonElement element, string name, out decimal? value)
    {
        value = null;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
            return true;

        if (property.ValueKind != JsonValueKind.Number || !property.TryGetDecimal(out var amount) || amount <= 0)
            return false;

        value = amount;
        return true;
    }

    private static bool IsCurrency(string value) => value.Length == 3 && value.All(static c => c is >= 'A' and <= 'Z');
}

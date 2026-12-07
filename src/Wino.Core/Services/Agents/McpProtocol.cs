#nullable enable
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace Wino.Core.Services.Agents;

/// <summary>An answer to one HTTP POST: a JSON body, or none (202) for notifications and client responses.</summary>
internal sealed record McpReply(byte[]? Body, string? SessionId = null);

/// <summary>
/// The MCP message layer. MCP fixes JSON-RPC 2.0 as its envelope, so the envelope is read and written here and
/// nowhere else; the tools only see their arguments and return a <see cref="McpToolResult"/>. The server is
/// stateless: a session id only names the client in the activity list, and an unknown one is accepted.
/// </summary>
internal sealed class McpProtocol(AgentMcpTools tools, string serverVersion)
{
    public const string LatestVersion = "2025-11-25";
    private static readonly string[] SupportedVersions = [LatestVersion, "2025-06-18", "2025-03-26", "2024-11-05"];
    private const int ParseError = -32700;
    private const int InvalidRequest = -32600;
    private const int MethodNotFound = -32601;
    private const int InvalidParams = -32602;
    private const int InternalError = -32603;
    private static readonly ILogger Logger = Log.ForContext<McpProtocol>();

    private const int MaxRememberedSessions = 64;
    private readonly ConcurrentDictionary<string, string> _clients = new();
    private readonly ConcurrentQueue<string> _sessionOrder = new();

    public static bool IsSupportedVersion(string version) => Array.IndexOf(SupportedVersions, version) >= 0;

    public async Task<McpReply> HandleAsync(byte[] body, string? sessionId, CancellationToken ct)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return new McpReply(Error(null, ParseError, "The body is not JSON."));
        }

        using (document)
        {
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object)
                return new McpReply(Error(null, InvalidRequest, "Send one message per request; batches are not supported."));

            var hasId = message.TryGetProperty("id", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number;
            if (!message.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
                return new McpReply(hasId && !message.TryGetProperty("result", out _) && !message.TryGetProperty("error", out _)
                    ? Error(id, InvalidRequest, "A request needs a method.")
                    : null);

            if (!hasId)
                return new McpReply(null);

            var method = methodElement.GetString()!;
            message.TryGetProperty("params", out var parameters);
            var client = sessionId is not null && _clients.TryGetValue(sessionId, out var name) ? name : "MCP client";

            try
            {
                return method switch
                {
                    "initialize" => Initialize(id, parameters),
                    "ping" => new McpReply(Result(id, static writer => { writer.WriteStartObject(); writer.WriteEndObject(); })),
                    "tools/list" => new McpReply(Result(id, tools.WriteToolList)),
                    "tools/call" => await CallToolAsync(id, parameters, client, ct).ConfigureAwait(false),
                    _ => new McpReply(Error(id, MethodNotFound, $"Wino does not offer '{method}'."))
                };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return new McpReply(Error(id, InternalError, "Wino stopped the MCP server."));
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "An MCP request failed: {Method}.", method);
                return new McpReply(Error(id, InternalError, "Wino could not handle the request."));
            }
        }
    }

    private McpReply Initialize(JsonElement id, JsonElement parameters)
    {
        var requested = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("protocolVersion", out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
        var version = requested is not null && IsSupportedVersion(requested) ? requested : LatestVersion;

        var clientName = parameters.ValueKind == JsonValueKind.Object
            && parameters.TryGetProperty("clientInfo", out var info) && info.ValueKind == JsonValueKind.Object
            && info.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
            ? n.GetString()
            : null;

        var session = Guid.NewGuid().ToString("N");
        _clients[session] = string.IsNullOrWhiteSpace(clientName) ? "MCP client" : clientName!.Trim();
        _sessionOrder.Enqueue(session);
        while (_sessionOrder.Count > MaxRememberedSessions && _sessionOrder.TryDequeue(out var oldest))
            _clients.TryRemove(oldest, out _);

        var body = Result(id, writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("protocolVersion", version);
            writer.WriteStartObject("capabilities");
            writer.WriteStartObject("tools");
            writer.WriteBoolean("listChanged", false);
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteStartObject("serverInfo");
            writer.WriteString("name", "wino-mail");
            writer.WriteString("title", "Wino Mail");
            writer.WriteString("version", serverVersion);
            writer.WriteEndObject();
            writer.WriteString("instructions", AgentMcpTools.ServerInstructions);
            writer.WriteEndObject();
        });

        return new McpReply(body, session);
    }

    private async Task<McpReply> CallToolAsync(JsonElement id, JsonElement parameters, string client, CancellationToken ct)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            return new McpReply(Error(id, InvalidParams, "tools/call needs a tool name."));

        var name = nameElement.GetString()!;
        if (!tools.IsListed(name))
            return new McpReply(Error(id, InvalidParams, $"Wino has no tool named '{name}' with the current settings."));

        var arguments = parameters.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;
        var result = await tools.CallAsync(name, arguments, client, ct).ConfigureAwait(false);

        return new McpReply(Result(id, writer =>
        {
            writer.WriteStartObject();
            writer.WriteStartArray("content");
            writer.WriteStartObject();
            writer.WriteString("type", "text");
            writer.WriteString("text", result.Text);
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteBoolean("isError", result.IsError);
            writer.WriteEndObject();
        }));
    }

    private static byte[] Result(JsonElement id, Action<Utf8JsonWriter> writeResult)
        => Envelope(id, writer =>
        {
            writer.WritePropertyName("result");
            writeResult(writer);
        });

    private static byte[] Error(JsonElement? id, int code, string message)
        => Envelope(id, writer =>
        {
            writer.WriteStartObject("error");
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            writer.WriteEndObject();
        });

    private static byte[] Envelope(JsonElement? id, Action<Utf8JsonWriter> writeBody)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            if (id is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value)
                value.WriteTo(writer);
            else
                writer.WriteNullValue();
            writeBody(writer);
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }
}

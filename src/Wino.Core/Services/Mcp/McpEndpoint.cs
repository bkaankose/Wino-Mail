#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Serilog;
using Wino.Core.Domain.Models.Mcp;

namespace Wino.Core.Services.Mcp;

internal sealed record McpHttpReply(int Status, string Reason, byte[]? Body, string ContentType = "application/json")
{
    public static readonly McpHttpReply Accepted = new(202, "Accepted", null);
}

/// <summary>
/// Hands one posted message to the official MCP SDK and returns what it wrote. Every message gets its own stateless
/// server, so the same code serves the 2026-07-28 protocol and the versions before it.
/// </summary>
internal sealed class McpEndpoint(McpTools tools, string version)
{
    private const string StatelessVersion = "2026-07-28";
    private const string VersionMetaKey = "io.modelcontextprotocol/protocolVersion";
    private static readonly ILogger Logger = Log.ForContext<McpEndpoint>();
    private static readonly HashSet<string> KnownVersions = new(StringComparer.Ordinal) { StatelessVersion, "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

    public async Task<McpHttpReply> HandleAsync(McpConnectedApp app, HttpRequest request, CancellationToken ct)
    {
        JsonRpcMessage? message;
        var headerVersion = request.Header("MCP-Protocol-Version");
        try
        {
            using var document = JsonDocument.Parse(request.Body);
            if (HeaderProblem(document.RootElement, request, headerVersion) is { } problem)
                return problem;

            message = (JsonRpcMessage?)document.RootElement.Deserialize(McpJsonUtilities.DefaultOptions.GetTypeInfo(typeof(JsonRpcMessage)));
        }
        catch (JsonException)
        {
            return Error(null, McpErrorCode.ParseError, "The request is not a valid JSON-RPC message.");
        }

        if (message is null)
            return Error(null, McpErrorCode.InvalidRequest, "The request is empty.");

        if (headerVersion is { Length: > 0 })
            message.Context = new JsonRpcMessageContext { ProtocolVersion = headerVersion };

        await using var transport = new StreamableHttpServerTransport { Stateless = true };
        await using var server = McpServer.Create(transport, CreateOptions(app));
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var run = server.RunAsync(life.Token);
        using var answer = new MemoryStream();
        try
        {
            return await transport.HandlePostRequestAsync(message, answer, ct).ConfigureAwait(false)
                ? new McpHttpReply(200, "OK", answer.ToArray(), "text/event-stream")
                : McpHttpReply.Accepted;
        }
        finally
        {
            life.Cancel();
            try
            {
                await run.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "An MCP message ended with an error.");
            }
        }
    }

    private McpServerOptions CreateOptions(McpConnectedApp app) => new()
    {
        ServerInfo = new Implementation { Name = "wino-mail", Title = "Wino Mail", Version = version },
        ServerInstructions = McpTools.ServerInstructions,
        Capabilities = new ServerCapabilities { Tools = new ToolsCapability() },
        Handlers = new McpServerHandlers
        {
            ListToolsHandler = (_, _) => ValueTask.FromResult(new ListToolsResult { Tools = tools.List() }),
            CallToolHandler = async (context, ct) =>
            {
                if (context.Params is not { } call || !tools.Offers(call.Name))
                    throw new McpProtocolException("Unknown tool. Call tools/list again: the user can change what this app may do.", McpErrorCode.InvalidParams);

                var result = await tools.CallAsync(app, call.Name, call.Arguments, ct).ConfigureAwait(false);
                return new CallToolResult { Content = [new TextContentBlock { Text = result.Text }], IsError = result.IsError };
            }
        }
    };

    /// <summary>The 2026-07-28 protocol repeats version, method and name in headers and wants a refusal when they differ from the body.</summary>
    private static McpHttpReply? HeaderProblem(JsonElement body, HttpRequest request, string? headerVersion)
    {
        if (body.ValueKind != JsonValueKind.Object)
            return Error(null, McpErrorCode.InvalidRequest, "Send one JSON-RPC message for each request.");

        JsonElement? id = body.TryGetProperty("id", out var idValue) ? idValue : null;
        if (headerVersion is { Length: > 0 } && !KnownVersions.Contains(headerVersion))
            return Error(id, McpErrorCode.UnsupportedProtocolVersion, "Unsupported protocol version.", headerVersion);

        var hasParams = body.TryGetProperty("params", out var parameters) && parameters.ValueKind == JsonValueKind.Object;
        var bodyVersion = hasParams && parameters.TryGetProperty("_meta", out var meta) && meta.ValueKind == JsonValueKind.Object ? Text(meta, VersionMetaKey) : null;
        if (bodyVersion is not null && headerVersion is { Length: > 0 } && bodyVersion != headerVersion)
            return Error(id, McpErrorCode.HeaderMismatch, "MCP-Protocol-Version does not match the request.");

        if (headerVersion != StatelessVersion || Text(body, "method") is not { } method)
            return null;

        if (request.Header("Mcp-Method") != method)
            return Error(id, McpErrorCode.HeaderMismatch, "Mcp-Method is missing or does not match the request.");

        return method == "tools/call" && hasParams && request.Header("Mcp-Name") != Text(parameters, "name")
            ? Error(id, McpErrorCode.HeaderMismatch, "Mcp-Name is missing or does not match the request.")
            : null;
    }

    private static string? Text(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static McpHttpReply Error(JsonElement? id, McpErrorCode code, string message, string? requestedVersion = null)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            if (id is { ValueKind: JsonValueKind.String or JsonValueKind.Number } value)
                value.WriteTo(writer);
            else
                writer.WriteNullValue();
            writer.WriteStartObject("error");
            writer.WriteNumber("code", (int)code);
            writer.WriteString("message", message);
            if (requestedVersion is not null)
            {
                writer.WriteStartObject("data");
                writer.WriteStartArray("supported");
                foreach (var known in KnownVersions)
                    writer.WriteStringValue(known);
                writer.WriteEndArray();
                writer.WriteString("requested", requestedVersion);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return new McpHttpReply(400, "Bad Request", stream.ToArray());
    }
}

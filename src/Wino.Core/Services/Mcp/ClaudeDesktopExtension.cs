#nullable enable
using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Wino.Core.Services.Mcp;

/// <summary>
/// The .mcpb file for Claude Desktop, which starts local programs instead of opening a local address. Its small script
/// runs on the Node.js inside Claude Desktop and only passes messages on to Wino.
/// </summary>
internal static class ClaudeDesktopExtension
{
    public const string FileName = "Wino Mail.mcpb";

    public static async Task<string> CreateAsync(string folder, string endpoint, string key, string version)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, FileName);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        // The file holds the key.
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using var file = new FileStream(path, options);
        await using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        await AddAsync(archive, "manifest.json", CreateManifest(version)).ConfigureAwait(false);
        await AddAsync(archive, "server/index.js", Bridge
            .Replace("__ENDPOINT__", endpoint, StringComparison.Ordinal)
            .Replace("__KEY__", key, StringComparison.Ordinal)).ConfigureAwait(false);
        return path;
    }

    private static async Task AddAsync(ZipArchive archive, string name, string content)
    {
        await using var stream = await archive.CreateEntry(name).OpenAsync().ConfigureAwait(false);
        await stream.WriteAsync(new UTF8Encoding(false).GetBytes(content)).ConfigureAwait(false);
    }

    private static string CreateManifest(string version)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("manifest_version", "0.3");
            writer.WriteString("name", "wino-mail");
            writer.WriteString("display_name", "Wino Mail");
            writer.WriteString("version", ToSemanticVersion(version));
            writer.WriteString("description", "Use the mail, calendar and tasks in Wino Mail on this computer.");
            writer.WriteStartObject("author");
            writer.WriteString("name", "Wino Mail");
            writer.WriteString("url", "https://www.winomail.app");
            writer.WriteEndObject();
            writer.WriteStartObject("server");
            writer.WriteString("type", "node");
            writer.WriteString("entry_point", "server/index.js");
            writer.WriteStartObject("mcp_config");
            writer.WriteString("command", "node");
            writer.WriteStartArray("args");
            writer.WriteStringValue("${__dirname}/server/index.js");
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
            writer.WriteBoolean("tools_generated", true);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string ToSemanticVersion(string version)
        => Version.TryParse(version, out var parsed) ? string.Create(CultureInfo.InvariantCulture, $"{parsed.Major}.{parsed.Minor}.{Math.Max(parsed.Build, 0)}") : "1.0.0";

    private const string Bridge = """
        'use strict';
        // Passes MCP messages between Claude Desktop (standard input and output) and Wino Mail (a local address).
        const http = require('http');
        const url = new URL('__ENDPOINT__');
        const key = '__KEY__';
        let version = null;
        let buffer = '';

        const write = message => process.stdout.write(JSON.stringify(message) + '\n');

        function fail(message, text) {
          if (message.id !== undefined && message.method) write({ jsonrpc: '2.0', id: message.id, error: { code: -32000, message: text } });
        }

        function answer(message, type, body) {
          const parts = type.includes('text/event-stream')
            ? body.split(/\r?\n\r?\n/).map(event => event.split(/\r?\n/).filter(line => line.startsWith('data:')).map(line => line.slice(5).trim()).join('\n'))
            : [body];
          for (const part of parts) {
            if (!part.trim()) continue;
            const reply = JSON.parse(part);
            if (message.method === 'initialize' && reply.result) version = reply.result.protocolVersion;
            if (reply.error && reply.id == null) reply.id = message.id;
            write(reply);
          }
        }

        function forward(message) {
          const body = Buffer.from(JSON.stringify(message));
          const headers = { 'Content-Type': 'application/json', 'Accept': 'application/json, text/event-stream', 'Authorization': 'Bearer ' + key, 'Content-Length': body.length };
          const meta = message.params && message.params._meta;
          const wanted = (meta && meta['io.modelcontextprotocol/protocolVersion']) || version;
          if (wanted) headers['MCP-Protocol-Version'] = wanted;
          if (message.method) headers['Mcp-Method'] = message.method;
          if (message.method === 'tools/call' && message.params) headers['Mcp-Name'] = message.params.name;

          const request = http.request({ host: url.hostname, port: url.port, path: url.pathname, method: 'POST', headers }, response => {
            let text = '';
            response.setEncoding('utf8');
            response.on('data', chunk => { text += chunk; });
            response.on('end', () => {
              if (response.statusCode === 401) return fail(message, 'Wino Mail does not know this app any more. Connect Claude Desktop again in Wino Mail: Settings, MCP Server.');
              try {
                answer(message, response.headers['content-type'] || '', text);
              } catch {
                fail(message, 'Wino Mail sent an answer that is not valid.');
              }
            });
          });
          request.on('error', () => fail(message, 'Wino Mail is not running, or its MCP server is off. Ask the user to open Wino Mail and to turn it on in Settings, MCP Server.'));
          request.end(body);
        }

        process.stdin.setEncoding('utf8');
        process.stdin.on('data', chunk => {
          buffer += chunk;
          let end;
          while ((end = buffer.indexOf('\n')) >= 0) {
            const line = buffer.slice(0, end).trim();
            buffer = buffer.slice(end + 1);
            if (line) {
              try { forward(JSON.parse(line)); } catch { }
            }
          }
        });
        """;
}

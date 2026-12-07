#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Serilog;

namespace Wino.Core.Services.Agents;

/// <summary>
/// The MCP Streamable HTTP transport on the loopback interface: one endpoint, <c>/mcp</c>, that takes a POST per
/// message and answers with one JSON body. It never opens an event stream, so a GET is refused with 405 as the
/// transport allows. A raw <see cref="TcpListener"/> rather than <see cref="HttpListener"/>, which URL ACLs or policy
/// can block on Windows (the same reason as <c>OAuthLoopbackReceiver</c>).
/// </summary>
internal sealed class McpHttpServer : IAsyncDisposable
{
    private const string EndpointPath = "/mcp";
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxBodyBytes = 4 * 1024 * 1024;
    private const int MaxConnections = 16;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan FirstRequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SlotWait = TimeSpan.FromSeconds(30);
    private static readonly ILogger Logger = Log.ForContext<McpHttpServer>();

    private readonly int _port;
    private readonly Func<string> _token;
    private readonly McpProtocol _protocol;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<TcpListener> _listeners = [];
    private readonly List<Task> _acceptLoops = [];
    private readonly ConcurrentDictionary<TcpClient, Connection> _connections = new();
    private readonly SemaphoreSlim _slots = new(MaxConnections, MaxConnections);

    public McpHttpServer(int port, Func<string> token, McpProtocol protocol)
    {
        _port = port;
        _token = token;
        _protocol = protocol;
    }

    public string Endpoint => $"http://127.0.0.1:{_port}{EndpointPath}";

    /// <summary>Listens on IPv4 loopback, and on IPv6 loopback when the machine has it, since clients may resolve <c>localhost</c> to either.</summary>
    public void Start()
    {
        var ipv4 = new TcpListener(IPAddress.Loopback, _port);
        ipv4.Start();
        _listeners.Add(ipv4);

        if (Socket.OSSupportsIPv6)
        {
            try
            {
                var ipv6 = new TcpListener(IPAddress.IPv6Loopback, _port);
                ipv6.Start();
                _listeners.Add(ipv6);
            }
            catch (SocketException ex)
            {
                Logger.Debug(ex, "The MCP server listens on IPv4 loopback only.");
            }
        }

        foreach (var listener in _listeners)
            _acceptLoops.Add(Task.Run(() => AcceptLoopAsync(listener)));
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        foreach (var listener in _listeners)
            listener.Stop();

        foreach (var client in _connections.Keys)
            client.Dispose();

        try
        {
            await Task.WhenAll([.. _acceptLoops, .. _connections.Values.Select(c => c.Task)]).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or IOException)
        {
        }

        _stop.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            // A full server waits for a slot instead of refusing: keep-alive connections that sit between requests
            // are closed to make room, and a client that never sends a request loses its slot after FirstRequestTimeout.
            if (!await TakeSlotAsync().ConfigureAwait(false))
            {
                client.Dispose();
                continue;
            }

            var connection = new Connection();
            _connections[client] = connection;
            connection.Task = Task.Run(async () =>
            {
                try
                {
                    await ServeConnectionAsync(client, connection).ConfigureAwait(false);
                }
                finally
                {
                    _connections.TryRemove(client, out _);
                    client.Dispose();
                    _slots.Release();
                }
            });
        }
    }

    private async Task<bool> TakeSlotAsync()
    {
        if (_slots.Wait(0))
            return true;

        foreach (var (idleClient, state) in _connections)
        {
            if (state.BetweenRequests)
                idleClient.Dispose();
        }

        try
        {
            return await _slots.WaitAsync(SlotWait, _stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task ServeConnectionAsync(TcpClient client, Connection connection)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        var reader = new HttpRequestReader(stream);
        var first = true;

        while (!_stop.IsCancellationRequested)
        {
            HttpRequest? request;
            using (var idle = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
            {
                idle.CancelAfter(first ? FirstRequestTimeout : IdleTimeout);
                connection.BetweenRequests = !first && !reader.HasBufferedData;
                try
                {
                    request = await reader.ReadAsync(MaxHeaderBytes, MaxBodyBytes, idle.Token).ConfigureAwait(false);
                }
                catch (HttpRequestTooLargeException ex)
                {
                    if (ex.InHeaders)
                        await WriteAsync(stream, 431, "Request Header Fields Too Large", null, null, close: true).ConfigureAwait(false);
                    else
                        await WriteAsync(stream, 413, "Payload Too Large", null, null, close: true).ConfigureAwait(false);
                    return;
                }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException or SocketException or FormatException)
                {
                    return;
                }
            }

            connection.BetweenRequests = false;
            first = false;
            if (request is null)
                return;

            var keepAlive = !string.Equals(request.Header("Connection"), "close", StringComparison.OrdinalIgnoreCase);
            try
            {
                await HandleAsync(stream, request, keepAlive).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
            {
                return;
            }

            if (!keepAlive)
                return;
        }
    }

    private async Task HandleAsync(Stream stream, HttpRequest request, bool keepAlive)
    {
        if (!IsLoopbackHost(request.Header("Host")))
        {
            await WriteAsync(stream, 421, "Misdirected Request", null, null, !keepAlive).ConfigureAwait(false);
            return;
        }

        // Browsers send Origin; a page must never reach the server, even with a guessed token (DNS rebinding).
        if (request.Header("Origin") is { Length: > 0 } origin && !IsLoopbackOrigin(origin))
        {
            await WriteAsync(stream, 403, "Forbidden", null, null, !keepAlive).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(request.PathWithoutQuery, EndpointPath, StringComparison.Ordinal))
        {
            await WriteAsync(stream, 404, "Not Found", null, null, !keepAlive).ConfigureAwait(false);
            return;
        }

        if (!IsAuthorized(request.Header("Authorization")))
        {
            await WriteAsync(stream, 401, "Unauthorized", null, [("WWW-Authenticate", "Bearer")], !keepAlive).ConfigureAwait(false);
            return;
        }

        if (!string.Equals(request.Method, "POST", StringComparison.Ordinal))
        {
            await WriteAsync(stream, 405, "Method Not Allowed", null, [("Allow", "POST")], !keepAlive).ConfigureAwait(false);
            return;
        }

        if (request.Header("MCP-Protocol-Version") is { Length: > 0 } version && !McpProtocol.IsSupportedVersion(version))
        {
            await WriteAsync(stream, 400, "Bad Request", null, null, !keepAlive).ConfigureAwait(false);
            return;
        }

        var reply = await _protocol.HandleAsync(request.Body, request.Header("Mcp-Session-Id"), _stop.Token).ConfigureAwait(false);
        List<(string, string)>? headers = reply.SessionId is { } session ? [("Mcp-Session-Id", session)] : null;
        if (reply.Body is null)
            await WriteAsync(stream, 202, "Accepted", null, headers, !keepAlive).ConfigureAwait(false);
        else
            await WriteAsync(stream, 200, "OK", reply.Body, headers, !keepAlive).ConfigureAwait(false);
    }

    private bool IsAuthorized(string? authorization)
    {
        const string scheme = "Bearer ";
        if (authorization is null || !authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase))
            return false;

        var presented = Encoding.UTF8.GetBytes(authorization[scheme.Length..].Trim());
        var expected = Encoding.UTF8.GetBytes(_token());
        return CryptographicOperations.FixedTimeEquals(presented, expected);
    }

    private bool IsLoopbackHost(string? host)
        => host is not null && (host == $"127.0.0.1:{_port}" || host == $"localhost:{_port}" || host == $"[::1]:{_port}");

    private static bool IsLoopbackOrigin(string origin)
        => Uri.TryCreate(origin, UriKind.Absolute, out var uri) && (uri.IsLoopback || uri.Host == "localhost");

    private static async Task WriteAsync(Stream stream, int status, string reason, byte[]? body, IReadOnlyList<(string Name, string Value)>? headers, bool close)
    {
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
        if (body is not null)
            head.Append("Content-Type: application/json; charset=utf-8\r\n");
        head.Append("Content-Length: ").Append(body?.Length ?? 0).Append("\r\n");
        head.Append("Cache-Control: no-store\r\n");
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
                head.Append(name).Append(": ").Append(value).Append("\r\n");
        }
        head.Append(close ? "Connection: close\r\n" : "Connection: keep-alive\r\n");
        head.Append("\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString())).ConfigureAwait(false);
        if (body is { Length: > 0 })
            await stream.WriteAsync(body).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }
}

internal sealed class HttpRequestTooLargeException(bool inHeaders = false) : Exception
{
    public bool InHeaders { get; } = inHeaders;
}

internal sealed class Connection
{
    public Task Task { get; set; } = Task.CompletedTask;

    public volatile bool BetweenRequests;
}

internal sealed record HttpRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, byte[] Body)
{
    public string PathWithoutQuery => Path.IndexOf('?') is var index and >= 0 ? Path[..index] : Path;

    public string? Header(string name) => Headers.TryGetValue(name, out var value) ? value : null;
}

/// <summary>Reads HTTP/1.1 requests from one connection: the request line, headers, and a Content-Length or chunked body.</summary>
internal sealed class HttpRequestReader(Stream stream)
{
    private readonly byte[] _buffer = new byte[8192];
    private int _start;
    private int _end;

    public bool HasBufferedData => _start < _end;

    /// <summary>The next request, or null when the client closed the connection between requests.</summary>
    public async Task<HttpRequest?> ReadAsync(int maxHeaderBytes, int maxBodyBytes, CancellationToken ct)
    {
        var head = await ReadHeadAsync(maxHeaderBytes, ct).ConfigureAwait(false);
        if (head is null)
            return null;

        var lines = head.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length != 3 || !requestLine[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
            throw new FormatException("Not an HTTP/1.x request line.");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.AsSpan(1))
        {
            var colon = line.IndexOf(':');
            if (colon <= 0)
                continue;
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        byte[] body;
        if (headers.TryGetValue("Transfer-Encoding", out var encoding) && encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            body = await ReadChunkedAsync(maxBodyBytes, ct).ConfigureAwait(false);
        else if (headers.TryGetValue("Content-Length", out var lengthText) && int.TryParse(lengthText, out var length) && length > 0)
        {
            if (length > maxBodyBytes)
                throw new HttpRequestTooLargeException();
            body = await ReadExactlyAsync(length, ct).ConfigureAwait(false);
        }
        else
            body = [];

        return new HttpRequest(requestLine[0], requestLine[1], headers, body);
    }

    private async Task<string?> ReadHeadAsync(int maxHeaderBytes, CancellationToken ct)
    {
        var head = new MemoryStream();
        var matched = 0;
        while (true)
        {
            if (_start == _end)
            {
                if (!await FillAsync(ct).ConfigureAwait(false))
                {
                    if (head.Length == 0)
                        return null;
                    throw new IOException("The connection closed inside a request header.");
                }
            }

            var b = _buffer[_start++];
            head.WriteByte(b);
            matched = (matched, b) switch
            {
                (0 or 2, (byte)'\r') => matched + 1,
                (1 or 3, (byte)'\n') => matched + 1,
                (_, (byte)'\r') => 1,
                _ => 0
            };

            if (matched == 4)
                return Encoding.ASCII.GetString(head.GetBuffer(), 0, (int)head.Length - 4);

            if (head.Length > maxHeaderBytes)
                throw new HttpRequestTooLargeException(inHeaders: true);
        }
    }

    private async Task<byte[]> ReadChunkedAsync(int maxBodyBytes, CancellationToken ct)
    {
        var body = new MemoryStream();
        while (true)
        {
            var sizeLine = await ReadLineAsync(ct).ConfigureAwait(false);
            var size = int.Parse(sizeLine.Split(';')[0].Trim(), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            if (size == 0)
            {
                while ((await ReadLineAsync(ct).ConfigureAwait(false)).Length > 0) { }
                return body.ToArray();
            }

            if (body.Length + size > maxBodyBytes)
                throw new HttpRequestTooLargeException();

            body.Write(await ReadExactlyAsync(size, ct).ConfigureAwait(false));
            await ReadLineAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<string> ReadLineAsync(CancellationToken ct)
    {
        var line = new StringBuilder();
        while (true)
        {
            if (_start == _end && !await FillAsync(ct).ConfigureAwait(false))
                throw new IOException("The connection closed inside a chunked body.");

            var c = (char)_buffer[_start++];
            if (c == '\n')
                return line.ToString().TrimEnd('\r');
            if (line.Length > 1024)
                throw new FormatException("A chunk line is too long.");
            line.Append(c);
        }
    }

    private async Task<byte[]> ReadExactlyAsync(int count, CancellationToken ct)
    {
        var result = new byte[count];
        var written = 0;
        while (written < count)
        {
            if (_start == _end && !await FillAsync(ct).ConfigureAwait(false))
                throw new IOException("The connection closed inside a request body.");

            var take = Math.Min(count - written, _end - _start);
            Buffer.BlockCopy(_buffer, _start, result, written, take);
            _start += take;
            written += take;
        }

        return result;
    }

    private async Task<bool> FillAsync(CancellationToken ct)
    {
        _start = 0;
        _end = await stream.ReadAsync(_buffer, ct).ConfigureAwait(false);
        return _end > 0;
    }
}

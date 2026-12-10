using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ChipTuneStudio.App.Mcp;

/// <summary>Minimal Model Context Protocol server (JSON-RPC 2.0): initialize, ping, tools/list, tools/call.</summary>
public sealed class McpServer
{
    static readonly string[] Supported = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
    readonly StudioTools _tools;

    public McpServer(StudioTools tools) { _tools = tools; }

    /// <summary>Handles one JSON-RPC message (or batch). Returns null when no response is due.</summary>
    public string? Handle(string body)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(body); }
        catch { return Error(null, -32700, "Parse error").ToJsonString(); }

        if (node is JsonArray batch)
        {
            var replies = new JsonArray();
            foreach (var m in batch)
                if (HandleOne(m) is { } r) replies.Add(r);
            return replies.Count > 0 ? replies.ToJsonString() : null;
        }
        return HandleOne(node)?.ToJsonString();
    }

    JsonObject? HandleOne(JsonNode? msg)
    {
        if (msg is not JsonObject o) return Error(null, -32600, "Invalid request");
        bool notification = !o.ContainsKey("id");
        JsonNode? id = o["id"]?.DeepClone();
        try
        {
            if (o["method"] is not JsonValue mv || !mv.TryGetValue(out string? method) || method == null)
                return null; // a response to something we never asked - ignore
            JsonNode? result = method switch
            {
                "initialize" => Initialize(o["params"]),
                "ping" => new JsonObject(),
                "tools/list" => _tools.List(),
                "tools/call" => _tools.Call(o["params"] as JsonObject),
                _ => null,
            };
            if (notification) return null;
            if (result == null) return Error(id, -32601, "Method not found: " + method);
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        }
        catch (Exception ex)
        {
            return notification ? null : Error(id, -32603, ex.Message);
        }
    }

    static JsonObject Initialize(JsonNode? prm)
    {
        string? want = null;
        if (prm?["protocolVersion"] is JsonValue v) v.TryGetValue(out want);
        return new JsonObject
        {
            ["protocolVersion"] = want != null && Supported.Contains(want) ? want : "2025-06-18",
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "chiptune-studio", ["title"] = "ChipTune Studio", ["version"] = "1.13.0" },
            ["instructions"] =
                "Controls the ChipTune Studio desktop app: compose chiptune and polyphonic music for emulated retro console sound chips and export it as WAV or MP3. " +
                "There are two ways to compose. (1) Direct tools, good for small edits and short tunes: list_consoles -> new_song (pick a console template) -> " +
                "get_console_info for the chip's channels, limits and composing tips -> list_instruments -> write_sequence / add_notes per channel -> play. " +
                "(2) Python, best for whole songs: call get_python_api, then run_python with a script that builds the song with the bundled 'chiptune' package, " +
                "loads it into the studio and exports it; the script is kept with the song (get_script) so it can be revised and re-run. " +
                "Classic console channels are monophonic (one note at a time); the 'studio' console has 12 polyphonic tracks (8 notes each; add_channel adds more, up to 32, and set_channel polyphony raises a track to up to 32 notes) for chords and full arrangements. " +
                "Time is in steps (default 4 steps per beat, 16 per 4/4 bar). Notes are names like C4, F#3, Bb5 (C4 = middle C). " +
                "The 'studio' console is also a synthesizer: its instruments can have a resonant filter with envelope / LFO, unison / supersaw, a sub oscillator, glide, up to three oscillators with hard sync / ring modulation / noise, or a DX7-style 6-operator FM patch, and there are synthesised 808 / 909 style drum-machine kits " +
                "(upsert_instrument; 'DX ...', analog and '808 ...' / '909 ...' presets are in list_instruments; import_dx7_sysex loads the user's own .syx patches; import_sample embeds a WAV file and import_soundfont presets of an .sf2 file as instruments - also usable on the snes / amiga sample channels), and notes carry velocity. " +
                "On every console a song can have effects (set_effects: reverb, delay, chorus, compressor, look-ahead limiter), per-channel effect sends, sidechain ducking and EQ (set_channel) " +
                "and automation lanes (set_automation: volume, pan, filter cutoff, sends, master volume ...). load_example studio-synth shows all of it. " +
                "You cannot hear the result, so MEASURE it: analyze_mix returns loudness (LUFS), peak, clipping, an 8-band spectrum, per-track levels and plain-language mix hints; " +
                "export_audio and run_python results carry a short 'analysis' too. If it reports limiterOverdriven or clipping, lower track volumes or enable the limiter. " +
                "MIDI files: import_midi opens a .mid file as a new song for any console (General MIDI programs and drums are mapped to that console's instruments; the report says what was left out), " +
                "export_midi writes the notes of the song as a .mid file. " +
                "Game music: import_game_music opens an NSF (NES), SPC (SNES) or VGM / VGZ (Genesis, Master System, arcade) file as a new song - it plays the file in an emulator and reports the notes of every chip channel, the tempo (and NSF speed) and the loop - for covers and remixes. " +
                "Finish with export_audio (WAV or MP3); relative paths go to the workspace folder Documents\\ChipTune Studio.",
        };
    }

    static JsonObject Error(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0", ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };
}

/// <summary>
/// MCP "Streamable HTTP" transport (plain JSON responses, no SSE stream) on a small built-in HTTP/1.1 server.
/// It binds TCP sockets to 127.0.0.1 and ::1 only, so the port is not reachable (or even visible) from another machine.
/// (HttpListener / http.sys is deliberately not used: it opens the port on every interface and only filters by Host header.)
/// </summary>
public sealed class McpHttpHost
{
    readonly int _port;
    readonly string _token;
    readonly Func<string, string?> _handler;
    readonly List<TcpListener> _listeners = new();
    volatile bool _stopped;

    /// <param name="token">The secret every POST must present as "Authorization: Bearer &lt;token&gt;" (see <see cref="McpAuth"/>).</param>
    public McpHttpHost(int port, string token, Func<string, string?> handler) { _port = port; _token = token; _handler = handler; }

    public bool TryStart(out string? error)
    {
        error = null;
        // IPv4 loopback is mandatory (it is also how a second instance detects that the port is taken).
        var v4 = new TcpListener(IPAddress.Loopback, _port) { ExclusiveAddressUse = true };
        try { v4.Start(); }
        catch (Exception ex)
        {
            error = ex.Message;
            try { v4.Stop(); } catch { }
            return false;
        }
        _listeners.Add(v4);

        // IPv6 loopback is best effort ("localhost" resolves to ::1 first for many clients; they fall back to 127.0.0.1).
        if (Socket.OSSupportsIPv6)
        {
            var v6 = new TcpListener(IPAddress.IPv6Loopback, _port) { ExclusiveAddressUse = true };
            try { v6.Start(); _listeners.Add(v6); }
            catch { try { v6.Stop(); } catch { } }
        }

        foreach (var l in _listeners) _ = Task.Run(() => AcceptLoop(l));
        return true;
    }

    public void Stop()
    {
        _stopped = true;
        foreach (var l in _listeners) { try { l.Stop(); } catch { } }
    }

    async Task AcceptLoop(TcpListener l)
    {
        while (!_stopped)
        {
            TcpClient client;
            try { client = await l.AcceptTcpClientAsync(); }
            catch
            {
                if (_stopped) break;
                await Task.Delay(50);
                continue;
            }
            _ = Task.Run(() => ServeConnection(client));
        }
    }

    // ---- request filtering -------------------------------------------------------------------------------
    // run_python makes this endpoint an arbitrary-code-execution surface, so it must only ever answer local,
    // non-browser (or same-machine) clients:
    //  * the sockets are bound to the loopback addresses only, and the TCP peer must be a loopback address;
    //  * the Host header must be a loopback name -> defeats DNS rebinding (evil.example resolving to 127.0.0.1);
    //  * a request with an Origin header (i.e. sent by a web page) must come from a loopback http origin;
    //  * POST bodies must be application/json -> a cross-site page cannot send that without a CORS preflight,
    //    and preflights (OPTIONS) are refused without any Access-Control-Allow-* header;
    //  * loopback is shared by every user and process on the PC, so POST /mcp must also carry the per-user
    //    secret from %LOCALAPPDATA%\ChipTuneStudio\mcp-token as "Authorization: Bearer <token>" (McpAuth).
    const long MaxBodyBytes = 32L * 1024 * 1024;
    /// <summary>Bodies larger than this (or chunked) are read at most four at a time, so pending uploads cannot pin N x 32 MB.</summary>
    const long SmallBodyBytes = 256 * 1024;
    static readonly SemaphoreSlim BodyGate = new(4);
    const int MaxHeaderBytes = 64 * 1024;
    static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(120);
    static readonly TimeSpan BodyTimeout = TimeSpan.FromSeconds(60);

    static bool IsLoopbackName(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1" || host == "[::1]" || host == "::1";

    /// <summary>Host header check: localhost / 127.0.0.1 / [::1], optionally followed by :port.</summary>
    public static bool IsAllowedHost(string? hostHeader)
    {
        if (string.IsNullOrWhiteSpace(hostHeader)) return false;
        string h = hostHeader.Trim();
        string name = h;
        if (h.StartsWith('['))
        {
            int close = h.IndexOf(']');
            if (close < 0) return false;
            name = h[..(close + 1)];
            string rest = h[(close + 1)..];
            if (rest.Length > 0 && !(rest[0] == ':' && rest.Length > 1 && rest.Skip(1).All(char.IsDigit))) return false;
        }
        else
        {
            int colon = h.LastIndexOf(':');
            if (colon >= 0)
            {
                if (colon == h.Length - 1 || !h.Skip(colon + 1).All(char.IsDigit)) return false;
                name = h[..colon];
            }
        }
        return IsLoopbackName(name);
    }

    /// <summary>Origin check: only http://localhost[:port], http://127.0.0.1[:port] and http://[::1][:port] ("null" and everything else is refused).</summary>
    public static bool IsAllowedOrigin(string origin) =>
        Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttp && IsLoopbackName(u.Host) &&
        u.AbsolutePath == "/" && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.UserInfo);

    static bool IsJson(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return false;
        string media = contentType.Split(';')[0].Trim();
        return media.Equals("application/json", StringComparison.OrdinalIgnoreCase);
    }

    // ---- HTTP/1.1 ------------------------------------------------------------------------------------------

    sealed class HttpProblem(int status, string message) : Exception(message)
    {
        public int Status { get; } = status;
    }

    /// <summary>Buffered reader over the connection (lines for the head, exact byte counts for the body).</summary>
    sealed class ConnReader(Stream stream)
    {
        byte[] _buf = new byte[16 * 1024];
        int _start, _end;

        async Task<bool> FillAsync(CancellationToken ct)
        {
            if (_start == _end) _start = _end = 0;
            if (_end == _buf.Length)
            {
                if (_start > 0)
                {
                    Buffer.BlockCopy(_buf, _start, _buf, 0, _end - _start);
                    _end -= _start; _start = 0;
                }
                else Array.Resize(ref _buf, _buf.Length * 2);
            }
            int n = await stream.ReadAsync(_buf.AsMemory(_end), ct);
            if (n <= 0) return false;
            _end += n;
            return true;
        }

        /// <summary>Reads one CRLF (or LF) terminated line; null at a clean end of stream.</summary>
        public async Task<string?> ReadLineAsync(int maxBytes, CancellationToken ct)
        {
            int scanned = 0;
            while (true)
            {
                int idx = Array.IndexOf(_buf, (byte)'\n', _start + scanned, _end - _start - scanned);
                if (idx >= 0)
                {
                    int len = idx - _start;
                    if (len > maxBytes) throw new HttpProblem(431, "Request header fields too large.");
                    int textLen = len > 0 && _buf[idx - 1] == '\r' ? len - 1 : len;
                    string line = Encoding.Latin1.GetString(_buf, _start, textLen);
                    _start = idx + 1;
                    return line;
                }
                scanned = _end - _start;
                if (scanned > maxBytes) throw new HttpProblem(431, "Request header fields too large.");
                if (!await FillAsync(ct))
                {
                    if (scanned == 0) return null;
                    throw new HttpProblem(400, "Incomplete request.");
                }
            }
        }

        public async Task ReadExactAsync(MemoryStream into, long count, CancellationToken ct)
        {
            while (count > 0)
            {
                if (_start == _end && !await FillAsync(ct)) throw new HttpProblem(400, "Incomplete request body.");
                int take = (int)Math.Min(count, _end - _start);
                into.Write(_buf, _start, take);
                _start += take;
                count -= take;
            }
        }
    }

    sealed record Reply(int Status, string? ContentType = null, string? Text = null, string? Allow = null, string? Authenticate = null);

    async Task ServeConnection(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                using var stream = client.GetStream();
                var reader = new ConnReader(stream);
                bool keepAlive = true;
                while (keepAlive && !_stopped)
                {
                    Reply reply;
                    try
                    {
                        (reply, keepAlive) = await ServeRequest(reader, stream, remote);
                        if (reply.Status == 0) return;   // the client closed the connection between requests
                    }
                    catch (HttpProblem p)
                    {
                        reply = new Reply(p.Status, "text/plain", p.Message);
                        keepAlive = false;
                    }
                    await WriteReply(stream, reply, keepAlive);
                }
            }
            catch { /* connection reset, timeout or shutdown: nothing to answer */ }
        }
    }

    /// <summary>Reads one request and produces its reply. keepAlive is false whenever the body was not consumed.</summary>
    async Task<(Reply reply, bool keepAlive)> ServeRequest(ConnReader reader, Stream stream, IPAddress? remote)
    {
        string method, target;
        bool http11;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var idle = new CancellationTokenSource(IdleTimeout))
        {
            int budget = MaxHeaderBytes;
            string? requestLine;
            do
            {
                requestLine = await reader.ReadLineAsync(budget, idle.Token);
                if (requestLine == null) return (new Reply(0), false);
            } while (requestLine.Length == 0);   // tolerate stray blank lines before a request (RFC 9112 2.2)
            budget -= requestLine.Length + 2;

            var parts = requestLine.Split(' ');
            if (parts.Length != 3 || parts[0].Length == 0 || parts[1].Length == 0 || !parts[2].StartsWith("HTTP/1.", StringComparison.Ordinal))
                throw new HttpProblem(400, "Bad request line.");
            method = parts[0];
            target = parts[1];
            http11 = parts[2] != "HTTP/1.0";

            while (true)
            {
                if (budget <= 0) throw new HttpProblem(431, "Request header fields too large.");
                string line = await reader.ReadLineAsync(budget, idle.Token) ?? throw new HttpProblem(400, "Incomplete request.");
                if (line.Length == 0) break;
                budget -= line.Length + 2;
                int colon = line.IndexOf(':');
                if (colon <= 0 || char.IsWhiteSpace(line[0]) || char.IsWhiteSpace(line[colon - 1])) throw new HttpProblem(400, "Bad header line.");
                string name = line[..colon], value = line[(colon + 1)..].Trim();
                if (headers.TryGetValue(name, out var existing))
                {
                    // Repeating one of the headers the security checks rely on is never legitimate.
                    if (name.Equals("Host", StringComparison.OrdinalIgnoreCase) || name.Equals("Origin", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) || name.Equals(McpAuth.ChallengeHeader, StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) || name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        throw new HttpProblem(400, $"Duplicate {name} header.");
                    value = existing + ", " + value;
                }
                headers[name] = value;
            }
        }

        string? H(string name) => headers.TryGetValue(name, out var v) ? v : null;
        bool keepAlive = http11
            ? !(H("Connection")?.Contains("close", StringComparison.OrdinalIgnoreCase) ?? false)
            : (H("Connection")?.Contains("keep-alive", StringComparison.OrdinalIgnoreCase) ?? false);

        bool chunked = H("Transfer-Encoding") is { } te && te.Contains("chunked", StringComparison.OrdinalIgnoreCase);
        long contentLength = 0;
        if (H("Content-Length") is { } cl)
        {
            if (chunked || !long.TryParse(cl, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out contentLength))
                throw new HttpProblem(400, "Bad Content-Length.");
        }
        bool hasBody = chunked || contentLength > 0;

        // --- who is asking? (checked before a single body byte is read) ---
        if (remote == null || !IPAddress.IsLoopback(remote) || !IsAllowedHost(H("Host")))
            return (new Reply(403, "text/plain", "Forbidden: this MCP server only answers requests addressed to localhost."), keepAlive && !hasBody);
        var origin = H("Origin");
        if (!string.IsNullOrEmpty(origin) && !IsAllowedOrigin(origin))
            return (new Reply(403, "text/plain", "Forbidden: cross-origin requests are not allowed."), keepAlive && !hasBody);

        string path = target;
        if (Uri.TryCreate(target, UriKind.Absolute, out var abs) && abs.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)) path = abs.AbsolutePath;
        int q = path.IndexOf('?');
        if (q >= 0) path = path[..q];

        bool isMcp = path is "/mcp" or "/mcp/";
        switch (method)
        {
            case "POST" or "DELETE" when !isMcp:
                return (new Reply(404, "text/plain", "Not found: the MCP endpoint is POST /mcp."), keepAlive && !hasBody);
            case "POST" or "DELETE" when !McpAuth.IsAuthorized(H("Authorization"), _token):
                return (new Reply(401, "text/plain",
                    "Unauthorized: send the studio's token as 'Authorization: Bearer <token>' (the COPY CLAUDE CODE CMD button in the studio copies the full command).",
                    Authenticate: "Bearer"), keepAlive && !hasBody);
            case "POST":
            {
                if (!IsJson(H("Content-Type")))
                    return (new Reply(415, "text/plain", "Unsupported Media Type: POST bodies must be Content-Type: application/json."), keepAlive && !hasBody);
                if (contentLength > MaxBodyBytes)
                    return (new Reply(413, "text/plain", "Payload too large."), false);

                if (hasBody && http11 && (H("Expect")?.Contains("100-continue", StringComparison.OrdinalIgnoreCase) ?? false))
                    await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"));

                string body;
                using (var timeout = new CancellationTokenSource(BodyTimeout))
                // The buffer grows as bytes really arrive: a declared Content-Length alone must not allocate 32 MB.
                using (var ms = new MemoryStream(chunked ? 4096 : (int)Math.Min(contentLength, 64 * 1024)))
                {
                    bool gated = chunked || contentLength > SmallBodyBytes;
                    if (gated)
                    {
                        try { await BodyGate.WaitAsync(timeout.Token); }
                        catch (OperationCanceledException) { return (new Reply(503, "text/plain", "Busy: too many large requests at once."), false); }
                    }
                    try
                    {
                        if (chunked) await ReadChunked(reader, ms, timeout.Token);
                        else await reader.ReadExactAsync(ms, contentLength, timeout.Token);
                    }
                    finally { if (gated) BodyGate.Release(); }
                    body = new UTF8Encoding(false).GetString(ms.GetBuffer(), 0, (int)ms.Length);
                }
                if (body.Length > 0 && body[0] == '﻿') body = body[1..];

                // Tool calls can take minutes (run_python): run them off the connection's async flow.
                string? result = await Task.Run(() => _handler(body));
                return (result == null ? new Reply(202) : new Reply(200, "application/json", result), keepAlive);
            }
            case "GET" when path == "/":
                return (new Reply(200, "text/plain", "ChipTune Studio MCP server. Endpoint: POST /mcp"), keepAlive && !hasBody);
            case "GET" when path == McpAuth.InstancePath:
            {
                // Lets a --mcp-stdio bridge check that this port really belongs to a ChipTune Studio of the same user
                // (one that knows the token) before it forwards anything - see McpStdioHost.IsStudioInstance.
                string? nonce = H(McpAuth.ChallengeHeader);
                if (!McpAuth.IsNonce(nonce)) return (new Reply(400, "text/plain", "Bad challenge."), keepAlive && !hasBody);
                return (new Reply(200, "text/plain", McpAuth.Proof(_token, _port, nonce!)), keepAlive && !hasBody);
            }
            case "DELETE":
                return (new Reply(200), keepAlive && !hasBody);
            case "OPTIONS":
                // CORS preflight: refuse, and never send Access-Control-Allow-* headers.
                return (new Reply(403), keepAlive && !hasBody);
            default:
                return (new Reply(405, Allow: "POST"), keepAlive && !hasBody);
        }
    }

    static async Task ReadChunked(ConnReader reader, MemoryStream into, CancellationToken ct)
    {
        while (true)
        {
            string line = await reader.ReadLineAsync(1024, ct) ?? throw new HttpProblem(400, "Incomplete request body.");
            int semi = line.IndexOf(';');
            if (semi >= 0) line = line[..semi];
            if (!long.TryParse(line.Trim(), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out long size) || size < 0)
                throw new HttpProblem(400, "Bad chunk size.");
            if (size == 0)
            {
                // trailers (ignored) up to the terminating blank line
                while ((await reader.ReadLineAsync(8192, ct) ?? "").Length > 0) { }
                return;
            }
            // (not "into.Length + size > Max": a chunk size near long.MaxValue would overflow and slip through)
            if (size > MaxBodyBytes - into.Length) throw new HttpProblem(413, "Payload too large.");
            await reader.ReadExactAsync(into, size, ct);
            string end = await reader.ReadLineAsync(16, ct) ?? throw new HttpProblem(400, "Incomplete request body.");
            if (end.Length != 0) throw new HttpProblem(400, "Bad chunk terminator.");
        }
    }

    static string Reason(int status) => status switch
    {
        200 => "OK", 202 => "Accepted", 400 => "Bad Request", 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found",
        405 => "Method Not Allowed", 413 => "Content Too Large", 415 => "Unsupported Media Type",
        431 => "Request Header Fields Too Large", 503 => "Service Unavailable",
        _ => "Internal Server Error",
    };

    static async Task WriteReply(Stream stream, Reply reply, bool keepAlive)
    {
        byte[] body = reply.Text == null ? Array.Empty<byte>() : Encoding.UTF8.GetBytes(reply.Text);
        var head = new StringBuilder(256);
        head.Append("HTTP/1.1 ").Append(reply.Status).Append(' ').Append(Reason(reply.Status)).Append("\r\n");
        if (reply.ContentType != null)
            head.Append("Content-Type: ").Append(reply.ContentType).Append(reply.ContentType.StartsWith("text/", StringComparison.Ordinal) ? "; charset=utf-8" : "").Append("\r\n");
        if (reply.Allow != null) head.Append("Allow: ").Append(reply.Allow).Append("\r\n");
        if (reply.Authenticate != null) head.Append("WWW-Authenticate: ").Append(reply.Authenticate).Append("\r\n");
        head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        head.Append("X-Content-Type-Options: nosniff\r\n");
        head.Append("Connection: ").Append(keepAlive ? "keep-alive" : "close").Append("\r\n\r\n");
        byte[] headBytes = Encoding.ASCII.GetBytes(head.ToString());
        byte[] all = new byte[headBytes.Length + body.Length];
        Buffer.BlockCopy(headBytes, 0, all, 0, headBytes.Length);
        Buffer.BlockCopy(body, 0, all, headBytes.Length, body.Length);
        await stream.WriteAsync(all);
        await stream.FlushAsync();
    }
}

/// <summary>MCP stdio transport (newline-delimited JSON) for clients that launch the app themselves, e.g. Claude Desktop.</summary>
public static class McpStdioHost
{
    static (StreamReader, StreamWriter) Open() => (
        new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)),
        new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" });

    public static void Run(McpServer server)
    {
        try
        {
            var (reader, writer) = Open();
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (server.Handle(line) is { } reply) writer.WriteLine(reply);
            }
        }
        catch { /* stdin closed or unavailable */ }
    }

    static HttpClient Client(int port, TimeSpan timeout) =>
        // 127.0.0.1, not "localhost": the instance check is the IPv4 bind, and ::1 may belong to some other program.
        new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = timeout };

    /// <summary>
    /// True when the program listening on 127.0.0.1:port is a ChipTune Studio that knows this user's token: it must answer a
    /// random challenge with the matching HMAC. Any other program on the port (or another user's studio) fails, and learns nothing.
    /// </summary>
    public static bool IsStudioInstance(int port, string token)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (attempt > 0) Thread.Sleep(600);   // the other instance may still be starting
            try
            {
                string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
                using var http = Client(port, TimeSpan.FromSeconds(3));
                using var req = new HttpRequestMessage(HttpMethod.Get, McpAuth.InstancePath.TrimStart('/'));
                req.Headers.Add(McpAuth.ChallengeHeader, nonce);
                using var resp = http.Send(req, HttpCompletionOption.ResponseHeadersRead);
                if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength is not (> 0 and < 1024)) continue;
                string proof = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult().Trim();
                if (McpAuth.FixedEquals(proof, McpAuth.Proof(token, port, nonce))) return true;
            }
            catch { /* nothing there, not HTTP, too slow: not a studio */ }
        }
        return false;
    }

    /// <summary>A JSON-RPC error for every request (message with an id) in <paramref name="line"/>; null for notifications and garbage.</summary>
    static string? ErrorFor(string line, string message)
    {
        static JsonObject? One(JsonNode? m, string message) => m is JsonObject o && o.ContainsKey("id") && o.ContainsKey("method")
            ? new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = o["id"]?.DeepClone(),
                ["error"] = new JsonObject { ["code"] = -32603, ["message"] = message },
            }
            : null;
        try
        {
            var node = JsonNode.Parse(line);
            if (node is JsonArray batch)
            {
                var replies = new JsonArray();
                foreach (var m in batch)
                    if (One(m, message) is { } r) replies.Add(r);
                return replies.Count > 0 ? replies.ToJsonString() : null;
            }
            return One(node, message)?.ToJsonString();
        }
        catch { return null; }
    }

    /// <summary>
    /// Forward stdio messages to an already running instance's HTTP endpoint (verified with <see cref="IsStudioInstance"/> first).
    /// Tool calls can run for many minutes (run_python, long exports), so there is no client-side timeout; a call that cannot be
    /// delivered is answered with a JSON-RPC error and the bridge keeps going.
    /// </summary>
    public static void RunProxy(int port, string token)
    {
        try
        {
            var (reader, writer) = Open();
            using var http = Client(port, Timeout.InfiniteTimeSpan);
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string? reply;
                try
                {
                    using var content = new StringContent(line, Encoding.UTF8, "application/json");
                    using var resp = http.PostAsync("mcp", content).GetAwaiter().GetResult();
                    string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    bool json = string.Equals(resp.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase);
                    if (resp.IsSuccessStatusCode && (json || string.IsNullOrWhiteSpace(body)))
                        reply = body.ReplaceLineEndings(" ");   // one message per line
                    else
                        // never put a foreign body (an HTML error page, a 401 text...) on the MCP channel
                        reply = ErrorFor(line, $"The running ChipTune Studio answered HTTP {(int)resp.StatusCode} instead of an MCP reply.");
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
                {
                    reply = ErrorFor(line, "The running ChipTune Studio is not reachable (was its window closed?): " + ex.GetBaseException().Message);
                }
                if (!string.IsNullOrWhiteSpace(reply)) writer.WriteLine(reply);
            }
        }
        catch { /* stdin/stdout closed */ }
    }
}

/// <summary>
/// The shared secret that authenticates MCP clients to the HTTP endpoint. It is created once per Windows user and kept in
/// %LOCALAPPDATA%\ChipTuneStudio\mcp-token (a folder only that user can read), so registrations survive restarts and a
/// --mcp-stdio bridge of the same user can find it. Other users / sandboxed processes on the PC cannot read it.
/// </summary>
public static class McpAuth
{
    public const string ChallengeHeader = "X-ChipTune-Challenge";
    public const string InstancePath = "/instance";

    public static string TokenPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChipTuneStudio", "mcp-token");

    static bool IsToken(string? t) => t is { Length: 64 } && t.All(Uri.IsHexDigit);

    static string? TryRead()
    {
        try
        {
            string t = File.ReadAllText(TokenPath).Trim();
            return IsToken(t) ? t : null;
        }
        catch { return null; }
    }

    /// <summary>The user's token; generated (32 random bytes, hex) and stored on first use.</summary>
    public static string LoadOrCreateToken()
    {
        if (TryRead() is { } existing) return existing;
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TokenPath)!);
            try
            {
                using var f = new FileStream(TokenPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                f.Write(Encoding.ASCII.GetBytes(token));
            }
            catch (IOException)
            {
                // another instance created it in the same moment (use theirs), or the file holds garbage (replace it)
                Thread.Sleep(50);
                if (TryRead() is { } theirs) return theirs;
                File.WriteAllText(TokenPath, token);
            }
        }
        catch { /* profile not writable: the token still works for this run (HTTP clients get it from the COPY button) */ }
        return token;
    }

    public static bool FixedEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    /// <summary>Checks an Authorization header of the form "Bearer &lt;token&gt;" in constant time.</summary>
    public static bool IsAuthorized(string? header, string token)
    {
        if (header == null) return false;
        header = header.Trim();
        const string scheme = "Bearer ";
        return header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) && FixedEquals(header[scheme.Length..].Trim(), token);
    }

    public static bool IsNonce(string? nonce) => nonce is { Length: >= 16 and <= 128 } && nonce.All(Uri.IsHexDigit);

    /// <summary>Proof of knowing the token for a caller-chosen nonce. The port is mixed in so the answer of one instance cannot be replayed for another.</summary>
    public static string Proof(string token, int port, string nonce) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes($"chiptune-studio-instance:{port}:{nonce}")));
}

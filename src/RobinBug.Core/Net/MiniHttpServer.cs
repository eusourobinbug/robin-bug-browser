using System.Net;
using System.Net.Sockets;
using System.Text;

namespace RobinBug.Core.Net;

/// <summary>
/// Servidor HTTP/1.1 mínimo em 127.0.0.1, usado pelos testes automatizados e pelo modo de medição
/// (--bench) do bloqueador. Responde a qualquer Host (ex.: ads.localhost, site.localhost), suporta
/// Range/If-Range, ETag e atraso artificial. Não é para uso em produção.
/// </summary>
public sealed class MiniHttpServer : IDisposable
{
    public sealed class Request
    {
        public required string Method { get; init; }
        public required string Path { get; init; }
        public required string Host { get; init; }
        public required Dictionary<string, string> Headers { get; init; }
    }

    public sealed class Response
    {
        public int Status { get; set; } = 200;
        public string ContentType { get; set; } = "text/html; charset=utf-8";
        public byte[] Body { get; set; } = Array.Empty<byte>();
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Suporte a Range (206) quando o pedido trouxer Range.</summary>
        public bool AllowRanges { get; set; }
        public string? ETag { get; set; }
        public string? LastModified { get; set; }
        /// <summary>Atraso antes de responder (simula rede lenta).</summary>
        public int DelayMs { get; set; }
        /// <summary>Limite de envio em bytes/s (0 = sem limite) — útil para pausar no meio.</summary>
        public int SendBytesPerSecond { get; set; }

        public static Response Html(string html) => new() { Body = Encoding.UTF8.GetBytes(html) };
        public static Response Text(string text, string type) => new() { Body = Encoding.UTF8.GetBytes(text), ContentType = type };
        public static Response NotFound() => new() { Status = 404, Body = Encoding.UTF8.GetBytes("not found"), ContentType = "text/plain" };
    }

    private readonly TcpListener _listener;
    private readonly Func<Request, Response> _handler;
    private readonly CancellationTokenSource _cts = new();
    public int Port { get; }
    public int RequestCount;
    public List<string> Log { get; } = new();

    public MiniHttpServer(Func<Request, Response> handler, int port = 0)
    {
        _handler = handler;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptLoop();
    }

    public string Url(string path, string host = "localhost") => $"http://{host}:{Port}{path}";

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(_cts.Token); }
            catch { return; }
            _ = Task.Run(() => Handle(client));
        }
    }

    private async Task Handle(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            while (!_cts.IsCancellationRequested)
            {
                var head = await ReadHead(stream);
                if (head is null) return;
                var lines = head.Split("\r\n");
                var parts = lines[0].Split(' ');
                if (parts.Length < 2) return;
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in lines.Skip(1))
                {
                    var c = l.IndexOf(':');
                    if (c > 0) headers[l[..c].Trim()] = l[(c + 1)..].Trim();
                }
                var host = headers.TryGetValue("Host", out var h) ? h.Split(':')[0] : "localhost";
                var req = new Request { Method = parts[0], Path = parts[1], Host = host, Headers = headers };
                Interlocked.Increment(ref RequestCount);
                lock (Log) Log.Add($"{req.Method} {host}{req.Path}");

                Response resp;
                try { resp = _handler(req); }
                catch (Exception ex) { resp = new Response { Status = 500, Body = Encoding.UTF8.GetBytes(ex.Message), ContentType = "text/plain" }; }

                if (resp.DelayMs > 0) await Task.Delay(resp.DelayMs, _cts.Token);
                await Write(stream, req, resp);
                if (headers.TryGetValue("Connection", out var conn) && conn.Equals("close", StringComparison.OrdinalIgnoreCase)) return;
            }
        }
        catch { }
    }

    private static async Task<string?> ReadHead(NetworkStream s)
    {
        var buf = new List<byte>(1024);
        var one = new byte[1];
        while (true)
        {
            var n = await s.ReadAsync(one);
            if (n == 0) return null;
            buf.Add(one[0]);
            var c = buf.Count;
            if (c >= 4 && buf[c - 4] == '\r' && buf[c - 3] == '\n' && buf[c - 2] == '\r' && buf[c - 1] == '\n')
                return Encoding.ASCII.GetString(buf.ToArray(), 0, c - 4);
            if (c > 64 * 1024) return null;
        }
    }

    private async Task Write(NetworkStream s, Request req, Response resp)
    {
        var body = resp.Body;
        var status = resp.Status;
        long start = 0, end = body.Length - 1;
        var partial = false;

        if (resp.AllowRanges && status == 200 && req.Headers.TryGetValue("Range", out var range) && range.StartsWith("bytes="))
        {
            var ifRangeOk = true;
            if (req.Headers.TryGetValue("If-Range", out var ifr))
                ifRangeOk = ifr == resp.ETag || ifr == resp.LastModified;
            if (ifRangeOk)
            {
                var spec = range[6..].Split('-');
                if (long.TryParse(spec[0], out var from))
                {
                    if (from >= body.Length)
                    {
                        status = 416;
                    }
                    else
                    {
                        start = from;
                        if (spec.Length > 1 && long.TryParse(spec[1], out var to)) end = Math.Min(to, body.Length - 1);
                        partial = true; status = 206;
                    }
                }
            }
        }

        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {Reason(status)}\r\n");
        sb.Append($"Content-Type: {resp.ContentType}\r\n");
        if (resp.AllowRanges) sb.Append("Accept-Ranges: bytes\r\n");
        if (resp.ETag is not null) sb.Append($"ETag: {resp.ETag}\r\n");
        if (resp.LastModified is not null) sb.Append($"Last-Modified: {resp.LastModified}\r\n");
        foreach (var kv in resp.Headers) sb.Append($"{kv.Key}: {kv.Value}\r\n");
        sb.Append("Cache-Control: no-store\r\n");
        if (status == 416)
        {
            sb.Append($"Content-Range: bytes */{body.Length}\r\nContent-Length: 0\r\n\r\n");
            await s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
            return;
        }
        var len = partial ? end - start + 1 : body.Length;
        if (partial) sb.Append($"Content-Range: bytes {start}-{end}/{body.Length}\r\n");
        sb.Append($"Content-Length: {len}\r\n\r\n");
        await s.WriteAsync(Encoding.ASCII.GetBytes(sb.ToString()));
        if (req.Method == "HEAD") return;

        var offset = (int)start;
        var remaining = (int)len;
        var chunk = resp.SendBytesPerSecond > 0 ? Math.Max(512, resp.SendBytesPerSecond / 20) : 65536;
        while (remaining > 0)
        {
            var n = Math.Min(chunk, remaining);
            await s.WriteAsync(body.AsMemory(offset, n), _cts.Token);
            offset += n; remaining -= n;
            if (resp.SendBytesPerSecond > 0) await Task.Delay(50, _cts.Token);
        }
    }

    private static string Reason(int code) => code switch
    {
        200 => "OK", 206 => "Partial Content", 403 => "Forbidden", 404 => "Not Found", 416 => "Range Not Satisfiable", 500 => "Server Error", _ => "Status",
    };

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
    }
}

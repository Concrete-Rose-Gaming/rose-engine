using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Rose.Server;

/// <summary>
/// A page in the browser that shows how a server is doing, with the same as JSON (<c>/status.json</c>) and for Prometheus
/// (<c>/metrics</c>). It only shows: nothing on the server can be changed through it. It has no password, so it listens
/// on the server's own machine unless told otherwise; from elsewhere, look at it through SSH.
/// </summary>
public sealed class StatusServer : IDisposable
{
    private static readonly byte[] PageHtml = ReadPage();
    private readonly StatusBoard _board;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _open = new(32);

    public StatusServer(StatusBoard board, IPEndPoint at)
    {
        _board = board;
        _listener = new TcpListener(at);
    }

    public IPEndPoint EndPoint => (IPEndPoint)_listener.LocalEndpoint;

    public void Start()
    {
        try { _listener.Start(); }
        catch (SocketException ex) { throw new InvalidOperationException($"Could not open the status page on {EndPoint} ({ex.Message})", ex); }
        _ = Accept();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Dispose();
    }

    private static byte[] ReadPage()
    {
        using var stream = typeof(StatusServer).Assembly.GetManifestResourceStream("status.html")!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await _open.WaitAsync(_stop.Token).ConfigureAwait(false);
                _ = Serve(await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { _open.Release(); }
        }
    }

    private async Task Serve(TcpClient client)
    {
        using var closing = client;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(5000);
            var stream = client.GetStream();
            var request = await ReadHead(stream, timeout.Token).ConfigureAwait(false);
            var line = request.Split("\r\n", 2)[0].Split(' ');
            if (line.Length < 3) return;
            // Only by its address or as localhost: a page elsewhere can point a name of its own at this one, and read it from a browser on this machine.
            var (status, type, body) = !IsForUs(request) ? ("403 Forbidden", "text/plain", "Open this page by its address"u8.ToArray())
                : line[0] != "GET" ? ("405 Method Not Allowed", "text/plain", "This page only shows"u8.ToArray())
                : line[1].Split('?')[0] switch
                {
                    "/" => ("200 OK", "text/html; charset=utf-8", PageHtml),
                    "/status.json" => ("200 OK", "application/json", JsonSerializer.SerializeToUtf8Bytes(_board.Page(), StatusJson.Default.StatusPage)),
                    "/metrics" => ("200 OK", "text/plain; version=0.0.4", Encoding.UTF8.GetBytes(_board.Now.ToMetrics())),
                    _ => ("404 Not Found", "text/plain", "There is nothing here"u8.ToArray()),
                };
            var head = $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), timeout.Token).ConfigureAwait(false);
            await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException) { } // the browser went away
        finally { _open.Release(); }
    }

    private static bool IsForUs(string request)
    {
        foreach (var line in request.Split("\r\n"))
        {
            if (!line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) continue;
            var host = line[5..].Trim();
            var colon = host.LastIndexOf(':');
            if (colon > host.LastIndexOf(']')) host = host[..colon];
            return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || IPAddress.TryParse(host.Trim('[', ']'), out _);
        }
        return false;
    }

    private static async Task<string> ReadHead(NetworkStream stream, CancellationToken cancel)
    {
        var buffer = new byte[8192];
        var count = 0;
        while (count < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(count), cancel).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
            if (buffer.AsSpan(0, count).IndexOf("\r\n\r\n"u8) >= 0) break;
        }
        return Encoding.ASCII.GetString(buffer, 0, count);
    }
}

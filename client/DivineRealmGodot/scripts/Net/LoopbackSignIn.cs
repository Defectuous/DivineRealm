using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DivineRealm.Client.Net;

/// <summary>
/// Receives the sign-in token from the browser. We listen on a free port on this
/// computer only (127.0.0.1), open the browser at the server's sign-in page with
/// returnUrl = http://127.0.0.1:PORT/callback, and wait for the browser to be redirected
/// there with ?token=... . The page it shows tells the player to return to the game.
///
/// A raw TcpListener is used instead of HttpListener because it needs no admin rights
/// on Windows and works the same on other platforms.
/// </summary>
public sealed class LoopbackSignIn : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0); // port 0 = "any free port"

    public LoopbackSignIn() => _listener.Start();

    public string ReturnUrl => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}/callback";

    /// <summary>Waits (up to <paramref name="timeout"/>) for the browser to bring back a token.</summary>
    public async Task<string> WaitForTokenAsync(TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource(timeout);
        while (true)
        {
            using TcpClient client = await _listener.AcceptTcpClientAsync(cancel.Token);
            await using NetworkStream stream = client.GetStream();

            // The first line of an HTTP request: "GET /callback?token=abc HTTP/1.1"
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            string requestLine = await reader.ReadLineAsync(cancel.Token) ?? "";
            string[] parts = requestLine.Split(' ');
            string? token = parts.Length >= 2 ? QueryValue(parts[1], "token") : null;

            string page = token is null
                ? "<h2>Waiting for sign-in...</h2>"
                : "<h2>Signed in to DIVINE REALM.</h2><p>You can close this tab and return to the game.</p>";
            byte[] html = Encoding.UTF8.GetBytes($"<!DOCTYPE html><html><body style=\"font-family:sans-serif;background:#14161c;color:#e6e2d6;padding:40px\">{page}</body></html>");
            string headers = $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {html.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), cancel.Token);
            await stream.WriteAsync(html, cancel.Token);

            if (token is not null) return token; // other requests (e.g. /favicon.ico) are ignored
        }
    }

    private static string? QueryValue(string pathAndQuery, string key)
    {
        int q = pathAndQuery.IndexOf('?');
        if (q < 0 || !pathAndQuery.StartsWith("/callback")) return null;
        foreach (string pair in pathAndQuery[(q + 1)..].Split('&'))
        {
            string[] kv = pair.Split('=', 2);
            if (kv.Length == 2 && kv[0] == key) return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }

    public void Dispose() => _listener.Stop();
}

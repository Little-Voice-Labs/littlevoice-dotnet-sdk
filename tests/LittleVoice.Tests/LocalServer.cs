using System.Net;
using System.Net.Sockets;

namespace LittleVoice.Tests;

/// <summary>A request a <see cref="LocalServer"/> received.</summary>
public sealed record ServedRequest(string Method, string Path, WebHeaderCollection Headers, byte[] Body)
{
    public string BodyText => System.Text.Encoding.UTF8.GetString(Body);
}

/// <summary>A real HTTP server on 127.0.0.1 (a free port), for tests that need the network stack.</summary>
public sealed class LocalServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Func<HttpListenerContext, Task> _handle;
    private readonly Task _loop;

    public LocalServer(Func<HttpListenerContext, Task> handle)
    {
        _handle = handle;
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        Port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        BaseUrl = $"http://127.0.0.1:{Port}";
        _listener.Prefixes.Add(BaseUrl + "/");
        _listener.Start();
        _loop = Task.Run(LoopAsync);
    }

    public int Port { get; }
    public string BaseUrl { get; }
    public List<ServedRequest> Requests { get; } = new();

    private async Task LoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception) when (!_listener.IsListening)
            {
                return;
            }
            catch (HttpListenerException)
            {
                return;
            }
            using var body = new MemoryStream();
            await context.Request.InputStream.CopyToAsync(body);
            lock (Requests)
            {
                Requests.Add(new ServedRequest(context.Request.HttpMethod, context.Request.Url!.AbsolutePath,
                    (WebHeaderCollection)context.Request.Headers, body.ToArray()));
            }
            try
            {
                await _handle(context);
                context.Response.Close();
            }
            catch (Exception)
            {
                try { context.Response.Abort(); } catch (Exception) { /* client went away */ }
            }
        }
    }

    public static async Task WriteAsync(HttpListenerContext context, int status, byte[] body, string contentType = "application/octet-stream")
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body);
    }

    public static Task WriteJsonAsync(HttpListenerContext context, int status, string json)
        => WriteAsync(context, status, System.Text.Encoding.UTF8.GetBytes(json), "application/json");

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
        try { _loop.Wait(TimeSpan.FromSeconds(5)); } catch (Exception) { /* stopped */ }
    }
}

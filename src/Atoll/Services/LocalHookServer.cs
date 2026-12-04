using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Atoll.Services;

public sealed class LocalHookServer : IDisposable
{
    private readonly SettingsService _settings;
    private readonly ClaudeCodeService _claude;
    private readonly NotificationService _notifications;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;

    public bool IsRunning { get; private set; }
    public string BaseUrl => $"http://127.0.0.1:{_settings.Current.LocalHookPort}/";

    public LocalHookServer(SettingsService settings, ClaudeCodeService claude, NotificationService notifications)
    {
        _settings = settings;
        _claude = claude;
        _notifications = notifications;
    }

    public void Start()
    {
        if (IsRunning) return;
        try
        {
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl);
            _listener.Start();
            IsRunning = true;
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
        }
        catch
        {
            IsRunning = false;
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null && _listener.IsListening)
        {
            try
            {
                var ctx = await _listener.GetContextAsync();
                _ = Task.Run(() => HandleRequestAsync(ctx, ct), ct);
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            var req = ctx.Request;
            var path = req.Url?.AbsolutePath?.TrimEnd('/').ToLowerInvariant() ?? "";

            if (req.HttpMethod == "GET" && path == "/api/health")
            {
                await WriteJsonAsync(ctx.Response, 200, new JsonObject
                {
                    ["app"] = "Atoll",
                    ["status"] = "ok",
                    ["port"] = _settings.Current.LocalHookPort,
                    ["windowsNotifications"] = _notifications.IsWindowsCaptureActive
                });
                return;
            }

            if (req.HttpMethod == "POST")
            {
                using var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8);
                var body = await reader.ReadToEndAsync(ct);
                JsonObject json;
                try
                {
                    json = string.IsNullOrWhiteSpace(body)
                        ? new JsonObject()
                        : JsonNode.Parse(body)?.AsObject() ?? new JsonObject();
                }
                catch
                {
                    json = new JsonObject();
                }

                if (path == "/api/notify")
                {
                    var app = json["app"]?.GetValue<string>() ?? "Notification";
                    var title = json["title"]?.GetValue<string>() ?? app;
                    var msg = json["body"]?.GetValue<string>() ?? json["message"]?.GetValue<string>() ?? "";
                    var item = _notifications.PushLocalNotification(app, title, msg);
                    await WriteJsonAsync(ctx.Response, 200, new JsonObject { ["ok"] = true, ["id"] = item.Id });
                    return;
                }

                if (path == "/api/claude/hook")
                {
                    var ev = req.QueryString["event"] ?? "Hook";
                    var result = await _claude.HandleClaudeHookAsync(ev, json, ct);
                    await WriteJsonAsync(ctx.Response, 200, result);
                    return;
                }

                if (path == "/api/agent/event")
                {
                    var wait = string.Equals(req.QueryString["wait"], "true", StringComparison.OrdinalIgnoreCase);
                    var result = await _claude.HandleGenericAgentEventAsync(json, wait, ct);
                    await WriteJsonAsync(ctx.Response, 200, result);
                    return;
                }
            }

            await WriteJsonAsync(ctx.Response, 404, new JsonObject { ["error"] = "Not found" });
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(ctx.Response, 500, new JsonObject { ["error"] = ex.Message });
            }
            catch { }
        }
    }

    private static async Task WriteJsonAsync(HttpListenerResponse resp, int statusCode, JsonNode node)
    {
        resp.StatusCode = statusCode;
        resp.ContentType = "application/json; charset=utf-8";
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    public void Dispose()
    {
        IsRunning = false;
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }
    }
}

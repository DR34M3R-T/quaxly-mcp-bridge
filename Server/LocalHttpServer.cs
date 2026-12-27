using System.Net;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using Quaxly.McpBridge.Decks;
using Quaxly.McpBridge.Diagnostics;
using Quaxly.McpBridge.Match.Actions;
using Quaxly.McpBridge.Match.Lifecycle;
using Quaxly.McpBridge.Match.State;

namespace Quaxly.McpBridge.Server;

internal sealed class LocalHttpServer
{
    private readonly int _port;
    private TcpListener? _listener;
    private volatile bool _running;

    public LocalHttpServer(int port)
    {
        _port = port;
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _listener = new TcpListener(IPAddress.Loopback, _port);
        _listener.Start();

        var thread = new Thread(AcceptLoop)
        {
            IsBackground = true,
            Name = "Quaxly.McpBridge.Http"
        };
        thread.Start();
        Metadata.Log.Info($"LocalHttpServer listening on http://127.0.0.1:{_port}/");
    }

    private void AcceptLoop()
    {
        while (_running && _listener is not null)
        {
            try
            {
                var client = _listener.AcceptTcpClient();
                ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
            }
            catch (SocketException) when (!_running)
            {
                break;
            }
            catch (Exception ex)
            {
                Metadata.Log.Error($"Accept error: {ex.Message}");
            }
        }
    }

    private static void HandleClient(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            client.ReceiveTimeout = 5000;
            client.SendTimeout = 5000;

            try
            {
                var (method, path, body) = ReadHttpRequest(stream);
                if (method is null || path is null)
                {
                    WriteJsonResponse(stream, 400, new { ok = false, error = "Malformed HTTP request" });
                    return;
                }

                var route = path.Split('?')[0];
                var query = ParseQueryString(path);
                object payload;
                int statusCode = 200;

                switch ($"{method.ToUpperInvariant()} {route}")
                {
                    case "GET /health":
                        payload = RunOnMainThread(() => ClientContext.BuildHealthPayload());
                        break;
                    case "GET /poll":
                        payload = RunOnMainThread(() => BoardSerializer.BuildPollPayload());
                        break;
                    case "GET /state":
                    {
                        int? since = query.TryGetValue("since", out var sVal) && int.TryParse(sVal, out var parsedSince)
                            ? parsedSince
                            : null;
                        bool includeSelf = query.TryGetValue("includeSelf", out var incVal) && bool.TryParse(incVal, out var parsedInc) && parsedInc;
                        payload = RunOnMainThread(() => BoardSerializer.BuildStatePayload(since, includeSelf));
                        break;
                    }
                    case "GET /events":
                    {
                        int since = query.TryGetValue("since", out var sVal) && int.TryParse(sVal, out var parsedSince)
                            ? parsedSince
                            : 0;
                        bool includeSelf = query.TryGetValue("includeSelf", out var incVal) && bool.TryParse(incVal, out var parsedInc) && parsedInc;
                        payload = RunOnMainThread(() => BattleLogTracker.BuildEventsPayload(since, includeSelf));
                        break;
                    }
                    case "GET /actions":
                        payload = RunOnMainThread(() => ActionExecutor.GetActionsPayload());
                        break;
                    case "POST /action":
                        payload = RunOnMainThread(() => ActionExecutor.ExecuteAction(body));
                        break;
                    case "POST /match/return-lobby":
                        payload = ReturnToLobbyController.ReturnToLobby(body);
                        break;
                    case "GET /decks":
                    {
                        bool includeCards = query.TryGetValue("includeCards", out var icVal) && bool.TryParse(icVal, out var parsedIc) && parsedIc;
                        query.TryGetValue("deckId", out var filterDeckId);
                        query.TryGetValue("deckName", out var filterDeckName);
                        int page = query.TryGetValue("page", out var pVal) && int.TryParse(pVal, out var parsedPage) ? parsedPage : 1;
                        int pageSize = query.TryGetValue("pageSize", out var psVal) && int.TryParse(psVal, out var parsedPs) ? parsedPs : 20;
                        bool? validStandard = query.TryGetValue("validStandard", out var vsVal) && bool.TryParse(vsVal, out var parsedVs)
                            ? parsedVs
                            : (bool?)null;
                        payload = RunOnMainThread(() => DeckController.GetDecksPayload(includeCards, filterDeckId, filterDeckName, page, pageSize, validStandard));
                        break;
                    }
                    case "POST /decks/select":
                        payload = DeckController.SelectDeck(body);
                        break;
                    case "POST /decks/test":
                        payload = MatchLauncher.StartTestDeck(body);
                        break;
                    case "POST /decks/matchmaking":
                        payload = MatchLauncher.StartMatchmaking(body);
                        break;
                    case "GET /collection":
                    {
                        query.TryGetValue("query", out var qVal);
                        var ids = query.TryGetValue("ids", out var idsVal)
                            ? idsVal.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            : Array.Empty<string>();
                        query.TryGetValue("set", out var setVal);
                        query.TryGetValue("format", out var fmtVal);
                        query.TryGetValue("category", out var catVal);
                        bool ownedOnly = !query.TryGetValue("ownedOnly", out var ooVal) || !bool.TryParse(ooVal, out var parsedOo) || parsedOo;
                        int limit = query.TryGetValue("limit", out var limVal) && int.TryParse(limVal, out var parsedLim) ? parsedLim : 30;
                        payload = RunOnMainThread(() => DeckMutationController.SearchCollectionPayload(qVal, ids, setVal, fmtVal, catVal, ownedOnly, limit));
                        break;
                    }
                    case "POST /decks/create":
                        payload = DeckMutationController.CreateDeck(body);
                        break;
                    case "POST /decks/update":
                        payload = RunOnMainThread(() => DeckMutationController.UpdateDeck(body));
                        break;
                    case "POST /decks/delete":
                        payload = RunOnMainThread(() => DeckMutationController.DeleteDeck(body));
                        break;
                    case "GET /cards":
                    {
                        var ids = query.TryGetValue("ids", out var idsVal)
                            ? idsVal.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            : Array.Empty<string>();
                        var names = query.TryGetValue("names", out var namesVal)
                            ? namesVal.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            : Array.Empty<string>();
                        payload = RunOnMainThread(() => CardInfoService.BuildCardInfoPayload(ids, names));
                        break;
                    }
                    case "GET /debug/snapshot":
                        payload = RunOnMainThread(() => DebugSnapshot.CaptureSnapshot("http_snapshot", saveToHistory: false));
                        break;
                    case "GET /debug/marks":
                    {
                        int limit = query.TryGetValue("limit", out var limVal) && int.TryParse(limVal, out var parsedLim) ? parsedLim : 20;
                        payload = DebugSnapshot.GetMarksPayload(limit);
                        break;
                    }
                    default:
                        statusCode = 404;
                        payload = new { ok = false, error = $"Unknown route: {method} {route}" };
                        break;
                }

                WriteJsonResponse(stream, statusCode, payload);
            }
            catch (Exception ex)
            {
                try
                {
                    WriteJsonResponse(stream, 500, new { ok = false, error = ex.Message });
                }
                catch
                {
                    // ignore broken pipe
                }
            }
        }
    }

    private static T RunOnMainThread<T>(Func<T> func)
    {
        if (!UnityMainThreadDispatcher.Exists())
        {
            return func();
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        UnityMainThreadDispatcher.Instance().Enqueue(() =>
        {
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        if (!tcs.Task.Wait(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("Timed out waiting for Unity main thread.");
        }
        return tcs.Task.GetAwaiter().GetResult();
    }

    private static (string? method, string? path, string body) ReadHttpRequest(NetworkStream stream)
    {
        var buffer = new byte[8192];
        using var ms = new MemoryStream();

        int headerEnd = -1;
        while (headerEnd < 0)
        {
            int read = stream.Read(buffer, 0, buffer.Length);
            if (read <= 0) break;
            ms.Write(buffer, 0, read);
            var raw = Encoding.ASCII.GetString(ms.GetBuffer(), 0, (int)ms.Length);
            headerEnd = raw.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (ms.Length > 1024 * 1024) break;
        }

        if (headerEnd < 0) return (null, null, string.Empty);

        var allBytes = ms.ToArray();
        var headerText = Encoding.ASCII.GetString(allBytes, 0, headerEnd);
        var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
        if (lines.Length == 0) return (null, null, string.Empty);

        var reqParts = lines[0].Split(' ');
        if (reqParts.Length < 2) return (null, null, string.Empty);

        int contentLength = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                int.TryParse(lines[i].Substring("Content-Length:".Length).Trim(), out contentLength);
            }
        }

        int bodyStart = headerEnd + 4;
        int alreadyHave = allBytes.Length - bodyStart;
        using var bodyStream = new MemoryStream();
        if (alreadyHave > 0)
        {
            bodyStream.Write(allBytes, bodyStart, Math.Min(alreadyHave, contentLength > 0 ? contentLength : alreadyHave));
        }

        while (bodyStream.Length < contentLength)
        {
            int remaining = contentLength - (int)bodyStream.Length;
            int read = stream.Read(buffer, 0, Math.Min(buffer.Length, remaining));
            if (read <= 0) break;
            bodyStream.Write(buffer, 0, read);
        }

        var body = Encoding.UTF8.GetString(bodyStream.ToArray());
        return (reqParts[0], reqParts[1], body);
    }

    private static readonly JsonSerializerSettings CompactJsonSettings = new()
    {
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Ignore
    };

    private static void WriteJsonResponse(NetworkStream stream, int statusCode, object payload)
    {
        var json = JsonConvert.SerializeObject(payload, CompactJsonSettings);
        var bodyBytes = Encoding.UTF8.GetBytes(json);
        var statusText = statusCode switch
        {
            200 => "OK",
            400 => "Bad Request",
            404 => "Not Found",
            _ => "Internal Server Error"
        };
        var headers =
            $"HTTP/1.1 {statusCode} {statusText}\r\n" +
            "Content-Type: application/json; charset=utf-8\r\n" +
            $"Content-Length: {bodyBytes.Length}\r\n" +
            "Connection: close\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(headers);
        stream.Write(headerBytes, 0, headerBytes.Length);
        stream.Write(bodyBytes, 0, bodyBytes.Length);
        stream.Flush();
    }

    private static Dictionary<string, string> ParseQueryString(string path)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var qIndex = path.IndexOf('?');
        if (qIndex < 0 || qIndex >= path.Length - 1) return result;

        var query = path.Substring(qIndex + 1);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eqIndex = part.IndexOf('=');
            if (eqIndex <= 0) continue;
            var key = Uri.UnescapeDataString(part.Substring(0, eqIndex).Replace('+', ' '));
            var value = Uri.UnescapeDataString(part.Substring(eqIndex + 1).Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }
}

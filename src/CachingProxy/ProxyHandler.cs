using System.Collections.Concurrent;
using System.Net;

namespace CachingProxy;

/// <summary>
/// Forwards a request to the origin and caches successful GET responses by path and query.
/// </summary>
public sealed class ProxyHandler(HttpClient httpClient, string originUrl, ILogger<ProxyHandler> logger)
{
    // Headers that describe one connection, not the message; a proxy must not pass them on.
    private static readonly HashSet<string> HopByHopHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Connection", "Keep-Alive", "Proxy-Authenticate", "Proxy-Authorization",
        "TE", "Trailer", "Transfer-Encoding", "Upgrade"
    };

    private readonly ConcurrentDictionary<string, CachedResponse> _cache = new();

    public int CachedCount => _cache.Count;

    public void ClearCache() => _cache.Clear();

    public async Task HandleAsync(HttpContext context)
    {
        var requestPath = context.Request.Path + context.Request.QueryString;
        var isCacheable = HttpMethods.IsGet(context.Request.Method);
        logger.LogInformation("Received {Method} {Path}", context.Request.Method, requestPath);

        if (isCacheable && _cache.TryGetValue(requestPath, out var cached))
        {
            logger.LogInformation("Serving from cache");
            await WriteAsync(context, cached, "HIT");
            return;
        }

        using var originRequest = CreateOriginRequest(context, requestPath);

        try
        {
            using var originResponse = await httpClient.SendAsync(originRequest, context.RequestAborted);
            var response = new CachedResponse(
                (int)originResponse.StatusCode,
                originResponse.Headers.Concat(originResponse.Content.Headers)
                    .Where(h => !HopByHopHeaders.Contains(h.Key))
                    .Select(h => KeyValuePair.Create(h.Key, h.Value.ToArray()))
                    .ToArray(),
                await originResponse.Content.ReadAsByteArrayAsync(context.RequestAborted));

            if (isCacheable && originResponse.IsSuccessStatusCode)
            {
                _cache[requestPath] = response;
            }

            await WriteAsync(context, response, "MISS");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !context.RequestAborted.IsCancellationRequested)
        {
            logger.LogError(ex, "Error forwarding {Path}", requestPath);
            context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
            await context.Response.WriteAsync("Error forwarding request.");
        }
    }

    private HttpRequestMessage CreateOriginRequest(HttpContext context, string requestPath)
    {
        var originRequest = new HttpRequestMessage(new HttpMethod(context.Request.Method), originUrl + requestPath);

        if (context.Request.ContentLength > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
        {
            originRequest.Content = new StreamContent(context.Request.Body);
        }

        foreach (var header in context.Request.Headers)
        {
            if (header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) || HopByHopHeaders.Contains(header.Key))
                continue;

            // Content headers (Content-Type, Content-Length) belong on the content, not the request.
            if (!originRequest.Headers.TryAddWithoutValidation(header.Key, [.. header.Value]))
            {
                originRequest.Content?.Headers.TryAddWithoutValidation(header.Key, [.. header.Value]);
            }
        }

        return originRequest;
    }

    private static async Task WriteAsync(HttpContext context, CachedResponse response, string cacheStatus)
    {
        context.Response.StatusCode = response.StatusCode;
        foreach (var (name, values) in response.Headers)
        {
            context.Response.Headers[name] = values;
        }
        context.Response.Headers["X-Cache"] = cacheStatus;
        await context.Response.Body.WriteAsync(response.Body, context.RequestAborted);
    }

    private sealed record CachedResponse(int StatusCode, KeyValuePair<string, string[]>[] Headers, byte[] Body);
}

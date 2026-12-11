using System.Collections.Concurrent;
using System.Net;

namespace CachingProxy;

/// <summary>
/// Forwards a request to the origin and caches successful responses by path and query.
/// </summary>
public sealed class ProxyHandler(HttpClient httpClient, string originUrl, ILogger<ProxyHandler> logger)
{
    private readonly ConcurrentDictionary<string, byte[]> _cache = new();

    public int CachedCount => _cache.Count;

    public void ClearCache() => _cache.Clear();

    public async Task HandleAsync(HttpContext context)
    {
        var requestPath = context.Request.Path + context.Request.QueryString;
        logger.LogInformation("Received request: {Path}", requestPath);

        if (_cache.TryGetValue(requestPath, out var cachedResponse))
        {
            logger.LogInformation("Serving from cache");
            context.Response.Headers["X-Cache"] = "HIT";
            await context.Response.Body.WriteAsync(cachedResponse);
            return;
        }

        var originRequest = new HttpRequestMessage
        {
            RequestUri = new Uri(originUrl + requestPath),
            Method = new HttpMethod(context.Request.Method)
        };

        foreach (var header in context.Request.Headers)
        {
            if (!header.Key.Equals("Host", StringComparison.OrdinalIgnoreCase))
            {
                originRequest.Headers.TryAddWithoutValidation(header.Key, [.. header.Value]);
            }
        }

        try
        {
            var originResponse = await httpClient.SendAsync(originRequest);
            var responseBody = await originResponse.Content.ReadAsByteArrayAsync();

            if (originResponse.IsSuccessStatusCode)
            {
                _cache[requestPath] = responseBody;
            }

            foreach (var header in originResponse.Headers)
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }

            foreach (var header in originResponse.Content.Headers)
            {
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }

            context.Response.StatusCode = (int)originResponse.StatusCode;
            context.Response.Headers["X-Cache"] = "MISS";
            await context.Response.Body.WriteAsync(responseBody);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error forwarding {Path}", requestPath);
            context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
            await context.Response.WriteAsync("Error forwarding request.");
        }
    }
}

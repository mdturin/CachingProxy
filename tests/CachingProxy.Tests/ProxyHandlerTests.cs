using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace CachingProxy.Tests;

public class ProxyHandlerTests
{
    private const string Origin = "http://origin.test";

    private readonly StubOrigin _origin = new();
    private readonly ProxyHandler _proxy;

    public ProxyHandlerTests()
    {
        _proxy = new ProxyHandler(new HttpClient(_origin), Origin, NullLogger<ProxyHandler>.Instance);
    }

    [Fact]
    public async Task First_request_goes_to_the_origin()
    {
        _origin.Respond(HttpStatusCode.OK, "{\"id\":1}", "application/json");

        var response = await SendAsync("GET", "/products/1");

        Assert.Equal(200, response.StatusCode);
        Assert.Equal("MISS", response.Headers["X-Cache"]);
        Assert.Equal("{\"id\":1}", response.Body);
        Assert.Equal($"{Origin}/products/1", _origin.Requests.Single().RequestUri!.ToString());
    }

    [Fact]
    public async Task Repeated_request_is_served_from_the_cache()
    {
        _origin.Respond(HttpStatusCode.OK, "cached body");
        await SendAsync("GET", "/products/1");

        var response = await SendAsync("GET", "/products/1");

        Assert.Equal("HIT", response.Headers["X-Cache"]);
        Assert.Equal("cached body", response.Body);
        Assert.Single(_origin.Requests);
    }

    [Fact]
    public async Task Query_string_is_part_of_the_cache_key()
    {
        _origin.Respond(HttpStatusCode.OK, "page");

        await SendAsync("GET", "/products", "?page=1");
        await SendAsync("GET", "/products", "?page=2");

        Assert.Equal(2, _origin.Requests.Count);
    }

    [Fact]
    public async Task Error_responses_are_not_cached()
    {
        _origin.Respond(HttpStatusCode.NotFound, "missing");

        await SendAsync("GET", "/nope");
        var second = await SendAsync("GET", "/nope");

        Assert.Equal(404, second.StatusCode);
        Assert.Equal(2, _origin.Requests.Count);
    }

    [Fact]
    public async Task Origin_failure_returns_bad_gateway()
    {
        _origin.Fail();

        var response = await SendAsync("GET", "/products/1");

        Assert.Equal(502, response.StatusCode);
    }

    [Fact]
    public async Task ClearCache_empties_the_cache()
    {
        _origin.Respond(HttpStatusCode.OK, "x");
        await SendAsync("GET", "/a");

        _proxy.ClearCache();
        await SendAsync("GET", "/a");

        Assert.Equal(1, _proxy.CachedCount);
        Assert.Equal(2, _origin.Requests.Count);
    }

    [Fact]
    public async Task Cache_hit_keeps_the_original_headers()
    {
        _origin.Respond(HttpStatusCode.OK, "{}", "application/json");
        _origin.ExtraResponseHeaders["ETag"] = "\"v1\"";
        await SendAsync("GET", "/items");

        var hit = await SendAsync("GET", "/items");

        Assert.Equal("HIT", hit.Headers["X-Cache"]);
        Assert.Equal("\"v1\"", hit.Headers["ETag"]);
        Assert.StartsWith("application/json", hit.Headers["Content-Type"]);
    }

    [Fact]
    public async Task Only_GET_responses_are_cached()
    {
        _origin.Respond(HttpStatusCode.OK, "created");

        await SendAsync("POST", "/orders", body: "{}");
        await SendAsync("POST", "/orders", body: "{}");
        await SendAsync("GET", "/orders");

        Assert.Equal(3, _origin.Requests.Count);
    }

    [Fact]
    public async Task Request_body_and_content_type_are_forwarded()
    {
        _origin.Respond(HttpStatusCode.OK, "ok");

        await SendAsync("POST", "/orders", body: "{\"qty\":2}");

        Assert.Equal("{\"qty\":2}", _origin.RequestBodies.Single());
        Assert.Equal("application/json", _origin.Requests.Single().Content!.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Hop_by_hop_headers_from_the_origin_are_not_copied()
    {
        _origin.Respond(HttpStatusCode.OK, "chunked");
        _origin.ExtraResponseHeaders["Transfer-Encoding"] = "chunked";
        _origin.ExtraResponseHeaders["Connection"] = "close";

        var response = await SendAsync("GET", "/stream");

        Assert.False(response.Headers.ContainsKey("Transfer-Encoding"));
        Assert.False(response.Headers.ContainsKey("Connection"));
    }

    [Theory]
    [InlineData("Authorization", "Bearer user-a")]
    [InlineData("Cookie", "session=user-a")]
    public async Task Requests_with_credentials_are_not_cached(string header, string value)
    {
        _origin.Respond(HttpStatusCode.OK, "user a's data");

        await SendAsync("GET", "/me", headers: new() { [header] = value });
        await SendAsync("GET", "/me");

        Assert.Equal(2, _origin.Requests.Count);
    }

    [Theory]
    [InlineData("Set-Cookie", "session=abc")]
    [InlineData("Cache-Control", "private")]
    [InlineData("Cache-Control", "no-store")]
    [InlineData("Vary", "Accept-Language")]
    public async Task Responses_marked_private_are_not_cached(string header, string value)
    {
        _origin.Respond(HttpStatusCode.OK, "personal");
        _origin.ExtraResponseHeaders[header] = value;

        await SendAsync("GET", "/me");
        await SendAsync("GET", "/me");

        Assert.Equal(2, _origin.Requests.Count);
    }

    [Fact]
    public async Task Accept_Encoding_is_part_of_the_cache_key()
    {
        _origin.Respond(HttpStatusCode.OK, "body");
        _origin.ExtraResponseHeaders["Vary"] = "Accept-Encoding";

        await SendAsync("GET", "/a", headers: new() { ["Accept-Encoding"] = "gzip" });
        await SendAsync("GET", "/a");
        var hit = await SendAsync("GET", "/a");

        Assert.Equal(2, _origin.Requests.Count);
        Assert.Equal("HIT", hit.Headers["X-Cache"]);
    }

    [Fact]
    public async Task Range_requests_are_not_cached()
    {
        _origin.Respond(HttpStatusCode.PartialContent, "first bytes");

        await SendAsync("GET", "/video", headers: new() { ["Range"] = "bytes=0-9" });
        _origin.Respond(HttpStatusCode.OK, "whole file");
        var full = await SendAsync("GET", "/video");

        Assert.Equal(200, full.StatusCode);
        Assert.Equal("whole file", full.Body);
    }

    [Fact]
    public async Task Only_200_responses_are_cached()
    {
        _origin.Respond(HttpStatusCode.Created, "created");

        await SendAsync("GET", "/b");
        await SendAsync("GET", "/b");

        Assert.Equal(2, _origin.Requests.Count);
    }

    private async Task<ProxyResult> SendAsync(string method, string path, string query = "", string? body = null, Dictionary<string, string>? headers = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        foreach (var (name, value) in headers ?? [])
        {
            context.Request.Headers[name] = value;
        }
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        if (body is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Request.Body = new MemoryStream(bytes);
            context.Request.ContentLength = bytes.Length;
            context.Request.ContentType = "application/json";
        }

        var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await _proxy.HandleAsync(context);

        return new ProxyResult(
            context.Response.StatusCode,
            context.Response.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            Encoding.UTF8.GetString(responseBody.ToArray()));
    }

    private sealed record ProxyResult(int StatusCode, Dictionary<string, string> Headers, string Body);

    /// <summary>An origin server that records requests and answers with a canned response.</summary>
    private sealed class StubOrigin : HttpMessageHandler
    {
        private Func<HttpResponseMessage>? _respond;

        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string?> RequestBodies { get; } = [];
        public Dictionary<string, string> ExtraResponseHeaders { get; } = [];

        public void Respond(HttpStatusCode status, string body, string contentType = "text/plain") =>
            _respond = () => new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType)
            };

        public void Fail() => _respond = () => throw new HttpRequestException("origin down");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            RequestBodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
            var response = _respond!();
            foreach (var (name, value) in ExtraResponseHeaders)
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }
            return response;
        }
    }
}

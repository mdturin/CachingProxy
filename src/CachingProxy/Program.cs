using System.Net;
using CachingProxy;

if (!CommandLineOptions.TryParse(args, out var options) || options is null)
{
    Console.WriteLine("Usage: caching-proxy --port <number> --origin <url>");
    Console.WriteLine("       caching-proxy --clear-cache");
    return;
}

if (options.ClearCache)
{
    await SendClearCacheRequest(options.Port);
    return;
}

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseUrls($"http://*:{options.Port}");
builder.Services.AddHttpClient();
builder.Services.AddSingleton(services => new ProxyHandler(
    services.GetRequiredService<IHttpClientFactory>().CreateClient(),
    options.OriginUrl!,
    services.GetRequiredService<ILogger<ProxyHandler>>()));

var app = builder.Build();
var proxy = app.Services.GetRequiredService<ProxyHandler>();

Console.WriteLine($"Caching proxy server started on port {options.Port}");
Console.WriteLine($"Forwarding requests to origin: {options.OriginUrl}");

app.Map("/admin/clear-cache", admin => admin.Run(context =>
{
    proxy.ClearCache();
    Console.WriteLine("Cache cleared via administrative endpoint.");
    context.Response.StatusCode = (int)HttpStatusCode.OK;
    return context.Response.WriteAsync("Cache cleared.");
}));

app.Run(proxy.HandleAsync);

await app.RunAsync();

static async Task SendClearCacheRequest(int port)
{
    using var httpClient = new HttpClient();
    try
    {
        Console.WriteLine("Sending request to clear cache...");
        var response = await httpClient.GetAsync($"http://localhost:{port}/admin/clear-cache");
        Console.WriteLine(response.IsSuccessStatusCode
            ? "Cache successfully cleared."
            : $"Failed to clear cache. Server responded with status code: {response.StatusCode}");
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"Error sending clear cache request: {ex.Message}");
    }
}

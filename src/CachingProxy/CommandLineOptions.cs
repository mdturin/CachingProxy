namespace CachingProxy;

/// <summary>
/// Parses <c>--port &lt;number&gt; --origin &lt;url&gt;</c> or <c>--clear-cache</c>.
/// </summary>
public sealed record CommandLineOptions(int Port, string? OriginUrl, bool ClearCache)
{
    /// <summary>Port that <c>--clear-cache</c> sends its request to.</summary>
    public const int DefaultPort = 3000;

    public static bool TryParse(string[] args, out CommandLineOptions? options)
    {
        options = null;

        if (args is ["--clear-cache"])
        {
            options = new CommandLineOptions(DefaultPort, null, ClearCache: true);
            return true;
        }

        if (args.Length != 4)
            return false;

        var port = 0;
        string? originUrl = null;

        for (var i = 0; i < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "--port" when int.TryParse(args[i + 1], out var parsed):
                    port = parsed;
                    break;
                case "--origin":
                    originUrl = args[i + 1].TrimEnd('/');
                    break;
                default:
                    return false;
            }
        }

        if (port <= 0 || !IsHttpUrl(originUrl))
            return false;

        options = new CommandLineOptions(port, originUrl, ClearCache: false);
        return true;
    }

    private static bool IsHttpUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

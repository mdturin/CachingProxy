namespace CachingProxy.Tests;

public class CommandLineOptionsTests
{
    [Fact]
    public void Parses_port_and_origin_and_trims_the_trailing_slash()
    {
        Assert.True(CommandLineOptions.TryParse(["--port", "3000", "--origin", "http://dummyjson.com/"], out var options));

        Assert.Equal(new CommandLineOptions(3000, "http://dummyjson.com", ClearCache: false), options);
    }

    [Fact]
    public void Accepts_the_arguments_in_any_order()
    {
        Assert.True(CommandLineOptions.TryParse(["--origin", "http://example.com", "--port", "8080"], out var options));

        Assert.Equal(8080, options!.Port);
    }

    [Fact]
    public void Clear_cache_uses_the_default_port()
    {
        Assert.True(CommandLineOptions.TryParse(["--clear-cache"], out var options));

        Assert.Equal(new CommandLineOptions(CommandLineOptions.DefaultPort, null, ClearCache: true), options);
    }

    [Theory]
    [InlineData]
    [InlineData("--port", "3000")]
    [InlineData("--port", "abc", "--origin", "http://example.com")]
    [InlineData("--port", "0", "--origin", "http://example.com")]
    [InlineData("--port", "3000", "--target", "http://example.com")]
    [InlineData("--clear-cache", "--port", "3000")]
    [InlineData("--port", "3000", "--origin", "example.com")]
    [InlineData("--port", "3000", "--origin", "ftp://example.com")]
    public void Rejects_invalid_arguments(params string[] args)
    {
        Assert.False(CommandLineOptions.TryParse(args, out var options));
        Assert.Null(options);
    }
}

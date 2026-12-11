# Caching Proxy

[![CI](https://github.com/mdturin/CachingProxy/actions/workflows/ci.yml/badge.svg)](https://github.com/mdturin/CachingProxy/actions/workflows/ci.yml)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE.txt)

A caching HTTP proxy in ASP.NET Core. It forwards requests to an origin server, caches shared GET responses, and serves repeats from memory. Built for the [roadmap.sh caching server](https://roadmap.sh/projects/caching-server) project.

```
client ──► proxy :3000 ──(MISS)──► origin
              │  ▲
              └──┘ HIT: same status, headers and body from the in-memory cache
```

## Usage

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
# Start the proxy on port 3000 in front of https://dummyjson.com
dotnet run --project src/CachingProxy -- --port 3000 --origin https://dummyjson.com

curl -i http://localhost:3000/products/1   # X-Cache: MISS
curl -i http://localhost:3000/products/1   # X-Cache: HIT

# Clear the cache: over HTTP, or from a second terminal
curl http://localhost:3000/admin/clear-cache
dotnet run --project src/CachingProxy -- --clear-cache   # talks to port 3000
```

| Argument | Meaning |
|---|---|
| `--port <number>` | Port the proxy listens on |
| `--origin <url>` | Server to forward requests to |
| `--clear-cache` | Ask a running proxy on port 3000 to empty its cache, then exit |

## Cache behaviour

- Only **GET** responses with status **200** are cached. Other methods always go to the origin.
- Nothing meant for one user is cached: requests with `Authorization`, `Cookie` or `Range`, and responses with `Set-Cookie`, `Cache-Control: private` / `no-store`, or a `Vary` on anything but `Accept-Encoding`.
- The cache key is the path, query string and `Accept-Encoding`, so `/products?page=1` and `?page=2`, or gzip and plain bodies, are cached apart.
- A hit replays the original **status code, headers and body**, with `X-Cache: HIT`. A forwarded response has `X-Cache: MISS`.
- Request bodies and their `Content-Type` are forwarded. Hop-by-hop headers (`Connection`, `Transfer-Encoding`, …) are not passed on.
- If the origin cannot be reached, the proxy answers **502 Bad Gateway**. `--origin` must be an absolute `http` or `https` URL.

## Limits

This is a learning project, not a production proxy:

- The cache lives in memory with no size cap or expiry. Clear it with the admin endpoint.
- `/admin/clear-cache` has no authentication, and the proxy listens on all interfaces. Run it on a trusted network only.

## Code

```
src/CachingProxy/
  Program.cs              wires up the host, the admin endpoint and the --clear-cache command
  CommandLineOptions.cs   parses --port / --origin / --clear-cache
  ProxyHandler.cs         forwarding, caching and header rules
tests/CachingProxy.Tests/ xUnit tests with a stub origin (no network)
```

## Tests

```bash
dotnet test
```

30 tests cover argument parsing and the cache rules above. GitHub Actions runs them on every push and pull request.

## License

[MIT](LICENSE.txt)

using System.Collections.Concurrent;

namespace Signum.Authorization.AuthToken;

/// <summary>
/// An endpoint that only accepts tokens issued for it (RFC 8707 resource indicators), e.g. the MCP server at <c>/api/mcp</c>.
/// An OAuth client names it in the <c>resource</c> parameter, the token gets it as its <see cref="AuthTokenServer.AudienceClaim"/>,
/// and such a token is refused anywhere else.
/// </summary>
public class ProtectedResource
{
    /// <summary>The path, without trailing slash, e.g. <c>/api/mcp</c>.</summary>
    public required string Path { get; init; }

    /// <summary>The scopes a client may ask for this resource (<c>offline_access</c> is always offered).</summary>
    public string[] Scopes { get; init; } = [];

    /// <summary>What the consent page calls it ("Only to …").</summary>
    public required Func<string> NiceName { get; init; }
}

/// <summary>The protected resources registered by the modules, read by the authorization server (Signum.Authorization.AppGrants).</summary>
public static class ProtectedResources
{
    static readonly ConcurrentDictionary<string, ProtectedResource> resources = new(StringComparer.OrdinalIgnoreCase);

    public static void Register(ProtectedResource resource)
    {
        if (!resource.Path.StartsWith("/") || resource.Path.Length > 1 && resource.Path.EndsWith("/"))
            throw new ArgumentException($"A protected resource path starts with / and has no trailing slash: {resource.Path}");

        resources[resource.Path] = resource;
    }

    public static ProtectedResource? Get(string path) => resources.TryGetValue(path.TrimEnd('/'), out var r) ? r : null;

    public static IEnumerable<ProtectedResource> All() => resources.Values;
}

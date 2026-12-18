using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace Signum.Authorization.AppGrants;

// OAuth Client ID Metadata Documents (CIMD, draft-ietf-oauth-client-id-metadata-document), the client registration MCP hosts use:
// the client_id is an https URL serving a JSON document with the client's name and redirect URLs. The server fetches a URL its caller
// chose, so the fetch is guarded against SSRF: https only, the host resolved once and every address public, the connection made to the
// checked address (no second resolution to rebind), no redirects followed, small size and time limits. AppGrantsLogic turns a document
// into an App.

/// <summary>What this server takes from a client metadata document.</summary>
public class ClientMetadata
{
    public required string ClientId { get; init; }

    /// <summary>The host serving the document, lower case: what actually identifies the client.</summary>
    public required string Host { get; init; }

    /// <summary><c>client_name</c>, or the host. Not verified: the consent page shows the host next to it.</summary>
    public required string ClientName { get; init; }

    public required List<string> RedirectUris { get; init; }

    /// <summary>The whole document as published (<c>client_uri</c>, <c>software_id</c>, <c>logo_uri</c>…), for the Host's own decisions.</summary>
    public required JsonElement Document { get; init; }
}

/// <summary>A client the authorization server refuses (<c>invalid_client</c>), with the reason for the browser.</summary>
public class InvalidClientException : Exception
{
    public InvalidClientException(string message) : base(message) { }
}

public static class ClientMetadataFetcher
{
    public static int MaxDocumentBytes = 10 * 1024;
    public static TimeSpan FetchTimeout = TimeSpan.FromSeconds(5);
    static readonly TimeSpan MinMaxAge = TimeSpan.FromMinutes(5);
    static readonly TimeSpan DefaultMaxAge = TimeSpan.FromHours(1);
    static readonly TimeSpan MaxMaxAge = TimeSpan.FromHours(24);
    const int MaxClientIdLength = 200; // AppEntity.ClientId

    /// <summary>Whether the client_id asks for the CIMD path: it starts with https://. A plain id (altea-cli) does not.</summary>
    public static bool IsClientIdUrl(string? clientId) => clientId != null && clientId.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>The document URL of a CIMD client_id: https, a path, no fragment, credentials or dot segments, not too long.</summary>
    public static Uri ParseClientIdUrl(string clientId)
    {
        static Exception Fail(string why) => new InvalidClientException($"The client_id is not a valid client metadata URL: {why}");

        if (clientId.Length > MaxClientIdLength)
            throw Fail($"longer than {MaxClientIdLength} characters");
        if (!Uri.TryCreate(clientId, UriKind.Absolute, out var url))
            throw Fail("not an absolute URL");
        if (url.Scheme != Uri.UriSchemeHttps)
            throw Fail("not https");
        if (url.UserInfo != "")
            throw Fail("it contains credentials");
        if (clientId.Contains('#'))
            throw Fail("it has a fragment");
        var path = clientId.Substring(clientId.IndexOf('/', "https://".Length) is int i and >= 0 ? i : clientId.Length);
        if (path == "" || path == "/")
            throw Fail("it has no path");
        if (path.Split('/').Any(s => s == "." || s == ".."))
            throw Fail("it has dot segments");
        return url;
    }

    /// <summary>
    /// Whether a server may connect to this address on a stranger's behalf: not private, loopback, link-local, shared (CGNAT),
    /// documentation, benchmarking, multicast or reserved; IPv4-mapped and NAT64 addresses are judged by the IPv4 address they reach.
    /// </summary>
    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !(b[0] == 0 || b[0] == 10 || b[0] == 127 || b[0] >= 224 ||
                b[0] == 100 && b[1] >= 64 && b[1] < 128 ||
                b[0] == 169 && b[1] == 254 ||
                b[0] == 172 && b[1] >= 16 && b[1] < 32 ||
                b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2) ||
                b[0] == 192 && b[1] == 88 && b[2] == 99 ||
                b[0] == 192 && b[1] == 168 ||
                b[0] == 198 && (b[1] == 18 || b[1] == 19) ||
                b[0] == 198 && b[1] == 51 && b[2] == 100 ||
                b[0] == 203 && b[1] == 0 && b[2] == 113);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.IPv6Loopback))
                return false;
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b) // NAT64 64:ff9b::/96 and 64:ff9b:1::/48
                return false;
            if (b[0] == 0x01 && b[1] == 0x00 && b.Skip(2).Take(6).All(x => x == 0)) // discard 100::/64
                return false;
            if (b[0] == 0x20 && b[1] == 0x01 && (b[2] == 0x0d && b[3] == 0xb8 || b[2] < 0x02)) // documentation 2001:db8::/32, 2001::/23
                return false;
            if (b[0] == 0x20 && b[1] == 0x02) // 6to4
                return false;
            return !((b[0] & 0xfe) == 0xfc || // unique local fc00::/7
                b[0] == 0xfe && (b[1] & 0xc0) == 0x80 || // link-local fe80::/10
                b[0] == 0xfe && (b[1] & 0xc0) == 0xc0 || // site-local fec0::/10
                b[0] == 0xff); // multicast
        }

        return false;
    }

    /// <summary>The document's claims, checked: its client_id is the URL it was fetched from, and it is a public client.</summary>
    public static ClientMetadata Validate(string url, JsonElement document)
    {
        static Exception Fail(string why) => new InvalidClientException($"Invalid client metadata document: {why}");

        if (document.ValueKind != JsonValueKind.Object)
            throw Fail("not a JSON object");

        string? Str(string name) => document.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        bool Has(string name) => document.TryGetProperty(name, out var p) && p.ValueKind != JsonValueKind.Null;

        if (Str("client_id") != url)
            throw Fail("its client_id is not the URL it was fetched from");
        if (Has("client_secret") || Has("client_secret_expires_at"))
            throw Fail("it contains a client secret");
        if (Has("token_endpoint_auth_method") && Str("token_endpoint_auth_method") != "none")
            throw Fail("token_endpoint_auth_method must be 'none'");

        if (!document.TryGetProperty("redirect_uris", out var uris) || uris.ValueKind != JsonValueKind.Array || uris.GetArrayLength() == 0 ||
            uris.EnumerateArray().Any(u => u.ValueKind != JsonValueKind.String))
            throw Fail("redirect_uris must be a non-empty array of strings");

        var redirectUris = uris.EnumerateArray().Select(u => u.GetString()!).Distinct().ToList();
        var invalid = redirectUris.FirstOrDefault(u => !AppEntity.IsValidRedirectUrl(u, AppClientType.Public));
        if (invalid != null)
            throw Fail($"{invalid} is not a valid redirect URL");

        var host = new Uri(url).Host.ToLowerInvariant();
        var name = Str("client_name")?.Trim();
        return new ClientMetadata
        {
            ClientId = url,
            Host = host,
            ClientName = name.HasText() ? name.Etc(100, "") : host,
            RedirectUris = redirectUris,
            Document = document.Clone(),
        };
    }

    /// <summary>How long a document may be reused: its Cache-Control max-age, clamped to [5 minutes, 24 hours].</summary>
    public static TimeSpan MaxAgeOf(System.Net.Http.Headers.CacheControlHeaderValue? cacheControl)
    {
        if (cacheControl == null)
            return DefaultMaxAge;
        if (cacheControl.NoStore || cacheControl.NoCache)
            return MinMaxAge;
        if (cacheControl.MaxAge is not TimeSpan maxAge)
            return DefaultMaxAge;
        return maxAge < MinMaxAge ? MinMaxAge : maxAge > MaxMaxAge ? MaxMaxAge : maxAge;
    }

    static readonly HttpClient httpClient = new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = async (context, ct) =>
        {
            // Resolved once, every address checked, and the connection made to a checked one: no second resolution can rebind it
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            if (addresses.Length == 0 || !addresses.All(IsPublicAddress))
                throw new InvalidClientException($"Could not fetch the client metadata document: {context.DnsEndPoint.Host} resolves to an address that is not public");

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses[0], context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    })
    {
        Timeout = FetchTimeout,
    };

    public class Fetched
    {
        public required ClientMetadata Metadata { get; init; }
        public required TimeSpan MaxAge { get; init; }
    }

    /// <summary>Fetches and validates a client metadata document under the SSRF guard. Any failure is an <see cref="InvalidClientException"/>.</summary>
    public static async Task<Fetched> FetchAsync(string clientId, CancellationToken ct = default)
    {
        var url = ParseClientIdUrl(clientId);

        HttpResponseMessage response;
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/json");
            response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception e) when (e is not InvalidClientException)
        {
            var inner = e.Follow(a => a.InnerException).OfType<InvalidClientException>().FirstOrDefault();
            throw inner ?? new InvalidClientException($"Could not fetch the client metadata document: {e.Message}");
        }

        using (response)
        {
            if (response.StatusCode != HttpStatusCode.OK)
                throw new InvalidClientException($"Could not fetch the client metadata document: HTTP {(int)response.StatusCode}");

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType == null || !(mediaType == "application/json" || mediaType.StartsWith("application/") && mediaType.EndsWith("+json")))
                throw new InvalidClientException("Could not fetch the client metadata document: not application/json");

            using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int read;
            while ((read = await stream.ReadAsync(chunk, ct)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxDocumentBytes)
                    throw new InvalidClientException($"Could not fetch the client metadata document: larger than {MaxDocumentBytes} bytes");
            }

            JsonElement document;
            try
            {
                document = JsonDocument.Parse(buffer.ToArray()).RootElement;
            }
            catch (JsonException)
            {
                throw new InvalidClientException("Could not fetch the client metadata document: not valid JSON");
            }

            return new Fetched { Metadata = Validate(clientId, document), MaxAge = MaxAgeOf(response.Headers.CacheControl) };
        }
    }
}

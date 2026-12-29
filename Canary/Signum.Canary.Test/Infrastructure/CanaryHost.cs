using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Signum.Canary.Server;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Signum.Canary.Test.Infrastructure;

/// <summary>
/// The Canary server, running in this process on a random local port with a freshly generated database.
/// The tests only talk to it over HTTP, like an attacker would.
/// </summary>
public class CanaryHost
{
    /// <summary>
    /// Every test class is in this collection, so the classes do not run at the same time: the operation tests create
    /// and delete rows, and a read test that lists a type while one of them disappears fails without a reason.
    /// </summary>
    public const string Collection = "Canary";

    static readonly Lazy<CanaryHost> current = new(() => new CanaryHost(), isThreadSafe: true);
    public static CanaryHost Current => current.Value;

    public WebApplication App { get; }
    public Uri BaseAddress { get; }

    readonly HttpClient http;
    readonly string userPassword;
    readonly Dictionary<string, string> tokens = new();

    CanaryHost()
    {
        var filesRoot = Path.Combine(AppContext.BaseDirectory, "CanaryFiles");
        if (Directory.Exists(filesRoot))
            Directory.Delete(filesRoot, recursive: true);

        App = Program.CreateApp(["--urls", "http://127.0.0.1:0", "--FilesRoot", filesRoot]);

        //Never written down: a new password for every run
        userPassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

        CanaryEnvironment.GenerateAndLoad(userPassword);

        App.StartAsync().GetAwaiter().GetResult();

        BaseAddress = new Uri(App.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());

        http = new HttpClient { BaseAddress = BaseAddress };
    }

    /// <summary>Every route of the running host as "GET api/entity/{type}/{id}".</summary>
    public List<string> AllRoutes()
    {
        return App.Services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .SelectMany(ad =>
            {
                var template = ad.AttributeRouteInfo?.Template ?? "(conventional) " + ad.DisplayName;
                var methods = ad.ActionConstraints?.OfType<HttpMethodActionConstraint>().SelectMany(a => a.HttpMethods).ToList();

                return methods == null || methods.Count == 0 ? ["ANY " + template] : methods.Select(m => m + " " + template);
            })
            .Distinct()
            .Order()
            .ToList();
    }

    string? GetToken(CanaryUser? user)
    {
        if (user == null)
            return null;

        lock (tokens)
        {
            if (tokens.TryGetValue(user.UserName, out var token))
                return token;

            var response = http.PostAsJsonAsync("api/auth/login", new { userName = user.UserName, password = userPassword }).Result;
            var body = response.Content.ReadAsStringAsync().Result;

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"Login of {user.UserName} failed with {(int)response.StatusCode}: {body}");

            token = JsonDocument.Parse(body).RootElement.GetProperty("token").GetString()!;
            tokens.Add(user.UserName, token);
            return token;
        }
    }

    /// <param name="route">One of the constants in <see cref="Routes"/>: what the route coverage test counts.</param>
    /// <param name="user">Null for a request without session.</param>
    public CanaryResponse Send(string route, CanaryUser? user, string url, object? jsonBody = null)
    {
        var method = route.Before(' ');

        using var request = new HttpRequestMessage(new HttpMethod(method), url);

        var token = GetToken(user);
        if (token != null)
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);

        if (jsonBody != null)
            request.Content = new StringContent(jsonBody as string ?? JsonSerializer.Serialize(jsonBody), Encoding.UTF8, "application/json");

        using var response = http.SendAsync(request).Result;

        return new CanaryResponse(method + " " + url, user, (int)response.StatusCode, response.Content.ReadAsStringAsync().Result);
    }
}

public record CanaryResponse(string Request, CanaryUser? User, int Status, string Body)
{
    public bool IsSuccess => 200 <= Status && Status < 300;

    /// <summary>Not authenticated, not authorized or not found: the three ways the server says "not for you".</summary>
    public bool IsDenied => Status is 401 or 403 or 404;

    /// <summary>A list without elements: how the endpoints that mix several types (autocomplete) say "nothing for you".</summary>
    public bool IsEmptyList => IsSuccess && Body.Trim() == "[]";

    public HashSet<string> Markers => MarkerScanner.Find(Body);

    public override string ToString() => $"{Request} as {User?.UserName ?? Cases.Anonymous} -> {Status}";
}

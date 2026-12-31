using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Signum.API;
using Signum.API.Filters;
using Signum.Authorization;
using Signum.Authorization.AuthToken;
using Signum.Authorization.Rules;
using System.Security.Authentication;

namespace Signum.Agent;

/// <summary>
/// An agent's skill tree as a remote MCP server (protocol 2026-07-28: stateless, every allowed tool listed, the instructions in
/// <c>server/discover</c>). Authentication is OAuth: the endpoint publishes its protected-resource metadata (RFC 9728) and answers 401
/// with a <c>WWW-Authenticate</c> challenge, so an MCP host finds the authorization server (Signum.Authorization.AppGrants) and gets a
/// token issued for this endpoint only (RFC 8707). Other tokens, API keys included, are refused.
/// </summary>
public static class AgentMcpServer
{
    public class Options
    {
        /// <summary>Where the server is mounted.</summary>
        public string Path { get; set; } = "/api/mcp";

        /// <summary>Who may use it: without the permission the request is a plain 403. Null: every authenticated user.</summary>
        public PermissionSymbol? Permission { get; set; }

        /// <summary>
        /// The authorization servers in the metadata, exactly as each one names itself in its <c>issuer</c>: clients compare them character by
        /// character (RFC 8414 §3.3). Default: this application, with the trailing slash OpenIddict gives its issuer.
        /// </summary>
        public Func<HttpContext, string[]>? AuthorizationServers { get; set; }

        /// <summary>The scopes a host should ask for.</summary>
        public string[] Scopes { get; set; } = ["mcp", "offline_access"];

        /// <summary>The server's name in the metadata and on the consent page ("Only to …"). Default: the agent.</summary>
        public Func<string>? NiceName { get; set; }

        /// <summary>
        /// Also accept tokens not issued for this endpoint (e.g. the browser session's). Only for a transition: such a token works on the
        /// whole API, and an MCP host is a third party.
        /// </summary>
        public bool AcceptUnboundTokens { get; set; }
    }

    /// <summary>The MCP services. Call it on the services, then <see cref="MapAgentMcpServer"/> on the application.</summary>
    public static IMcpServerBuilder AddAgentMcpServer(this IServiceCollection services, AgentSymbol agent)
    {
        return services.AddMcpServer(o =>
            {
                o.ServerInfo = new Implementation { Name = Assembly.GetEntryAssembly()?.GetName().Name ?? "Signum", Version = "1.0" };
            })
            .WithHttpTransport(t =>
            {
                t.SessionMode = ModelContextProtocol.AspNetCore.HttpServerSessionMode.Stateless;
                // Stateless: called on every request, inside the user's session (see the filter below), so the instructions are
                // the ones of the skills this user may use.
                t.ConfigureSessionOptions = (httpContext, options, ct) =>
                {
                    options.ServerInstructions = AgentLogic.GetEffectiveSkillCode(agent).GetInstruction(null);
                    return Task.CompletedTask;
                };
            })
            .WithSignumSkill(agent);
    }

    /// <summary>Maps the MCP endpoint and its protected-resource metadata, and registers it as a protected resource.</summary>
    public static RouteGroupBuilder MapAgentMcpServer(this IEndpointRouteBuilder app, AgentSymbol agent, Options? options = null)
    {
        options ??= new Options();
        var path = options.Path.TrimEnd('/');
        var niceName = options.NiceName ?? (() => agent.ToString());

        ProtectedResources.Register(new ProtectedResource
        {
            Path = path,
            Scopes = options.Scopes.Where(s => s != "offline_access").ToArray(),
            NiceName = niceName,
        });

        // The texts of the link (McpMessage) also go to a user who may use the server but sees no entity of this namespace
        var ns = typeof(McpMessage).Namespace!;
        ReflectionServer.RegisterLike(typeof(McpMessage), () =>
            UserHolder.Current != null && (options.Permission == null || PermissionAuthLogic.IsAuthorized(options.Permission)) ||
            AuthServer.entitiesByNamespace.Value.TryGetC(ns)?.Any(t => TypeAuthLogic.GetAllowed(t).MaxUI() > TypeAllowedBasic.None) == true,
            overrideRegistration: true);

        string Origin(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}";
        string MetadataUrl(HttpContext http) => Origin(http) + "/.well-known/oauth-protected-resource" + http.Request.PathBase + path;

        // RFC 9728: the metadata lives at the well-known path with the resource's path appended.
        app.MapGet("/.well-known/oauth-protected-resource" + path, (HttpContext http) => Results.Json(new Dictionary<string, object>
        {
            ["resource"] = Origin(http) + http.Request.PathBase + path,
            ["authorization_servers"] = options.AuthorizationServers?.Invoke(http) ?? [Origin(http) + http.Request.PathBase + "/"],
            ["scopes_supported"] = options.Scopes,
            ["bearer_methods_supported"] = new[] { "header" },
            ["resource_name"] = niceName(),
        }));

        // Any other resource has no metadata. Without this the fallback of the SPA answers its page with 200, and a host configured with a wrong
        // address goes on to log in for a resource that does not exist.
        app.MapGet("/.well-known/oauth-protected-resource/{**other}", () => Results.NotFound());

        IResult Challenge(HttpContext http, string? error, string? description)
        {
            var parts = new List<string>();
            if (error != null)
                parts.Add($"error=\"{error}\"");
            if (description != null)
                parts.Add($"error_description=\"{description.Replace("\"", "'")}\"");
            parts.Add($"resource_metadata=\"{MetadataUrl(http)}\"");
            parts.Add($"scope=\"{options.Scopes.ToString(" ")}\"");
            http.Response.Headers.WWWAuthenticate = "Bearer " + parts.ToString(", ");
            return Results.Json(new { error = error ?? "unauthorized", error_description = description }, statusCode: StatusCodes.Status401Unauthorized);
        }

        var group = app.MapGroup(path);
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;

            UserWithClaims? user;
            try
            {
                user = AuthTokenServer.AuthenticateBearer(http);
            }
            catch (AuthenticationException e)
            {
                // An expired or revoked token: the host refreshes it, or logs in again
                return Challenge(http, "invalid_token", e.Message);
            }

            if (user == null)
                return Challenge(http, null, null);

            if (!options.AcceptUnboundTokens && user.GetClaim(AuthTokenServer.AudienceClaim) as string != http.Request.PathBase + path)
                return Challenge(http, "invalid_token", "This token was not issued for this MCP server");

            http.Items[SignumAuthenticationFilter.Signum_User_Holder_Key] = user;
            using (UserHolder.UserSession(user))
            {
                // Authenticated but not allowed: a plain 403, not insufficient_scope, or a host would ask for a token again and again
                if (options.Permission != null && !PermissionAuthLogic.IsAuthorized(options.Permission))
                    return Results.StatusCode(StatusCodes.Status403Forbidden);

                return await next(context);
            }
        });
        group.MapMcp();
        // Stateless: there is no stream to GET nor session to DELETE. Through the filter, so a host that probes with GET (Codex does) finds
        // the challenge, and not a 404 as if there were no server here.
        group.MapMethods("", ["GET", "DELETE"], (HttpContext http) =>
        {
            http.Response.Headers.Allow = "POST";
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        });
        return group;
    }
}

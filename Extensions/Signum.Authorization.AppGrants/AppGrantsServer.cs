using System.Security.Authentication;
using System.Security.Cryptography;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Signum.API;
using Signum.API.Controllers;
using Signum.API.ApiControllers;
using Signum.Authorization.AuthToken;

namespace Signum.Authorization.AppGrants;

/// <summary>Marks a Host controller or action that Apps may not call. See <see cref="AppGrantsServer.DeniedActions"/>.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AppGrantsDeniedAttribute : Attribute
{
}

public static class AppGrantsServer
{
    /// <summary>
    /// Actions Apps may not call. Everything else is governed by the role, which for an App is the intersection with the
    /// App's (or Grant's) role, and re-login keeps the delegation. What is left is what would give the App a credential with
    /// the user's FULL rights, that outlives the Grant: here, setting a password (no old one is asked when the user has
    /// none, e.g. Entra users). Hosts add theirs here or with <see cref="AppGrantsDeniedAttribute"/>.
    /// </summary>
    public static HashSet<MethodInfo> DeniedActions = new()
    {
        typeof(AuthController).GetMethod(nameof(AuthController.ChangePassword))!,
    };

    public static void Start(WebServerBuilder app)
    {
        if (app.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        AuthTokenServer.ValidateDelegatedRequest = ValidateDelegatedRequest;
    }

    public const string GrantClaim = "signum_grant";
    public const string CodeIdClaim = "signum_code_id";
    internal const string AccessTokenItem = "AppGrants.AccessToken";

    public static TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(30);

    /// <summary>
    /// Makes this application the OAuth authorization server of its Apps (authorization code flow with PKCE, refresh tokens), with OpenIddict:
    /// <c>api/connect/authorize</c>, <c>api/connect/token</c> and <c>.well-known/openid-configuration</c>.
    /// The Apps (clients) are <see cref="AppEntity"/>, the consent is the Grant screen (<c>/appGrants/authorize</c>) and the access token is
    /// the delegated Signum token. Call it on the services before building the application, and <c>app.UseAuthentication()</c> after <c>UseRouting()</c>.
    /// </summary>
    /// <param name="authTokenEncryptionKey">The keys that protect codes and refresh tokens are derived from it, so they survive restarts and work on every server.</param>
    /// <param name="allowHttp">Only for development: accepts requests without https.</param>
    public static void AddAppGrantsAuthorizationServer(this IServiceCollection services, string authTokenEncryptionKey, bool allowHttp)
    {
        var secret = Encoding.UTF8.GetBytes(authTokenEncryptionKey.DefaultToNull() ?? throw new ArgumentNullException(nameof(authTokenEncryptionKey)));
        SymmetricSecurityKey DeriveKey(string purpose) =>
            new SymmetricSecurityKey(Rfc2898DeriveBytes.Pbkdf2(secret, Encoding.UTF8.GetBytes(purpose), 100_000, HashAlgorithmName.SHA256, 32));

        services.AddAuthentication();
        services.AddOpenIddict().AddServer(options =>
        {
            options.SetAuthorizationEndpointUris("api/connect/authorize")
                .SetTokenEndpointUris("api/connect/token")
                .SetRevocationEndpointUris("api/connect/revoke");

            options.AllowAuthorizationCodeFlow()
                .RequireProofKeyForCodeExchange()
                .AllowRefreshTokenFlow();

            options.RegisterScopes(Scopes.OfflineAccess);
            // The resources and their scopes are registered by modules at runtime (ProtectedResources), after this runs:
            // validated in ValidateAuthorizationRequest and AppGrantsController instead. Unknown scopes are ignored, as before.
            options.DisableScopeValidation();
            options.DisableResourceValidation();

            options.SetAuthorizationCodeLifetime(AppGrantsLogic.AuthorizationCodeLifetime)
                .SetRefreshTokenLifetime(RefreshTokenLifetime);

            // OpenIddict requires an asymmetric signing key. A P-256 key whose private part is derived from the secret is the same
            // on every server and after every restart, so codes and refresh tokens stay valid.
            var signingKey = ECDsa.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = Rfc2898DeriveBytes.Pbkdf2(secret, Encoding.UTF8.GetBytes("Signum.AppGrants.Signing.v2"), 100_000, HashAlgorithmName.SHA256, 32),
            });

            options.AddEncryptionKey(DeriveKey("Signum.AppGrants.Encryption.v1"))
                .AddSigningKey(new ECDsaSecurityKey(signingKey) { KeyId = "signum-appgrants-v2" });

            // No OpenIddict stores: the clients are AppEntity, validated by the handlers below
            options.EnableDegradedMode();
            options.AddEventHandler<ValidateAuthorizationRequestContext>(b => b.UseInlineHandler(ValidateAuthorizationRequest));
            options.AddEventHandler<ValidateTokenRequestContext>(b => b.UseInlineHandler(ValidateTokenRequest));
            options.AddEventHandler<ValidateRevocationRequestContext>(b => b.UseInlineHandler(ValidateRevocationRequest));
            options.AddEventHandler<HandleRevocationRequestContext>(b => b.UseInlineHandler(HandleRevocationRequest));
            options.AddEventHandler<ApplyTokenResponseContext>(b => b.UseInlineHandler(ApplyTokenResponse));
            options.AddEventHandler<HandleConfigurationRequestContext>(b => b.UseInlineHandler(HandleConfigurationRequest));

            var aspNetCore = options.UseAspNetCore()
                .EnableAuthorizationEndpointPassthrough()
                .EnableTokenEndpointPassthrough();

            if (allowHttp)
                aspNetCore.DisableTransportSecurityRequirement();
        });
    }

    /// <summary>
    /// The App (an https client_id is a client metadata document, see <see cref="AppGrantsLogic.GetAuthorizingAppAsync"/>), its redirect URL
    /// and the protected resource it names, if any. An App pending approval passes, so the consent page can say so; the decision refuses it.
    /// </summary>
    static async ValueTask ValidateAuthorizationRequest(ValidateAuthorizationRequestContext context)
    {
        AppEntity? app;
        try
        {
            app = await AppGrantsLogic.GetAuthorizingAppAsync(context.ClientId, context.CancellationToken);
        }
        catch (InvalidClientException e)
        {
            context.Reject(Errors.InvalidClient, e.Message);
            return;
        }

        if (app == null || app.State == AppState.Suspended)
            context.Reject(Errors.InvalidClient, "Unknown or suspended client_id");
        else if (!AppGrantsLogic.IsRegisteredRedirectUrl(app, context.RedirectUri))
            context.Reject(Errors.InvalidRequest, "The redirect_uri is not registered for this client");
        else if (context.Request.GetResources() is { IsEmpty: false } resources &&
            (resources.Length > 1 || ResolveResource(context.Transaction.GetHttpRequest()!.HttpContext, resources[0]) == null))
            context.Reject(Errors.InvalidTarget, $"This server does not serve the resource {resources.ToString(" ")}");
    }

    /// <summary>
    /// The protected resource a <c>resource</c> parameter names (RFC 8707): an absolute URL of this server, without fragment, whose path a
    /// module registered (see <see cref="ProtectedResources"/>). Null otherwise.
    /// </summary>
    public static ProtectedResource? ResolveResource(HttpContext http, string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Fragment != "")
            return null;

        if (!string.Equals(uri.Scheme, http.Request.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Authority, http.Request.Host.Value, StringComparison.OrdinalIgnoreCase))
            return null;

        return ProtectedResources.Get(uri.AbsolutePath);
    }

    /// <summary>The metadata says that client metadata documents work, and lists the scopes of the protected resources.</summary>
    static ValueTask HandleConfigurationRequest(HandleConfigurationRequestContext context)
    {
        foreach (var scope in ProtectedResources.All().SelectMany(r => r.Scopes))
            context.Scopes.Add(scope);

        // Public Apps (CLI, MCP hosts) authenticate with PKCE only; in degraded mode OpenIddict lists just the methods with credentials
        context.TokenEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);
        context.RevocationEndpointAuthenticationMethods.Add(ClientAuthenticationMethods.None);

        if (AppGrantsLogic.ClientMetadata != null)
            context.Metadata["client_id_metadata_document_supported"] = true;

        return default;
    }

    static ValueTask ValidateTokenRequest(ValidateTokenRequestContext context)
    {
        if (ValidateClient(context.Request.ClientId, context.Request.ClientSecret) is string error)
            context.Reject(Errors.InvalidClient, error);

        return default;
    }

    static ValueTask ValidateRevocationRequest(ValidateRevocationRequestContext context)
    {
        if (ValidateClient(context.Request.ClientId, context.Request.ClientSecret) is string error)
            context.Reject(Errors.InvalidClient, error);

        return default;
    }

    /// <summary>
    /// Revoking a refresh token (RFC 7009), e.g. when the user disconnects in the App, revokes the whole Grant: the App's tokens stop
    /// working and the next connection asks for consent again. Unknown or invalid tokens are ignored, as the RFC requires.
    /// </summary>
    static ValueTask HandleRevocationRequest(HandleRevocationRequestContext context)
    {
        if (context.GenericTokenPrincipal?.GetClaim(GrantClaim) is string grantId && context.Request.ClientId is string clientId)
            AppGrantsLogic.RevokeGrant(Lite.Create<GrantEntity>(PrimaryKey.Parse(grantId, typeof(GrantEntity))), clientId);

        return default;
    }

    /// <summary>Confidential Apps must send one of their secrets, public ones none.</summary>
    static string? ValidateClient(string? clientId, string? clientSecret)
    {
        var app = AppGrantsLogic.GetActiveApp(clientId);
        if (app == null)
            return "Unknown or suspended client_id";

        if (app.ClientType == AppClientType.Confidential && !AppGrantsLogic.VerifySecret(app, clientSecret))
            return "Invalid client_secret";

        if (app.ClientType == AppClientType.Public && clientSecret != null)
            return "Public clients have no client_secret";

        return null;
    }

    /// <summary>The access token is the delegated Signum token created by the token endpoint, not OpenIddict's.</summary>
    static ValueTask ApplyTokenResponse(ApplyTokenResponseContext context)
    {
        if (context.Transaction.GetHttpRequest()?.HttpContext.Items[AccessTokenItem] is string signumToken)
        {
            context.Response.AccessToken = signumToken;
            context.Response.ExpiresIn = (long)AppGrantsLogic.MaxDelegatedSession.TotalSeconds;
        }

        return default;
    }

    static void ValidateDelegatedRequest(FilterContext? ctx, UserWithClaims user, Lite<Entity> delegation)
    {
        if (delegation is not Lite<GrantEntity> grant || !AppGrantsLogic.ActiveGrants.Value.ContainsKey(grant))
            throw new AuthenticationException(AppGrantsMessage.TheAccessOf0HasBeenRevoked.NiceToString(delegation));

        if (!IsAllowed(ctx))
            throw new UnauthorizedAccessException(AppGrantsMessage.ThisEndpointIsNotAvailableToApps.NiceToString());
    }

    static bool IsAllowed(FilterContext? ctx)
    {
        if (ctx?.ActionDescriptor is not ControllerActionDescriptor cad)
            return true;

        return !DeniedActions.Contains(cad.MethodInfo) &&
            !cad.MethodInfo.IsDefined(typeof(AppGrantsDeniedAttribute), true) &&
            !cad.ControllerTypeInfo.IsDefined(typeof(AppGrantsDeniedAttribute), true);
    }
}

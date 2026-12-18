using System.Security.Authentication;
using System.Security.Claims;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using Signum.API.Filters;
using Signum.Authorization.AuthToken;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Signum.Authorization.AppGrants;

/// <summary>
/// The OAuth endpoints in passthrough mode: OpenIddict validates the protocol (client, redirect URL, PKCE, codes, refresh tokens),
/// these actions decide who the user is, which Grant applies and which token the App gets.
/// </summary>
public class AppGrantsController : ControllerBase
{
    const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    /// <summary>
    /// The App sends the browser here. The SPA keeps its token in the browser, not in a cookie, so the user is identified by the
    /// consent page (<c>/appGrants/authorize</c>), which signs in if needed and posts back here.
    /// </summary>
    [HttpGet("api/connect/authorize"), SignumAllowAnonymous]
    public IActionResult AuthorizeGet() => Redirect(Request.PathBase + "/appGrants/authorize" + Request.QueryString);

    /// <summary>
    /// Posted by the consent page as a form (a full page navigation, so OpenIddict can redirect the browser back to the App with the code),
    /// with the original request, the user's Signum token, the chosen Grant and the decision.
    /// </summary>
    [HttpPost("api/connect/authorize"), SignumAllowAnonymous]
    public async Task<IActionResult> AuthorizePost()
    {
        var request = HttpContext.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("No OpenID request");

        var app = (await AppGrantsLogic.GetAuthorizingAppAsync(request.ClientId, HttpContext.RequestAborted))!; // validated by OpenIddict
        if (app.State == AppState.PendingApproval)
            return Deny(Errors.AccessDenied, AppGrantsMessage.TheApp0IsWaitingForAnAdministratorToApproveIt.NiceToString(app));

        if ((string?)request["decision"] != "allow")
            return Deny(Errors.AccessDenied, "The user denied the access");

        UserEntity user;
        try
        {
            user = AuthenticateUser((string?)request["signum_token"]);
        }
        catch (AuthenticationException e)
        {
            return Deny(Errors.AccessDenied, e.Message);
        }

        var grant = AppGrantsLogic.GetActiveGrant(app.ToLite(), user.ToLite());
        if (grant == null || grant.Grant.Id.ToString() != (string?)request["grant"])
            return Deny(Errors.AccessDenied, "No active Grant of this user for this App");

        var identity = new ClaimsIdentity(Scheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id.ToString());
        identity.SetClaim(Claims.Name, user.UserName);
        identity.SetClaim(AppGrantsServer.GrantClaim, grant.Grant.Id.ToString());
        identity.SetClaim(AppGrantsServer.CodeIdClaim, Guid.NewGuid().ToString());

        var principal = new ClaimsPrincipal(identity);

        // RFC 8707: the protected resource (validated by AppGrantsServer) goes into the code and the refresh token, and the access
        // token is bound to it. What is asked AND offered is granted: offline_access and the resource's own scopes.
        var resourceUri = request.GetResources().SingleOrDefault();
        var resource = resourceUri == null ? null : AppGrantsServer.ResolveResource(HttpContext, resourceUri);
        if (resourceUri != null)
            principal.SetResources(resourceUri);

        var offered = new[] { Scopes.OfflineAccess }.Concat(resource?.Scopes ?? []);
        principal.SetScopes(request.GetScopes().Intersect(offered));

        return SignIn(principal, Scheme);
    }

    /// <summary>
    /// The App exchanges the code (or a refresh token) for the delegated Signum token (user ∩ App, see AppGrantsLogic.ApplyDelegation),
    /// which replaces OpenIddict's access token in the response. A new refresh token comes with it.
    /// </summary>
    [HttpPost("api/connect/token"), SignumAllowAnonymous]
    public async Task<IActionResult> Token()
    {
        var request = HttpContext.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("No OpenID request");

        var principal = (await HttpContext.AuthenticateAsync(Scheme)).Principal;
        if (principal == null)
            return Deny(Errors.InvalidGrant, "Invalid code or refresh token");

        if (request.IsAuthorizationCodeGrantType())
        {
            var codeId = principal.GetClaim(AppGrantsServer.CodeIdClaim);
            if (codeId == null || !AppGrantsLogic.MarkCodeAsUsed(codeId))
                return Deny(Errors.InvalidGrant, "The code has already been used");

            ((ClaimsIdentity)principal.Identity!).RemoveClaims(AppGrantsServer.CodeIdClaim);
        }

        var app = AppGrantsLogic.GetActiveApp(request.ClientId);
        var grant = Lite.Create<GrantEntity>(PrimaryKey.Parse(principal.GetClaim(AppGrantsServer.GrantClaim)!, typeof(GrantEntity)));
        var grantInfo = AppGrantsLogic.ActiveGrants.Value.TryGetC(grant);
        if (app == null || grantInfo == null || !grantInfo.App.Is(app))
            return Deny(Errors.InvalidGrant, AppGrantsMessage.TheAccessOf0HasBeenRevoked.NiceToString(grant));

        // RFC 8707: the token request may name the resource again, and then it must be the one consented to
        var granted = principal.GetResources().SingleOrDefault();
        if (request.GetResources() is { IsEmpty: false } asked && (asked.Length > 1 || asked[0] != granted))
            return Deny(Errors.InvalidTarget, "The resource does not match the authorization request");

        var audience = granted == null ? null : new Uri(granted).AbsolutePath.TrimEnd('/');

        UserEntity user;
        using (AuthLogic.Disable())
            user = Database.Retrieve<UserEntity>(PrimaryKey.Parse(principal.GetClaim(Claims.Subject)!, typeof(UserEntity)));

        try
        {
            HttpContext.Items[AppGrantsServer.AccessTokenItem] = AuthTokenServer.CreateToken(user, out _, null, grant, audience);
        }
        catch (AuthenticationException e)
        {
            return Deny(Errors.InvalidGrant, e.Message);
        }

        return SignIn(principal, Scheme);
    }

    public class AuthorizeInfo
    {
        public required Lite<AppEntity> App { get; init; }
        public string? Description { get; init; }
        public bool SkipConsent { get; init; }
        public Lite<GrantEntity>? Grant { get; init; }
        /// <summary>What the App asks access to, when it named a protected resource (an MCP server); otherwise the whole API.</summary>
        public string? Resource { get; init; }
        /// <summary>For an App registered by its client metadata document, the host serving it: what vouches for the App's name.</summary>
        public string? ClientHost { get; init; }
        /// <summary>The App waits for an administrator: the page says so and offers only to return.</summary>
        public bool PendingApproval { get; init; }
    }

    /// <summary>What the consent page shows: the App and the user's active Grant for it, if any. For signed-in users, not for Apps.</summary>
    [HttpGet("api/appGrants/authorizeInfo")]
    public async Task<AuthorizeInfo> GetAuthorizeInfo(string client_id, string redirect_uri, string? resource = null)
    {
        var app = await AppGrantsLogic.GetAuthorizingAppAsync(client_id, HttpContext.RequestAborted)
            ?? throw new ApplicationException($"Unknown client_id '{client_id}'");
        if (app.State == AppState.Suspended)
            throw new ApplicationException(AppGrantsMessage.TheApp0IsSuspended.NiceToString(app));
        if (!AppGrantsLogic.IsRegisteredRedirectUrl(app, redirect_uri))
            throw new ApplicationException("The redirect_uri is not registered for this client");

        var pending = app.State == AppState.PendingApproval;
        return new AuthorizeInfo
        {
            App = app.ToLite(),
            Description = app.Description,
            SkipConsent = app.SkipConsent,
            Grant = pending ? null : AppGrantsLogic.GetActiveGrant(app.ToLite(), UserEntity.Current)?.Grant,
            Resource = resource == null ? null : AppGrantsServer.ResolveResource(HttpContext, resource)?.NiceName(),
            ClientHost = app.Origin == AppOrigin.Metadata ? new Uri(app.ClientId).Host : null,
            PendingApproval = pending,
        };
    }

    /// <summary>Adds a new client secret to a confidential App and returns it: it is stored only as a hash and cannot be shown again.</summary>
    [HttpPost("api/appGrants/app/{id}/generateSecret")]
    public string GenerateSecret(string id, [FromBody] string? description)
    {
        var app = Database.Retrieve<AppEntity>(PrimaryKey.Parse(id, typeof(AppEntity)));
        var secret = AppGrantsLogic.NewSecret();
        app.ClientSecrets.Add(new AppClientSecretEmbedded { Hash = AppGrantsLogic.HashSecret(secret), Description = description });
        app.Execute(AppOperation.Save);
        return secret;
    }

    /// <summary>
    /// A Signum token of the user's own session (not of an App: Apps cannot consent for other Apps), still valid.
    /// It comes in the form, not in a header, because the consent page posts a full page navigation.
    /// </summary>
    static UserEntity AuthenticateUser(string? signumToken)
    {
        if (string.IsNullOrEmpty(signumToken))
            throw new AuthenticationException("Not signed in");

        var token = AuthTokenServer.DeserializeToken(signumToken);
        if (token.Claims.ContainsKey(AuthTokenServer.DelegationClaim))
            throw new AuthenticationException("Apps cannot grant access to other Apps");

        AuthTokenServer.CheckSessionLimits(token, AuthTokenServer.Configuration());

        using (AuthLogic.Disable())
        {
            var user = Database.Retrieve<UserEntity>(token.User.Id);
            if (user.State != UserState.Active || AuthLogic.RecentlyUsersDisabled.Value.Contains(user.ToLite()))
                throw new AuthenticationException(LoginAuthMessage.User0IsDeactivated.NiceToString(user));

            if (!user.PasswordHash.EmptyIfNull().SequenceEqual(token.PasswordHash.EmptyIfNull()))
                throw new AuthenticationException(LoginAuthMessage.InvalidPassword.NiceToString());

            return user;
        }
    }

    /// <summary>OpenIddict turns it into the OAuth error response: a redirect to the App for the authorization endpoint, JSON for the token endpoint.</summary>
    IActionResult Deny(string error, string description) =>
        Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }), Scheme);
}

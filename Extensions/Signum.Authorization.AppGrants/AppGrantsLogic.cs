using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Security.Authentication;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using Signum.Authorization.AuthToken;
using Signum.Authorization.Rules;

namespace Signum.Authorization.AppGrants;

/// <summary>
/// What an active Grant allows, built once from the Grant and its App (with their mixins) and cached: checked on every
/// delegated request without accessing the database. The Host derives it to add what its mixins define (e.g. domains).
/// </summary>
public abstract class GrantInfo
{
    public Lite<GrantEntity> Grant { get; }
    public Lite<UserEntity> User { get; }
    public Lite<AppEntity> App { get; }

    protected GrantInfo(GrantEntity grant)
    {
        Grant = grant.ToLite();
        User = grant.User;
        App = grant.App;
    }

    /// <summary>
    /// The role the App is restricted to, intersected with the user's role by <see cref="AppGrantsLogic"/> so the App never gets more
    /// rights than the user. Null: the user's role.
    /// </summary>
    public abstract Lite<RoleEntity>? Role { get; }
}

public static class AppGrantsLogic
{
    /// <summary>
    /// A delegated session can be used for this long after the login (<see cref="AuthTokenServer.SessionStartClaim"/>), even if
    /// <see cref="AuthTokenConfigurationEmbedded.MaxSessionDuration"/> allows more. Then the App has to log in again with a fresh token
    /// of the identity provider, so that disabling the user or the App there (or its conditional access) takes effect.
    /// </summary>
    public static TimeSpan MaxDelegatedSession = TimeSpan.FromHours(8);

    static Func<GrantEntity, AppEntity, GrantInfo> CreateGrantInfo = null!;

    static ResetLazy<FrozenDictionary<string, AppEntity>> AppsByClientId = null!;

    /// <summary>Active Grants of active Apps.</summary>
    public static ResetLazy<FrozenDictionary<Lite<GrantEntity>, GrantInfo>> ActiveGrants = null!;

    /// <summary>The Grant of the current request, or null if the user is not acting through an App.</summary>
    public static GrantInfo? CurrentGrant =>
        GrantEntity.Current is { } grant ? ActiveGrants.Value.TryGetC(grant) : null;

    /// <param name="createGrantInfo">Builds the Host's <see cref="GrantInfo"/> from an active Grant and its App.</param>
    public static void Start(SchemaBuilder sb, Func<GrantEntity, AppEntity, GrantInfo> createGrantInfo)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        CreateGrantInfo = createGrantInfo;

        sb.Include<AppEntity>()
            .WithQuery(() => a => new
            {
                Entity = a,
                a.Id,
                a.Name,
                a.ClientId,
                a.Origin,
                a.State,
            });

        sb.Include<GrantEntity>()
            .WithUniqueIndex(g => new { g.User, g.App }, g => g.State == GrantState.Active)
            .WithExpressionFrom((AppEntity a) => a.Grants())
            .WithExpressionFrom((UserEntity u) => u.Grants())
            .WithQuery(() => g => new
            {
                Entity = g,
                g.Id,
                g.App,
                g.User,
                g.State,
                g.CreationDate,
                g.LastLogin,
            });

        AppGraph.Register();
        GrantGraph.Register();

        AppsByClientId = sb.GlobalLazy(() => Database.Query<AppEntity>().ToFrozenDictionaryEx(a => a.ClientId, StringComparer.OrdinalIgnoreCase),
            new InvalidateWith(typeof(AppEntity)));

        ActiveGrants = sb.GlobalLazy(() =>
        {
            var apps = Database.Query<AppEntity>().Where(a => a.State == AppState.Active).ToDictionary(a => a.ToLite());

            return Database.Query<GrantEntity>()
                .Where(g => g.State == GrantState.Active && g.App.Entity.State == AppState.Active)
                .ToList()
                .ToFrozenDictionaryEx(g => g.ToLite(), g => CreateGrantInfo(g, apps.GetOrThrow(g.App)));
        }, new InvalidateWith(typeof(GrantEntity), typeof(AppEntity)));

        sb.Include<UsedAuthorizationCodeEntity>();

        AuthTokenServer.ApplyDelegation = ApplyDelegation;

        if (sb.WebServerBuilder != null)
            AppGrantsServer.Start(sb.WebServerBuilder);
    }

    /// <summary>A type condition for the Grants of the current user, e.g. to let users manage their own Grants and administrators all.</summary>
    public static void RegisterUserTypeCondition(SchemaBuilder sb, TypeConditionSymbol typeCondition)
    {
        TypeConditionLogic.RegisterCompile<GrantEntity>(typeCondition, g => g.User.Is(UserEntity.Current));
    }

    [AutoExpressionField]
    public static IQueryable<GrantEntity> Grants(this AppEntity a) => As.Expression(() => Database.Query<GrantEntity>().Where(g => g.App.Is(a)));

    [AutoExpressionField]
    public static IQueryable<GrantEntity> Grants(this UserEntity u) => As.Expression(() => Database.Query<GrantEntity>().Where(g => g.User.Is(u)));

    /// <summary>
    /// The role an App acts with: the user's role ∩ the Grant's role. Trivial merge roles are created the first time a
    /// combination is used, invalidating the rule caches.
    /// </summary>
    public static Lite<RoleEntity> EffectiveRole(Lite<RoleEntity> userRole, Lite<RoleEntity>? grantRole) =>
        grantRole == null ? userRole : AuthLogic.GetOrCreateTrivialMergeRole(MergeStrategy.Intersection, [userRole, grantRole]);

    /// <summary>The active App with this OAuth <c>client_id</c>, or null.</summary>
    /// <summary>
    /// The active App with this client_id, or null. With <paramref name="throwError"/>, says why not instead: no client_id,
    /// an unknown one, or a suspended App.
    /// </summary>
    public static AppEntity? GetActiveApp(string? clientId, bool throwError = false)
    {
        if (clientId == null)
            return throwError ? throw new ApplicationException("No client_id in the request") : null;

        var app = AppsByClientId.Value.TryGetC(clientId);
        if (app == null)
            return throwError ? throw new ApplicationException($"Unknown client_id '{clientId}'") : null;

        if (app.State != AppState.Active)
            return throwError ? throw new ApplicationException(AppGrantsMessage.TheApp0IsSuspended.NiceToString(app)) : null;

        return app;
    }

    /// <summary>
    /// How an App is created for a client that registers itself with a client metadata document (CIMD), the way MCP hosts do.
    /// Null turns CIMD off: an https client_id is then looked up like any other. By default every new App waits for an administrator.
    /// </summary>
    public static ClientMetadataOptions? ClientMetadata { get; set; } = new ClientMetadataOptions();

    /// <summary>Fetches a client metadata document; replaceable in tests.</summary>
    public static Func<string, CancellationToken, Task<ClientMetadataFetcher.Fetched>> FetchMetadata = ClientMetadataFetcher.FetchAsync;

    static readonly ConcurrentDictionary<string, DateTime> MetadataFreshUntil = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The App an authorization request names, in any state (the caller refuses a suspended one and shows a pending one), or null when
    /// there is none. A client_id that is an https URL is a client metadata document: on first use it creates the App, and later
    /// fetches, once the previous one is stale, refresh its redirect URLs. An App an administrator created with such a client_id
    /// (<see cref="AppOrigin.Registered"/>) is never fetched. Throws <see cref="InvalidClientException"/> for a refused document.
    /// </summary>
    public static async Task<AppEntity?> GetAuthorizingAppAsync(string? clientId, CancellationToken ct = default)
    {
        if (clientId.IsNullOrEmpty())
            return null;

        var existing = AppsByClientId.Value.TryGetC(clientId);
        if (ClientMetadata == null || !ClientMetadataFetcher.IsClientIdUrl(clientId) || existing != null && existing.Origin != AppOrigin.Metadata)
            return existing;
        if (existing?.State == AppState.Suspended)
            return existing;
        if (existing != null && MetadataFreshUntil.TryGetValue(existing.ClientId, out var until) && until > Clock.Now)
            return existing;

        ClientMetadataFetcher.ParseClientIdUrl(clientId);
        var fetched = await FetchMetadata(clientId, ct);
        MetadataFreshUntil[clientId] = Clock.Now.Add(fetched.MaxAge);
        var metadata = fetched.Metadata;

        if (existing != null)
        {
            if (existing.RedirectUrls.SequenceEqual(metadata.RedirectUris))
                return existing;

            using (AuthLogic.Disable())
            using (OperationSystemSession())
            {
                var app = existing.ToLite().Retrieve();
                app.RedirectUrls = metadata.RedirectUris.ToMList();
                app.Execute(AppOperation.Save);
                return app;
            }
        }

        var takenNames = AppsByClientId.Value.Values.Select(a => a.Name.ToLowerInvariant()).ToHashSet();
        var newApp = NewMetadataApp(metadata, ClientMetadata, takenNames);
        try
        {
            using (AuthLogic.Disable())
            using (OperationSystemSession())
                newApp.Execute(AppOperation.Save);
        }
        catch (UniqueKeyException)
        {
            // Two first requests at once: the other one created it
            using (AuthLogic.Disable())
                return Database.Query<AppEntity>().SingleOrDefaultEx(a => a.ClientId == clientId);
        }
        return newApp;
    }

    /// <summary>The system user's session if there is one, so the operation log says who created the App.</summary>
    static IDisposable? OperationSystemSession() => AuthLogic.SystemUser is { } system ? UserHolder.UserSession(system) : null;

    /// <summary>
    /// The App for a client first seen through its metadata document, not saved: filled from the document, Active if
    /// <see cref="ClientMetadataOptions.IsTrusted"/> says so (otherwise PendingApproval), then completed by <see cref="ClientMetadataOptions.CreateApp"/>.
    /// </summary>
    public static AppEntity NewMetadataApp(ClientMetadata metadata, ClientMetadataOptions options, HashSet<string> takenNames)
    {
        var app = new AppEntity
        {
            Name = UniqueAppName(metadata.ClientName, metadata.Host, takenNames),
            ClientId = metadata.ClientId,
            ClientType = AppClientType.Public,
            Origin = AppOrigin.Metadata,
            RedirectUrls = metadata.RedirectUris.ToMList(),
            State = options.IsTrusted?.Invoke(metadata) == true ? AppState.Active : AppState.PendingApproval,
        };
        options.CreateApp?.Invoke(app, metadata);
        return app;
    }

    /// <summary>The document's name, or with the host when another App has it (names are unique), at most 100 characters.</summary>
    public static string UniqueAppName(string clientName, string host, HashSet<string> takenNames)
    {
        var candidates = new[] { clientName, $"{clientName} ({host})", host }.Select(n => n.Etc(100, ""));
        return candidates.FirstOrDefault(n => !takenNames.Contains(n.ToLowerInvariant())) ?? $"{host} {Guid.NewGuid()}".Etc(100, "");
    }

    /// <summary>The user's active Grant for the App, or null.</summary>
    public static GrantInfo? GetActiveGrant(Lite<AppEntity> app, Lite<UserEntity> user) =>
        ActiveGrants.Value.Values.FirstOrDefault(g => g.App.Is(app) && g.User.Is(user));

    /// <summary>
    /// Exact match with a registered redirect URL. For public Apps a registered loopback URL also matches any port (RFC 8252 §7.3),
    /// because native apps (CLI, MCP clients) listen on a random free port.
    /// </summary>
    public static bool IsRegisteredRedirectUrl(AppEntity app, string? redirectUrl)
    {
        if (redirectUrl == null || !Uri.TryCreate(redirectUrl, UriKind.Absolute, out var requested))
            return false;

        return app.RedirectUrls.Any(registered => registered == redirectUrl ||
            app.ClientType == AppClientType.Public && requested.IsLoopback && Uri.TryCreate(registered, UriKind.Absolute, out var r) && r.IsLoopback &&
            r.Scheme == requested.Scheme && r.Host == requested.Host && r.AbsolutePath == requested.AbsolutePath && r.Query == requested.Query);
    }

    /// <summary>A new random client secret (256 bits, base64url). Only its <see cref="HashSecret"/> is stored.</summary>
    public static string NewSecret() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA-256 is enough: the secrets are random, not chosen by people.</summary>
    public static string HashSecret(string secret) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    /// <summary>Whether <paramref name="secret"/> is one of the App's current secrets (compared in constant time).</summary>
    public static bool VerifySecret(AppEntity app, string? secret)
    {
        if (string.IsNullOrEmpty(secret))
            return false;

        var hash = Convert.FromBase64String(HashSecret(secret));
        var now = Clock.Now;

        return app.ClientSecrets
            .Where(s => s.ExpiresAt == null || now < s.ExpiresAt)
            .Aggregate(false, (found, s) => CryptographicOperations.FixedTimeEquals(hash, Convert.FromBase64String(s.Hash)) | found);
    }

    public static TimeSpan AuthorizationCodeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Revokes the Grant on behalf of its App (OAuth token revocation), as its user, so the operation log records who.
    /// Ignored if it is not active or belongs to another App.
    /// </summary>
    public static void RevokeGrant(Lite<GrantEntity> grantLite, string clientId)
    {
        using (AuthLogic.Disable())
        {
            var grant = grantLite.Retrieve();
            if (grant.State != GrantState.Active || !string.Equals(grant.App.InDB(a => a.ClientId), clientId, StringComparison.OrdinalIgnoreCase))
                return;

            using (UserHolder.UserSession(new UserWithClaims(grant.User.Retrieve())))
                grant.Execute(GrantOperation.Revoke);
        }
    }

    /// <summary>
    /// Records that an authorization code was exchanged. False if it already was: a code works only once (RFC 6749 §4.1.2),
    /// on any server thanks to the unique index.
    /// </summary>
    public static bool MarkCodeAsUsed(string codeId)
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<UsedAuthorizationCodeEntity>())
        {
            try
            {
                using (var tr = Transaction.ForceNew())
                {
                    var limit = Clock.Now - AuthorizationCodeLifetime - TimeSpan.FromMinutes(5);
                    Database.Query<UsedAuthorizationCodeEntity>().Where(c => c.UsedOn < limit).UnsafeDelete();

                    new UsedAuthorizationCodeEntity { CodeId = codeId, UsedOn = Clock.Now }.Save();
                    tr.Commit();
                    return true;
                }
            }
            catch (UniqueKeyException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Narrows a delegated session or token to the Grant: checks the Grant is still active and the session not too old,
    /// and replaces the Role claim by the effective role. Called on every token creation and refresh.
    /// </summary>
    public static void ApplyDelegation(UserWithClaims userWithClaims, Lite<Entity> delegation, AuthToken.AuthToken? oldToken)
    {
        if (delegation is not Lite<GrantEntity> grantLite)
            throw new AuthenticationException($"Unexpected delegation {delegation}");

        var grant = ActiveGrants.Value.TryGetC(grantLite);
        if (grant == null || !grant.User.Is(userWithClaims.User))
            throw new AuthenticationException(AppGrantsMessage.TheAccessOf0HasBeenRevoked.NiceToString(grantLite));

        // Set by AuthTokenServer.CreateToken before calling this: the login, kept on refresh
        var now = Clock.Now;
        var start = (DateTime)userWithClaims.Claims[AuthTokenServer.SessionStartClaim]!;

        if (start + MaxDelegatedSession < now)
            throw new AuthenticationException(AppGrantsMessage.TheSessionOf0HasExpiredLogInAgain.NiceToString(grant.App));

        var userRole = (Lite<RoleEntity>)userWithClaims.Claims["Role"]!;
        userWithClaims.Claims["Role"] = EffectiveRole(userRole, grant.Role);

        if (oldToken == null) // a login, not a refresh
        {
            using (AuthLogic.Disable())
                grantLite.InDB().Where(g => g.LastLogin == null || g.LastLogin < now.AddMinutes(-1)).UnsafeUpdate(g => g.LastLogin, g => now);
        }
    }

    class AppGraph : Graph<AppEntity, AppState>
    {
        public static void Register()
        {
            GetState = a => a.State;

            new Execute(AppOperation.Save)
            {
                FromStates = { AppState.Active, AppState.Suspended, AppState.PendingApproval },
                ToStates = { AppState.Active, AppState.Suspended, AppState.PendingApproval },
                CanBeNew = true,
                CanBeModified = true,
                Execute = (a, _) => { },
            }.Register();

            new Execute(AppOperation.Approve)
            {
                FromStates = { AppState.PendingApproval },
                ToStates = { AppState.Active },
                Execute = (a, _) => a.State = AppState.Active,
            }.Register();

            new Execute(AppOperation.Suspend)
            {
                FromStates = { AppState.Active, AppState.PendingApproval },
                ToStates = { AppState.Suspended },
                Execute = (a, _) => a.State = AppState.Suspended,
            }.Register();

            new Execute(AppOperation.Reactivate)
            {
                FromStates = { AppState.Suspended },
                ToStates = { AppState.Active },
                Execute = (a, _) => a.State = AppState.Active,
            }.Register();

            new Graph<GrantEntity>.ConstructFrom<AppEntity>(AppOperation.CreateGrant)
            {
                CanConstruct = a =>
                    a.State == AppState.PendingApproval ? AppGrantsMessage.TheApp0IsWaitingForAnAdministratorToApproveIt.NiceToString(a) :
                    a.State != AppState.Active ? AppGrantsMessage.TheApp0IsSuspended.NiceToString(a) : null,
                Construct = (a, _) => new GrantEntity
                {
                    App = a.ToLite(),
                    User = UserEntity.Current,
                    State = GrantState.Active,
                },
            }.Register();
        }
    }

    class GrantGraph : Graph<GrantEntity, GrantState>
    {
        public static void Register()
        {
            GetState = g => g.State;

            new Execute(GrantOperation.Save)
            {
                FromStates = { GrantState.Active },
                ToStates = { GrantState.Active },
                CanBeNew = true,
                CanBeModified = true,
                Execute = (g, _) => { },
            }.Register();

            new Execute(GrantOperation.Revoke)
            {
                FromStates = { GrantState.Active },
                ToStates = { GrantState.Revoked },
                Execute = (g, _) => g.State = GrantState.Revoked,
            }.Register();

            new Delete(GrantOperation.Delete)
            {
                FromStates = { GrantState.Revoked },
                Delete = (g, _) => g.Delete(),
            }.Register();
        }
    }
}

/// <summary>
/// How Apps are created for clients that register with a client metadata document (see <see cref="AppGrantsLogic.ClientMetadata"/>).
/// Both run once, when the client is first seen; later fetches only refresh its redirect URLs.
/// </summary>
public class ClientMetadataOptions
{
    /// <summary>
    /// Whether the new App starts Active instead of PendingApproval, e.g. <c>m => m.Host == "claude.ai"</c>. The host is what identifies
    /// the client; the name and the rest of the document are its own claims.
    /// </summary>
    public Func<ClientMetadata, bool>? IsTrusted { get; set; }

    /// <summary>
    /// Completes the new App before it is saved: its MIXINS (whatever the Host limits an App and its Grants by, not only a role),
    /// Description, SkipConsent, even its State. It arrives filled from the document, in the state IsTrusted chose. To refuse the
    /// client, throw an <see cref="InvalidClientException"/>: the browser gets it.
    /// </summary>
    public Action<AppEntity, ClientMetadata>? CreateApp { get; set; }
}

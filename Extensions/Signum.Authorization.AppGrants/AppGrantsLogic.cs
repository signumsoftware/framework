using System.Collections.Frozen;
using System.Security.Authentication;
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
    /// A delegated session can be refreshed for this long after the login. Then the App has to log in again with a fresh token
    /// of the identity provider, so that disabling the user or the App there (or its conditional access) takes effect.
    /// </summary>
    public static TimeSpan MaxDelegatedSession = TimeSpan.FromHours(8);

    public const string DelegationStartClaim = "DelegationStart";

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

        sb.Schema.EntityEventsGlobal.PreSaving += (entity, ctx) =>
        {
            if (entity.IsNew && GrantEntity.Current is { } grant && MixinDeclarations.IsDeclared(entity.GetType(), typeof(GrantMixin)))
            {
                entity.Mixin<GrantMixin>().Grant = grant;
                ctx.InvalidateGraph();
            }
        };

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

        AuthServer.DelegatedLogin = DelegatedLogin;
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

    /// <summary>
    /// Login of the user through an App (the token was issued to <paramref name="clientId"/>). Returns the user's active Grant.
    /// If a new Grant needs no choices of the user (it is valid as created), the consent at the identity provider is enough
    /// and it is created automatically; otherwise the user has to create it first.
    /// </summary>
    public static Lite<Entity>? DelegatedLogin(string clientId, UserEntity user)
    {
        var app = AppsByClientId.Value.TryGetC(clientId);
        if (app == null)
            return null;

        if (app.State != AppState.Active)
            throw new AuthenticationException(AppGrantsMessage.TheApp0IsSuspended.NiceToString(app));

        var grant = ActiveGrants.Value.Values.FirstOrDefault(g => g.App.Is(app) && g.User.Is(user));
        if (grant != null)
            return grant.Grant;

        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<GrantEntity>())
        {
            var newGrant = new GrantEntity
            {
                User = user.ToLite(),
                App = app.ToLite(),
                State = GrantState.Active,
            };

            var error = newGrant.FullIntegrityCheck();
            if (error != null)
                throw new AuthenticationException(AppGrantsMessage._0HasNoAccessToYourAccountYetGrantItInYourProfileUnderApps1.NiceToString(app,
                    error.Values.SelectMany(ic => ic.Errors.Values).ToString(", ")));

            return newGrant.Save().ToLite();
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

        var now = Clock.Now;
        var start =
            oldToken?.Claims.TryGetCN(DelegationStartClaim) as DateTime? ??
            (UserHolder.Current is { } current && current.User.Is(userWithClaims.User) ? current.GetClaim(DelegationStartClaim) as DateTime? : null);

        if (start != null && start.Value + MaxDelegatedSession < now)
            throw new AuthenticationException(AppGrantsMessage.TheSessionOf0HasExpiredLogInAgain.NiceToString(grant.App));

        userWithClaims.Claims[DelegationStartClaim] = start ?? now;

        var userRole = (Lite<RoleEntity>)userWithClaims.Claims["Role"]!;
        userWithClaims.Claims["Role"] = EffectiveRole(userRole, grant.Role);

        if (start == null)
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
                FromStates = { AppState.Active, AppState.Suspended },
                ToStates = { AppState.Active, AppState.Suspended },
                CanBeNew = true,
                CanBeModified = true,
                Execute = (a, _) => { },
            }.Register();

            new Execute(AppOperation.Suspend)
            {
                FromStates = { AppState.Active },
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
                CanConstruct = a => a.State != AppState.Active ? AppGrantsMessage.TheApp0IsSuspended.NiceToString(a) : null,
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

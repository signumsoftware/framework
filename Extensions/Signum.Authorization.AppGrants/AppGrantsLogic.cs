using System.Collections.Frozen;
using System.Security.Authentication;
using Signum.Authorization.AuthToken;
using Signum.Authorization.Rules;

namespace Signum.Authorization.AppGrants;

public static class AppGrantsLogic
{
    /// <summary>
    /// A delegated session can be refreshed for this long after the login. Then the App has to log in again with a fresh token
    /// of the identity provider, so that disabling the user or the App there (or its conditional access) takes effect.
    /// </summary>
    public static TimeSpan MaxDelegatedSession = TimeSpan.FromHours(8);

    public const string DelegationStartClaim = "DelegationStart";

    /// <param name="Scopes">Per scope root type (e.g. projects), the entities the Grant is restricted to (see <see cref="RegisterScope"/>).</param>
    public record GrantInfo(Lite<GrantEntity> Grant, Lite<UserEntity> User, Lite<AppEntity> App, FrozenSet<Lite<RoleEntity>> Roles, FrozenDictionary<Type, object> Scopes);

    record ScopeRegistration(Type MixinType, Func<MixinEntity, IReadOnlyCollection<Lite<Entity>>> GetList, Func<IEnumerable<Lite<Entity>>, object> ToFrozenSet);

    static readonly Dictionary<Type, ScopeRegistration> scopes = new();

    /// <summary>
    /// Registers a Host mixin, declared on both <see cref="AppEntity"/> and <see cref="GrantEntity"/>, that restricts the data an App can reach
    /// to some <typeparamref name="T"/> (e.g. projects). On the App it lists what the App may be granted (empty: anything),
    /// on the Grant what the user chose (empty: everything the App may be granted).
    /// Enforce it with a type condition that uses <see cref="CurrentScope{T}"/> in the roles of the Apps.
    /// </summary>
    public static void RegisterScope<M, T>(Expression<Func<M, MList<Lite<T>>>> list)
        where M : MixinEntity
        where T : Entity
    {
        if (!MixinDeclarations.IsDeclared(typeof(AppEntity), typeof(M)) || !MixinDeclarations.IsDeclared(typeof(GrantEntity), typeof(M)))
            throw new InvalidOperationException($"{typeof(M).Name} should be declared as mixin of both {nameof(AppEntity)} and {nameof(GrantEntity)}");

        var func = list.Compile();
        scopes.Add(typeof(T), new ScopeRegistration(typeof(M), m => func((M)m).Cast<Lite<Entity>>().ToList(), lites => lites.Cast<Lite<T>>().ToFrozenSet()));

        Validator.PropertyValidator(Expression.Lambda<Func<M, object?>>(list.Body, list.Parameters)).StaticPropertyValidation += (m, pi) =>
        {
            if (((M)m).MainEntity is not GrantEntity grant || grant.App == null)
                return null;

            AppEntity app;
            using (AuthLogic.Disable())
                app = grant.App.RetrieveAndRemember();

            var allowed = func(app.Mixin<M>());
            var notAllowed = allowed.Any() ? func((M)m).Where(l => !allowed.Contains(l)).ToList() : [];

            return notAllowed.Any() ? AppGrantsMessage._0IsNotAllowedForTheApp1.NiceToString(notAllowed.CommaAnd(), app) : null;
        };
    }

    /// <summary>
    /// The <typeparamref name="T"/> the current request may reach, or null if it is not restricted: not acting through an App,
    /// or neither the Grant nor the App restrict <typeparamref name="T"/>. Uses no database, so it can be used in type conditions:
    /// <c>p => AppGrantsLogic.CurrentScope&lt;ProjectEntity&gt;() == null || AppGrantsLogic.CurrentScope&lt;ProjectEntity&gt;()!.Contains(p.ToLite())</c>
    /// Returned as <see cref="IReadOnlyCollection{T}"/> so <c>Contains</c> binds to <see cref="Enumerable.Contains{TSource}(IEnumerable{TSource}, TSource)"/>, which the query provider translates.
    /// </summary>
    public static IReadOnlyCollection<Lite<T>>? CurrentScope<T>() where T : Entity =>
        CurrentGrant?.Scopes.TryGetC(typeof(T)) as IReadOnlyCollection<Lite<T>>;

    static FrozenDictionary<Type, object> GetScopes(GrantEntity grant, AppEntity app) =>
        scopes.Select(kvp =>
        {
            var chosen = kvp.Value.GetList(grant.GetMixin(kvp.Value.MixinType));
            var list = chosen.Any() ? chosen : kvp.Value.GetList(app.GetMixin(kvp.Value.MixinType));
            return list.Any() ? KeyValuePair.Create(kvp.Key, kvp.Value.ToFrozenSet(list)) : (KeyValuePair<Type, object>?)null;
        })
        .NotNull()
        .ToFrozenDictionary();

    static ResetLazy<FrozenDictionary<string, AppEntity>> AppsByClientId = null!;

    /// <summary>Active Grants of active Apps: checked on every delegated request without accessing the database.</summary>
    public static ResetLazy<FrozenDictionary<Lite<GrantEntity>, GrantInfo>> ActiveGrants = null!;

    /// <summary>The Grant of the current request, or null if the user is not acting through an App.</summary>
    public static GrantInfo? CurrentGrant =>
        UserHolder.Current?.GetClaim(AuthTokenServer.DelegationClaim) is Lite<GrantEntity> grant ? ActiveGrants.Value.TryGetC(grant) : null;

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        PermissionLogic.RegisterTypes(typeof(AppGrantsPermission));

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

        if (MixinDeclarations.IsDeclared(typeof(OperationLogEntity), typeof(OperationLogGrantMixin)))
            OperationLogic.SurroundOperation += (operation, log, entity, args) =>
            {
                if (UserHolder.Current?.GetClaim(AuthTokenServer.DelegationClaim) is Lite<GrantEntity> grant)
                    log.Mixin<OperationLogGrantMixin>().Grant = grant;

                return null;
            };

        Validator.PropertyValidator((GrantEntity g) => g.Roles).StaticPropertyValidation += (g, pi) => ValidateRoles((GrantEntity)g);

        AppsByClientId = sb.GlobalLazy(() => Database.Query<AppEntity>().ToFrozenDictionaryEx(a => a.ClientId, StringComparer.OrdinalIgnoreCase),
            new InvalidateWith(typeof(AppEntity)));

        ActiveGrants = sb.GlobalLazy(() =>
        {
            var apps = Database.Query<AppEntity>().Where(a => a.State == AppState.Active).ToDictionary(a => a.ToLite());

            return Database.Query<GrantEntity>()
                .Where(g => g.State == GrantState.Active && g.App.Entity.State == AppState.Active)
                .ToList()
                .ToFrozenDictionaryEx(g => g.ToLite(), g => new GrantInfo(g.ToLite(), g.User, g.App, g.Roles.ToFrozenSet(), GetScopes(g, apps.GetOrThrow(g.App))));
        }, new InvalidateWith(typeof(GrantEntity), typeof(AppEntity)));

        AuthServer.DelegatedLogin = DelegatedLogin;
        AuthTokenServer.ApplyDelegation = ApplyDelegation;

        if (sb.WebServerBuilder != null)
            AppGrantsServer.Start(sb.WebServerBuilder);
    }

    [AutoExpressionField]
    public static IQueryable<GrantEntity> Grants(this AppEntity a) => As.Expression(() => Database.Query<GrantEntity>().Where(g => g.App.Is(a)));

    [AutoExpressionField]
    public static IQueryable<GrantEntity> Grants(this UserEntity u) => As.Expression(() => Database.Query<GrantEntity>().Where(g => g.User.Is(u)));

    static string? ValidateRoles(GrantEntity grant)
    {
        if (grant.App == null)
            return null;

        AppEntity app;
        using (AuthLogic.Disable())
            app = grant.App.RetrieveAndRemember();

        var notInApp = grant.Roles.Where(r => !app.Roles.Any(ar => ar.Role.Is(r))).ToList();
        if (notInApp.Any())
            return AppGrantsMessage.TheRole0IsNotOneOfTheRolesOfTheApp1.NiceToString(notInApp.CommaAnd(), app);

        var missing = app.Roles.Where(ar => ar.Mandatory && !grant.Roles.Contains(ar.Role)).Select(ar => ar.Role).ToList();
        if (missing.Any())
            return AppGrantsMessage.TheMandatoryRoles0OfTheApp1AreMissing.NiceToString(missing.CommaAnd(), app);

        return null;
    }

    static void AssertCanManage(GrantEntity grant)
    {
        if (!grant.User.Is(UserEntity.Current) && !AppGrantsPermission.ManageGrantsOfOtherUsers.IsAuthorized())
            throw new UnauthorizedAccessException(AppGrantsMessage.OnlyTheUserCanCreateOrRevokeTheirOwnGrants.NiceToString());
    }

    /// <summary>
    /// The role an App acts with: the user's role ∩ (the union of the Grant's roles).
    /// Trivial merge roles are created the first time a combination is used, invalidating the rule caches.
    /// </summary>
    public static Lite<RoleEntity> EffectiveRole(Lite<RoleEntity> userRole, IEnumerable<Lite<RoleEntity>> grantRoles)
    {
        var appRole = AuthLogic.GetOrCreateTrivialMergeRole(MergeStrategy.Union, grantRoles.ToList());

        return AuthLogic.GetOrCreateTrivialMergeRole(MergeStrategy.Intersection, [userRole, appRole]);
    }

    /// <summary>
    /// Login of the user through an App (the token was issued to <paramref name="clientId"/>). Returns the user's active Grant.
    /// If the App has only mandatory roles, the consent at the identity provider is enough and the Grant is created automatically.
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

        if (app.Roles.Any(r => !r.Mandatory))
            throw new AuthenticationException(AppGrantsMessage._0HasNoAccessToYourAccountYetGrantItInYourProfileUnderApps.NiceToString(app));

        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<GrantEntity>())
        {
            return new GrantEntity
            {
                User = user.ToLite(),
                App = app.ToLite(),
                Roles = app.Roles.Select(r => r.Role).ToMList(),
                State = GrantState.Active,
            }.Save().ToLite();
        }
    }

    /// <summary>
    /// Narrows a delegated session or token to the Grant: checks the Grant is still active and the session not too old,
    /// and replaces the Role claim by the effective role. Called on login, on every token refresh and on re-login.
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
        userWithClaims.Claims["Role"] = EffectiveRole(userRole, grant.Roles);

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
                    Roles = a.Roles.Where(r => r.Mandatory).Select(r => r.Role).ToMList(),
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
                Execute = (g, _) => AssertCanManage(g),
            }.Register();

            new Execute(GrantOperation.Revoke)
            {
                FromStates = { GrantState.Active },
                ToStates = { GrantState.Revoked },
                Execute = (g, _) =>
                {
                    AssertCanManage(g);
                    g.State = GrantState.Revoked;
                },
            }.Register();

            new Delete(GrantOperation.Delete)
            {
                FromStates = { GrantState.Revoked },
                Delete = (g, _) => g.Delete(),
            }.Register();
        }
    }
}

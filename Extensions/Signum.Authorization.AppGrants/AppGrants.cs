using Signum.Authorization.AuthToken;

namespace Signum.Authorization.AppGrants;

/// <summary>
/// An external application (web app, CLI, MCP client...) registered at the identity provider that may act on behalf of users.
/// It never gets more rights than the user. What it may do is defined by the Host through mixins on the App and on its Grants,
/// read into a <see cref="GrantInfo"/>.
/// </summary>
[EntityKind(EntityKind.Main, EntityData.Master)]
public class AppEntity : Entity
{
    [UniqueIndex]
    [StringLengthValidator(Min = 1, Max = 100)]
    public string Name { get; set; }

    [StringLengthValidator(MultiLine = true)]
    public string? Description { get; set; }

    /// <summary>Client ID of the application at the identity provider, matched with the <c>azp</c> / <c>appid</c> claim of the token.</summary>
    [UniqueIndex]
    [StringLengthValidator(Min = 1, Max = 200)]
    public string ClientId { get; set; }

    public AppState State { get; set; }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

public enum AppState
{
    Active,
    Suspended,
}

[AutoInit]
public static class AppOperation
{
    public static readonly ExecuteSymbol<AppEntity> Save;
    public static readonly ExecuteSymbol<AppEntity> Suspend;
    public static readonly ExecuteSymbol<AppEntity> Reactivate;
    public static readonly ConstructSymbol<GrantEntity>.From<AppEntity> CreateGrant;
}

/// <summary>
/// One user's agreement that an App may act on their behalf. The user can also be a bot user (a <see cref="UserEntity"/>
/// for the App itself, created by an administrator). Who may manage which Grants is decided by type conditions
/// (see <see cref="AppGrantsLogic.RegisterUserTypeCondition"/>).
/// </summary>
[EntityKind(EntityKind.Main, EntityData.Master)]
public class GrantEntity : Entity
{
    public Lite<UserEntity> User { get; set; }

    public Lite<AppEntity> App { get; set; }

    public GrantState State { get; set; }

    public DateTime CreationDate { get; set; } = Clock.Now;

    public DateTime? LastLogin { get; set; }

    /// <summary>The Grant the current request acts through, or null if the user is not acting through an App.</summary>
    public static Lite<GrantEntity>? Current => UserHolder.Current?.GetClaim(AuthTokenServer.DelegationClaim) as Lite<GrantEntity>;

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => App + " → " + User);
}

/// <summary>Revoked is final: to grant access again a new Grant is created.</summary>
public enum GrantState
{
    Active,
    Revoked,
}

[AutoInit]
public static class GrantOperation
{
    public static readonly ExecuteSymbol<GrantEntity> Save;
    public static readonly ExecuteSymbol<GrantEntity> Revoke;
    public static readonly DeleteSymbol<GrantEntity> Delete;
}

/// <summary>
/// Records the Grant through which an App created the entity, e.g. on <see cref="OperationLogEntity"/> (whose user is the Grant's user).
/// Set automatically when a new entity is saved while acting through an App.
/// </summary>
public class GrantMixin : MixinEntity
{
    GrantMixin(ModifiableEntity mainEntity, MixinEntity? next) : base(mainEntity, next)
    {
    }

    public Lite<GrantEntity>? Grant { get; set; }
}

public enum AppGrantsMessage
{
    [Description("The access of {0} has been revoked")]
    TheAccessOf0HasBeenRevoked,
    [Description("The session of {0} has expired, log in again")]
    TheSessionOf0HasExpiredLogInAgain,
    [Description("{0} has no access to your account yet, grant it in your profile under Apps: {1}")]
    _0HasNoAccessToYourAccountYetGrantItInYourProfileUnderApps1,
    [Description("This endpoint is not available to Apps")]
    ThisEndpointIsNotAvailableToApps,
    [Description("The App {0} is suspended")]
    TheApp0IsSuspended,
}

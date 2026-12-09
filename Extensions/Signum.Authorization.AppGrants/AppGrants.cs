using Signum.Authorization.AuthToken;
using Signum.Authorization.Rules;

namespace Signum.Authorization.AppGrants;

/// <summary>
/// An external application (web app, CLI, MCP client...) registered at the identity provider that may act on behalf of users.
/// It never gets more rights than the user: the effective role is the user's role ∩ the roles chosen in the user's <see cref="GrantEntity"/>.
/// The Host can add mixins (e.g. allowed projects) that the Grants refine.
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

    /// <summary>The roles the App may act with. Their descriptions are shown to the user when granting access.</summary>
    [PreserveOrder, CountIsValidator(ComparisonType.GreaterThan, 0)]
    public MList<AppRoleEmbedded> Roles { get; set; } = new MList<AppRoleEmbedded>();

    public AppState State { get; set; }

    protected override string? PropertyValidation(PropertyInfo pi)
    {
        if (pi.Name == nameof(Roles))
        {
            var repeated = Roles.GroupBy(r => r.Role).Where(gr => gr.Count() > 1).Select(gr => gr.Key).ToList();
            if (repeated.Any())
                return ValidationMessage._0HasSomeRepeatedElements1.NiceToString(pi.NiceName(), repeated.CommaAnd());
        }

        return base.PropertyValidation(pi);
    }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

public class AppRoleEmbedded : EmbeddedEntity
{
    public Lite<RoleEntity> Role { get; set; }

    /// <summary>Always included in the Grants of the App. Otherwise the user can choose it.</summary>
    public bool Mandatory { get; set; }

    public override string ToString() => $"{Role}{(Mandatory ? " *" : "")}";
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
/// One user's agreement that an App may act on their behalf with a subset of the App's roles (all the mandatory ones included).
/// The user can also be a bot user (a <see cref="UserEntity"/> for the App itself, created by an administrator).
/// </summary>
[EntityKind(EntityKind.Main, EntityData.Master)]
public class GrantEntity : Entity
{
    public Lite<UserEntity> User { get; set; }

    public Lite<AppEntity> App { get; set; }

    [NoRepeatValidator, CountIsValidator(ComparisonType.GreaterThan, 0)]
    public MList<Lite<RoleEntity>> Roles { get; set; } = new MList<Lite<RoleEntity>>();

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

[AutoInit]
public static class AppGrantsPermission
{
    /// <summary>Create and revoke Grants of other users, e.g. of a bot user acting as the App itself.</summary>
    public static PermissionSymbol ManageGrantsOfOtherUsers;
}

/// <summary>Records in the operation log the Grant through which an App made the change (the log's user is the Grant's user).</summary>
public class OperationLogGrantMixin : MixinEntity
{
    OperationLogGrantMixin(ModifiableEntity mainEntity, MixinEntity? next) : base(mainEntity, next)
    {
    }

    public Lite<GrantEntity>? Grant { get; set; }
}

public enum AppGrantsMessage
{
    [Description("The role {0} is not one of the roles of the App {1}")]
    TheRole0IsNotOneOfTheRolesOfTheApp1,
    [Description("The mandatory roles {0} of the App {1} are missing")]
    TheMandatoryRoles0OfTheApp1AreMissing,
    [Description("Only the user can create or revoke their own Grants")]
    OnlyTheUserCanCreateOrRevokeTheirOwnGrants,
    [Description("The access of {0} has been revoked")]
    TheAccessOf0HasBeenRevoked,
    [Description("The session of {0} has expired, log in again")]
    TheSessionOf0HasExpiredLogInAgain,
    [Description("{0} has no access to your account yet, grant it in your profile under Apps")]
    _0HasNoAccessToYourAccountYetGrantItInYourProfileUnderApps,
    [Description("This endpoint is not available to Apps")]
    ThisEndpointIsNotAvailableToApps,
    [Description("The App {0} is suspended")]
    TheApp0IsSuspended,
    [Description("{0} is not allowed for the App {1}")]
    _0IsNotAllowedForTheApp1,
}

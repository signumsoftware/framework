using Signum.Authorization.AuthToken;

namespace Signum.Authorization.AppGrants;

/// <summary>
/// An external application (web app, CLI, MCP client...) that may act on behalf of users: an OAuth client of this application,
/// which is the authorization server (authorization code flow with PKCE, see AppGrantsServer).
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

    /// <summary>The OAuth <c>client_id</c> of the App. For a <see cref="AppOrigin.Metadata"/> App, the URL of its client metadata document.</summary>
    [UniqueIndex]
    [StringLengthValidator(Min = 1, Max = 200)]
    public string ClientId { get; set; }

    /// <summary>Confidential Apps (with a backend) authenticate with a secret at the token endpoint; public ones (CLI, MCP, single-page apps) cannot hold one.</summary>
    public AppClientType ClientType { get; set; }

    public AppOrigin Origin { get; set; }

    /// <summary>Only for confidential Apps. Several, so that a secret can be rotated without downtime. Stored as hashes only.</summary>
    [PreserveOrder]
    public MList<AppClientSecretEmbedded> ClientSecrets { get; set; } = new MList<AppClientSecretEmbedded>();

    /// <summary>
    /// Where the authorization codes may be sent, matched exactly. Public Apps may also register a loopback address
    /// (<c>http://127.0.0.1/…</c> or <c>http://localhost/…</c>), matched with any port (RFC 8252).
    /// </summary>
    [CountIsValidator(ComparisonType.GreaterThan, 0), NoRepeatValidator]
    public MList<string> RedirectUrls { get; set; } = new MList<string>();

    /// <summary>For first-party Apps an administrator fully trusts: the Grant is created without asking the user.</summary>
    public bool SkipConsent { get; set; }

    public AppState State { get; set; }

    protected override string? PropertyValidation(PropertyInfo pi)
    {
        if (pi.Name == nameof(RedirectUrls))
        {
            var invalid = RedirectUrls.FirstOrDefault(u => !IsValidRedirectUrl(u, ClientType));
            if (invalid != null)
                return AppGrantsMessage._0IsNotAValidRedirectUrl.NiceToString(invalid);
        }

        if (pi.Name == nameof(ClientSecrets) && ClientType == AppClientType.Public && ClientSecrets.Any())
            return AppGrantsMessage.PublicAppsHaveNoSecrets.NiceToString();

        return base.PropertyValidation(pi);
    }

    /// <summary>Absolute, without fragment, <c>https</c>; <c>http</c> only for loopback addresses.</summary>
    public static bool IsValidRedirectUrl(string url, AppClientType clientType) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && string.IsNullOrEmpty(uri.Fragment) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

public enum AppClientType
{
    Public,
    Confidential,
}

public class AppClientSecretEmbedded : EmbeddedEntity
{
    /// <summary>SHA-256 of the secret, base64. The secret is shown once, when generated.</summary>
    [StringLengthValidator(Min = 1, Max = 100)]
    public string Hash { get; set; }

    [StringLengthValidator(Max = 100)]
    public string? Description { get; set; }

    public DateTime CreationDate { get; set; } = Clock.Now;

    public DateTime? ExpiresAt { get; set; }

    public override string ToString() => $"{Description} ({CreationDate.ToShortDateString()})";
}

/// <summary>PendingApproval: created from a client metadata document (CIMD) and not yet approved by an administrator.</summary>
public enum AppState
{
    Active,
    Suspended,
    PendingApproval,
}

/// <summary>How the App came to exist.</summary>
public enum AppOrigin
{
    /// <summary>Created by an administrator.</summary>
    Registered,
    /// <summary>
    /// Created on first use from its client metadata document: the <c>client_id</c> is an https URL serving its name and redirect URLs
    /// (OAuth Client ID Metadata Documents, the registration MCP hosts use). The document stays the source of the redirect URLs.
    /// </summary>
    Metadata,
}

[AutoInit]
public static class AppOperation
{
    public static readonly ExecuteSymbol<AppEntity> Save;
    public static readonly ExecuteSymbol<AppEntity> Suspend;
    public static readonly ExecuteSymbol<AppEntity> Reactivate;
    public static readonly ExecuteSymbol<AppEntity> Approve;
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
/// The authorization codes already exchanged at the token endpoint: a code works only once, even on another server.
/// Rows older than the code lifetime are removed.
/// </summary>
[EntityKind(EntityKind.System, EntityData.Transactional)]
public class UsedAuthorizationCodeEntity : Entity
{
    [UniqueIndex]
    [StringLengthValidator(Min = 1, Max = 100)]
    public string CodeId { get; set; }

    public DateTime UsedOn { get; set; }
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

    /// <summary>Records the Grant of the App that creates the entity, if any.</summary>
    protected override void PreSaving(PreSavingContext ctx)
    {
        if (MainEntity is Entity { IsNew: true } && GrantEntity.Current is { } grant)
            Grant = grant;

        base.PreSaving(ctx);
    }
}

public enum AppGrantsMessage
{
    [Description("The access of {0} has been revoked")]
    TheAccessOf0HasBeenRevoked,
    [Description("The session of {0} has expired, log in again")]
    TheSessionOf0HasExpiredLogInAgain,
    [Description("This endpoint is not available to Apps")]
    ThisEndpointIsNotAvailableToApps,
    [Description("The App {0} is suspended")]
    TheApp0IsSuspended,
    [Description("{0} is not a valid redirect URL: absolute, https (http only for 127.0.0.1 or localhost), without fragment")]
    _0IsNotAValidRedirectUrl,
    [Description("Public Apps have no secrets")]
    PublicAppsHaveNoSecrets,
    [Description("{0} requests access")]
    _0RequestsAccess,
    [Description("Only to {0}")]
    OnlyTo0,
    [Description("Identified by {0}")]
    IdentifiedBy0,
    [Description("The App {0} is waiting for an administrator to approve it")]
    TheApp0IsWaitingForAnAdministratorToApproveIt,
    [Description("Return")]
    Return,
    [Description("Allow")]
    Allow,
    [Description("Deny")]
    Deny,
    [Description("Generate secret")]
    GenerateSecret,
    [Description("OAuth client")]
    OAuthClient,
    [Description("Access")]
    Access,
    [Description("Copy this secret now, it will not be shown again:")]
    CopyThisSecretNowItWillNotBeShownAgain,
}

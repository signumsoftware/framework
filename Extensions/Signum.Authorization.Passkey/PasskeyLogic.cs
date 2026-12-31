using Fido2NetLib;

namespace Signum.Authorization.Passkey;

public static class PasskeyLogic
{
    /// <summary>A user connected to an external provider signs in there, so it can not register or use passkeys.</summary>
    public static Func<UserEntity, bool> CanHavePasskey = u => u.ExternalId == null || UserEntity.AllowPasswordForUserWithExternalId;

    public static int MaxPasskeysPerUser = 20;

    /// <summary>
    /// Changes what the browser is asked for when the user adds a passkey, so it only offers the authenticators that
    /// <see cref="ValidatePasskey"/> is going to accept. Rejecting afterwards leaves a useless passkey in the device.
    /// <code>
    /// // Only security keys (YubiKey...): no Windows Hello / Touch ID, no password managers
    /// PasskeyLogic.CustomizeRegistration = (u, p) => p.AuthenticatorSelection!.AuthenticatorAttachment = AuthenticatorAttachment.CrossPlatform;
    ///
    /// // Ask for the attestation, to trust PasskeyEntity.AaGuid (synced providers usually give none)
    /// PasskeyLogic.CustomizeRegistration = (u, p) => p.AttestationPreference = AttestationConveyancePreference.Direct;
    /// </code>
    /// </summary>
    public static Action<UserEntity, RequestNewCredentialParams>? CustomizeRegistration;

    /// <summary>
    /// Decides if a passkey is accepted for a user: returns null to accept it, or the message for the user to reject it.
    /// It is called when the passkey is added (before saving it, without Id) and on every login (with the updated
    /// <see cref="PasskeyEntity.IsBackedUp"/>), so passkeys registered before a change of the rule stop working but are not deleted.
    /// <code>
    /// // Administrators can not use password managers or other synced passkeys
    /// PasskeyLogic.ValidatePasskey = (u, p) => p.IsBackupEligible &amp;&amp; u.Role.Is(adminRole) ? "Administrators need a passkey bound to one device" : null;
    ///
    /// // Only the authenticator models of the company (trustworthy only if CustomizeRegistration asks for the attestation)
    /// PasskeyLogic.ValidatePasskey = (u, p) => allowedAaGuids.Contains(p.AaGuid) ? null : "This kind of passkey is not allowed";
    /// </code>
    /// </summary>
    public static Func<UserEntity, PasskeyEntity, string?> ValidatePasskey = (u, p) => null;

    [AutoExpressionField]
    public static IQueryable<PasskeyEntity> Passkeys(this UserEntity u) =>
        As.Expression(() => Database.Query<PasskeyEntity>().Where(p => p.User.Is(u)));

    /// <summary>
    /// Lets local users sign in with passkeys (WebAuthn / FIDO2 discoverable credentials) instead of a password.
    /// <list type="bullet">
    /// <item>It exposes two anonymous endpoints, <c>api/passkey/loginOptions</c> and <c>api/passkey/login</c>, and
    /// four for the signed-in user to manage the own passkeys (adding one requires the current password).</item>
    /// <item>The client has to call <c>PasskeyClient.startPublic({ routes })</c> to get the button in the login page and the
    /// <c>/auth/passkeys</c> page (with <c>suggestAfterPasswordLogin</c> users are invited to add a passkey after signing in with password), and can add <c>PasskeyMenuItem</c> to the <c>LoginDropdown</c>.
    /// <c>PasskeyAdminClient.start({ routes })</c> in <c>MainAdmin.tsx</c> registers the view of <see cref="PasskeyEntity"/> for administrators.</item>
    /// <item>The relying party is taken from the request (host and origin). Behind a reverse proxy that does not forward the
    /// host, set <see cref="PasskeyServer.GetConfiguration"/>.</item>
    /// <item>A passkey is bound to the domain: one registered in <c>localhost</c> does not work in production.</item>
    /// <item>Browsers only allow WebAuthn in https (or localhost).</item>
    /// </list>
    /// </summary>
    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        AuthLogic.AssertStarted(sb);

        sb.Include<PasskeyEntity>()
            .WithDelete(PasskeyOperation.Delete)
            .WithExpressionFrom((UserEntity u) => u.Passkeys())
            .WithQuery(() => e => new
            {
                Entity = e,
                e.Id,
                e.User,
                e.Name,
                e.CreationDate,
                e.CreatedFromUserHostAddress,
                e.LastUsed,
                e.IsBackedUp,
            });

        if (sb.WebServerBuilder != null)
            PasskeyServer.Start(sb.WebServerBuilder.AuthTokenEncryptionKey);
    }

    public static PasskeyEntity? FindByCredentialId(byte[] credentialId)
    {
        using (AuthLogic.Disable())
            return Database.Query<PasskeyEntity>().SingleOrDefaultEx(p => p.CredentialId == credentialId);
    }

    public static byte[] UserHandle(Lite<UserEntity> user) => System.Text.Encoding.UTF8.GetBytes(user.Id.ToString());
}

using Signum.API.Filters;

#pragma warning disable CA1416 // Validate platform compatibility
namespace Signum.Authorization.AzureAD.Authorizer;

public class AzureADAuthorizer : ICustomAuthorizer, IDirectoryInviter
{ 
    public Func<string? /*adVariant*/, AzureADConfigurationEmbedded?> GetConfig;

    public AzureADAuthorizer(Func<string?, AzureADConfigurationEmbedded?> getConfig)
    {
        GetConfig = getConfig;
    }

    public virtual UserEntity Login(string userName, string password, out string authenticationType)
    {
        return AuthLogic.Login(userName, password, out authenticationType);
    }

    /// <summary>
    /// Whether somebody who signs in and has no user in the application gets one. True by default: override it to
    /// only let in users created beforehand (invited, imported).
    /// </summary>
    public virtual bool AutoCreateUsers(AzureADConfigurationEmbedded config) => true;

    /// <summary>
    /// Whether an existing user is updated from the claims on every sign-in: user name, e-mail, culture if missing, and whatever
    /// <see cref="UpdateUserInternal"/> adds in a derived class. True by default.
    /// The role is NOT updated: <see cref="GetRole"/> and the role mapping only decide the role of a new user, so a role
    /// changed afterwards in the application is kept.
    /// The external id is stored on the first sign-in either way, see <see cref="LinkUser"/>.
    /// </summary>
    public virtual bool AutoUpdateUsers(AzureADConfigurationEmbedded config) => true;

    /// <summary>
    /// Whether a sign-in without a user for its external id is attached to the user whose user name is exactly the sign-in name.
    /// True by default: it is how users created beforehand (invited, imported) are recognised the first time they sign in.
    /// Only a user without external id and without local password can be attached, see <see cref="SetExternalId"/>.
    /// Return false to identify users by external id only.
    /// </summary>
    public virtual bool FindUsersByFullUserName(AzureADConfigurationEmbedded config) => true;

    /// <summary>
    /// The user of the application for a sign-in: the one with the external id, otherwise, if <see cref="FindUsersByFullUserName"/>,
    /// the one whose user name is exactly the sign-in name (created beforehand, not signed in yet).
    /// There is no matching by e-mail or by the part before the '@': whoever controls an external account named like a local
    /// user would become that user.
    /// </summary>
    public virtual UserEntity? FindExistingUser(IAutoCreateUserContext ctx)
    {
        // Without ExternalId (no oid claim) it would match every user without one
        var user = ctx.ExternalId == null ? null : Database.Query<UserEntity>().SingleOrDefault(a => a.ExternalId == ctx.ExternalId);

        if (user != null)
            return user;

        if (!FindUsersByFullUserName((AzureADConfigurationEmbedded)ctx.Config))
            return null;

        return Database.Query<UserEntity>().SingleOrDefault(a => a.UserName == ctx.UserName);
    }

    /// <summary>
    /// Called when a user found by name is already linked to another external account. Throws by default;
    /// override it to allow re-linking (for example after moving to another tenant).
    /// </summary>
    public virtual void OnDifferentExternalId(UserEntity user, IAutoCreateUserContext ctx)
    {
        throw new InvalidOperationException(LoginAuthMessage.TheUser0IsAlreadyLinkedToADifferentExternalAccount.NiceToString(user.UserName));
    }

    /// <summary>
    /// Called when a user found by name has a local password. Throws by default: such a user is a working local account,
    /// not one waiting for its first sign-in, and attaching it would hand it to whoever signs in with that name
    /// (the identity provider may not verify it). Override it to let local users move to the external account.
    /// </summary>
    public virtual void OnUserWithLocalPassword(UserEntity user, IAutoCreateUserContext ctx)
    {
        throw new InvalidOperationException(LoginAuthMessage.TheUser0HasALocalPasswordAndCanNotBeLinkedToAnExternalAccount.NiceToString(user.UserName));
    }

    /// <summary>
    /// Links the user to the external account, and removes the local password unless it is allowed together with an external id.
    /// A user that was found by name can only be linked if it has no external id and no local password.
    /// </summary>
    public virtual void SetExternalId(UserEntity user, IAutoCreateUserContext ctx)
    {
        if (ctx.ExternalId == null)
            return;

        if (user.ExternalId != null)
        {
            if (!string.Equals(user.ExternalId, ctx.ExternalId, StringComparison.OrdinalIgnoreCase))
                OnDifferentExternalId(user, ctx);
        }
        else if (!user.IsNew && user.PasswordHash != null)
        {
            OnUserWithLocalPassword(user, ctx);
        }

        user.ExternalId = ctx.ExternalId;
        if (!UserEntity.AllowPasswordForUserWithExternalId)
        {
            user.PasswordHash = null;
            user.MustChangePassword = false;
        }
    }

    /// <summary>
    /// Stores the external id of a user found by name, also when <see cref="AutoUpdateUsers"/> is false: from then on the user
    /// is found by id, and the link is visible in the user.
    /// </summary>
    public virtual void LinkUser(UserEntity user, IAutoCreateUserContext ctx)
    {
        using (var tr = new Transaction())
        {
            SetExternalId(user, ctx);

            if (user.State == UserState.Dormant)
            {
                user.State = UserState.Active;
                user.DisabledOn = null;
            }

            if (GraphExplorer.IsGraphModified(user))
            {
                using (AuthLogic.Disable())
                using (OperationLogic.AllowSave<UserEntity>())
                {
                    user.Save();
                }
            }

            tr.Commit();
        }
    }

    public virtual UserEntity OnCreateUser(IAutoCreateUserContext ctx)
    {
        using (var tr = new Transaction())
        {
            var user = CreateUserInternal(ctx);
            if (user.IsNew)
            {
                using (ExecutionMode.Global())
                using (OperationLogic.AllowSave<UserEntity>())
                {
                    user.Save();
                }
            }

            return tr.Commit(user); 
        }
    }

    public virtual UserEntity CreateUserInternal(IAutoCreateUserContext ctx)
    {
        var result = new UserEntity
        {
            UserName = ctx.UserName,
            PasswordHash = null,
            Email = ctx.EmailAddress,
            Role = GetRole(ctx, throwIfNull: true)!,
            State = UserState.Active,
        };

        UpdateUserInternal(result, ctx);

        return result;
    }

    public virtual Lite<RoleEntity>? GetRole(IAutoCreateUserContext ctx, bool throwIfNull)
    {
        var config = (AzureADConfigurationEmbedded)ctx.Config;

        if (ctx.ExternalId != null && config != null)
        {
            if (config.RoleMapping.Any())
            {
                var groups = ctx is AzureClaimsAutoCreateUserContext ac && config.UseDelegatedPermission ?
                    AzureADLogic.CurrentADGroupsInternal(ac.AccessToken) :
                    AzureADLogic.CurrentADGroupsInternal(Guid.Parse(ctx.ExternalId));

                var roles = config.RoleMapping.Where(m =>
                {
                    Guid.TryParse(m.ADNameOrGuid, out var guid);
                    var found = groups.Any(g => g.DisplayName == m.ADNameOrGuid || g.Id == guid);

                    return found;
                }).Select(a => a.Role).Distinct().NotNull().ToList();

                if (roles.Any())
                {
                    var result = AuthLogic.GetOrCreateTrivialMergeRole(MergeStrategy.Union, roles);

                    return result;
                }

                if (config.DefaultRole != null)
                    return config.DefaultRole;

                if (throwIfNull)
                    throw new InvalidOperationException("No Default Role set and no matching RoleMapping found for any role: \n" + groups.ToString(a => a.Id + ": " + a.DisplayName, "\n"));
                else
                    return null;
            }
            else
            {
                if (config.DefaultRole != null)
                    return config.DefaultRole;

                if (throwIfNull)
                    throw new InvalidOperationException("No Default Role set");
                else
                    return null;
            }
        }
        else
        {
            if (config?.DefaultRole != null)
                return config.DefaultRole;

            if (throwIfNull)
                throw new InvalidOperationException("No default role set");
            else
                return null;
        }
    }


    public virtual void UpdateUserInternal(UserEntity user, IAutoCreateUserContext ctx)
    {
        if (user.State == UserState.Dormant)
        {
            user.State = UserState.Active;
            user.DisabledOn = null;
        }

        SetExternalId(user, ctx);

        user.UserName = ctx.UserName;

        if (ctx.EmailAddress.HasText())
            user.Email = ctx.EmailAddress;

        if (user.CultureInfo == null && SignumCurrentContextFilter.CurrentContext is { } cc)
            user.CultureInfo = CultureServer.InferUserCulture(cc.HttpContext);
    }

    public virtual void UpdateUser(UserEntity user, IAutoCreateUserContext ctx)
    {
        using (var tr = new Transaction())
        {
            UpdateUserInternal(user, ctx);

            if (GraphExplorer.IsGraphModified(user))
            {
                using (AuthLogic.Disable())
                using (OperationLogic.AllowSave<UserEntity>())
                {
                    user.Save();
                }
            }

            tr.Commit();
        }

    }

    public Task<List<ExternalUser>> FindUser(string subString, int count, CancellationToken token)
    {
        return AzureADLogic.FindActiveDirectoryUsers(subString, count, token);
    }

    public UserEntity CreateFromExternalUser(ExternalUser user)
    {
        return AzureADLogic.CreateUserFromAD(user);
    }
}

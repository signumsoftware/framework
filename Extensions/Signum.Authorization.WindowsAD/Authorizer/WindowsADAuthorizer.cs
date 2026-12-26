using Signum.API.Filters;
using Signum.Authorization.BaseAD;
using System.DirectoryServices.AccountManagement;

#pragma warning disable CA1416 // Validate platform compatibility
namespace Signum.Authorization.WindowsAD.Authorizer;

public class WindowsADAuthorizer : ICustomAuthorizer, IDirectoryInviter
{
    public Func<WindowsADConfigurationEmbedded?> GetConfig;

    public WindowsADAuthorizer(Func<WindowsADConfigurationEmbedded?> getConfig)
    {
        GetConfig = getConfig;
    }

    public virtual UserEntity Login(string userName, string password, out string authenticationType)
    {

        if (AuthLogic.TryRetrieveUser(userName, password) != null)
            return AuthLogic.Login(userName, password, out authenticationType); //Database is faster than Active Directory

        UserEntity? user = LoginWithWindowsADRegistry(userName, password);
        if (user != null)
        {
            authenticationType = "adRegistry";
            return user;
        }

        return AuthLogic.Login(userName, password, out authenticationType);
    }

    public virtual UserEntity? LoginWithWindowsADRegistry(string userName, string password)
    {
        using (AuthLogic.Disable())
        {
            var config = GetConfig();


            if (config != null && config.LoginWithActiveDirectoryRegistry)
            {
                try
                {
                    using (PrincipalContext pc = new PrincipalContext(ContextType.Domain, config.DomainName, userName, password))
                    {
                        if (pc.ValidateCredentials(userName, password, ContextOptions.Negotiate))
                        {
                            var localName = userName.TryBeforeLast('@') ?? userName.TryAfter('\\') ?? userName;

                            var dsacuCtx = new DirectoryServiceAutoCreateUserContext(config, pc, localName, identityValue: userName);
                            
                            var sid = dsacuCtx.GetUserPrincipal().Sid;

                            UserEntity? user = FindExistingUser(config, sid.ToString(), localName);

                            if (user != null)
                            {
                                if (user.State == UserState.Deactivated)
                                    throw new InvalidOperationException(LoginAuthMessage.User0IsDeactivated.NiceToString(user));

                                if (AutoUpdateUsers(config))
                                    UpdateUser(user, dsacuCtx);
                                else
                                    LinkUser(user, sid.ToString());

                                AuthLogic.OnUserLogingIn(user, nameof(LoginWithWindowsADRegistry));
                                return user;
                            }
                            else
                            {
                                if (!AutoCreateUsers(config))
                                    throw new InvalidOperationException(ActiveDirectoryAuthorizerMessage.ActiveDirectoryUser0IsNotAssociatedWithAUserInThisApplication.NiceToString(localName));

                                user = OnCreateUser(dsacuCtx);

                                if (user.State == UserState.Deactivated)
                                    throw new InvalidOperationException(LoginAuthMessage.User0IsDeactivated.NiceToString(user));

                                AuthLogic.OnUserLogingIn(user, nameof(LoginWithWindowsADRegistry));
                                return user;
                            }
                        }
                    }
                }
                catch (PrincipalServerDownException)
                {
                    // Do nothing for this kind of Active Directory exception
                }
            }

            return null;
        }
    }

    /// <summary>
    /// Whether somebody who signs in and has no user in the application gets one. True by default: override it to
    /// only let in users created beforehand.
    /// </summary>
    public virtual bool AutoCreateUsers(WindowsADConfigurationEmbedded config) => true;

    /// <summary>
    /// Whether an existing user is updated from the directory on every sign-in: user name, e-mail, culture if missing, and whatever
    /// <see cref="UpdateUserInternal"/> adds in a derived class. True by default.
    /// The role is NOT updated: <see cref="GetRole"/> and the role mapping only decide the role of a new user, so a role
    /// changed afterwards in the application is kept.
    /// The external id (SID) is stored on the first sign-in either way, see <see cref="LinkUser"/>.
    /// </summary>
    public virtual bool AutoUpdateUsers(WindowsADConfigurationEmbedded config) => true;

    /// <summary>
    /// Whether a sign-in without a user for its SID is attached to the user whose user name is exactly the account name
    /// (without domain), that is how the users of this module are named. True by default: it is how users created beforehand
    /// are recognised the first time they sign in. Only a user without external id and without local password can be attached,
    /// see <see cref="SetExternalId"/>. Return false to identify users by SID only.
    /// </summary>
    public virtual bool FindUsersByFullUserName(WindowsADConfigurationEmbedded config) => true;

    /// <summary>
    /// The user of the application for a sign-in: the one with the SID, otherwise, if <see cref="FindUsersByFullUserName"/>,
    /// the one whose user name is exactly <paramref name="userName"/>. There is no matching by e-mail.
    /// </summary>
    public virtual UserEntity? FindExistingUser(WindowsADConfigurationEmbedded config, string externalId, string userName)
    {
        var user = Database.Query<UserEntity>().SingleOrDefaultEx(a => a.ExternalId == externalId);

        if (user != null)
            return user;

        if (!FindUsersByFullUserName(config))
            return null;

        return Database.Query<UserEntity>().SingleOrDefault(a => a.UserName == userName);
    }

    /// <summary>
    /// Called when a user found by name is already linked to another directory account. Throws by default;
    /// override it to allow re-linking (for example after moving to another domain).
    /// </summary>
    public virtual void OnDifferentExternalId(UserEntity user, string externalId)
    {
        throw new InvalidOperationException(LoginAuthMessage.TheUser0IsAlreadyLinkedToADifferentExternalAccount.NiceToString(user.UserName));
    }

    /// <summary>
    /// Called when a user found by name has a local password. Throws by default: such a user is a working local account,
    /// not one waiting for its first sign-in, and attaching it would hand it to the directory account with the same name.
    /// Override it to let local users move to their directory account.
    /// </summary>
    public virtual void OnUserWithLocalPassword(UserEntity user, string externalId)
    {
        throw new InvalidOperationException(LoginAuthMessage.TheUser0HasALocalPasswordAndCanNotBeLinkedToAnExternalAccount.NiceToString(user.UserName));
    }

    /// <summary>
    /// Links the user to the directory account, and removes the local password unless it is allowed together with an external id.
    /// A user that was found by name can only be linked if it has no external id and no local password.
    /// </summary>
    public virtual void SetExternalId(UserEntity user, string? externalId)
    {
        if (externalId == null)
            return;

        if (user.ExternalId != null)
        {
            if (!string.Equals(user.ExternalId, externalId, StringComparison.OrdinalIgnoreCase))
                OnDifferentExternalId(user, externalId);
        }
        else if (!user.IsNew && user.PasswordHash != null)
        {
            OnUserWithLocalPassword(user, externalId);
        }

        user.ExternalId = externalId;
        if (!UserEntity.AllowPasswordForUserWithExternalId)
        {
            user.PasswordHash = null;
            user.MustChangePassword = false;
        }
    }

    /// <summary>
    /// Stores the SID of a user found by name, also when <see cref="AutoUpdateUsers"/> is false: from then on the user
    /// is found by SID, and the link is visible in the user.
    /// </summary>
    public virtual void LinkUser(UserEntity user, string externalId)
    {
        using (var tr = new Transaction())
        {
            SetExternalId(user, externalId);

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
        var config = GetConfig();
        if (ctx is DirectoryServiceAutoCreateUserContext ds)
        {
            var groups = ds.GetUserPrincipal().GetGroups(ds.PrincipalContext).ToList();
            var roles = config!.RoleMapping.Where(m =>
            {
                Guid.TryParse(m.ADNameOrGuid, out var guid);
                var found = groups.Any(g => g.Name == m.ADNameOrGuid || g.Guid == guid);

                return found;
            }).Select(a => a.Role).Distinct().NotNull().ToList();

            if (roles.Any())
            {
                var result = AuthLogic.GetOrCreateTrivialMergeRole(MergeStrategy.Union, roles);

                return result;
            }
            else
            {
                if (config.DefaultRole != null)
                    return config.DefaultRole;

                if (throwIfNull)
                    throw new InvalidOperationException("No Default Role set and no matching RoleMapping found for any role: \n" + groups.ToString(a => a.Name, "\n"));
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

        SetExternalId(user, ctx.ExternalId);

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
        return WindowsADLogic.SearchUser(subString, count);
    }

    public UserEntity CreateFromExternalUser(ExternalUser user)
    {
        return WindowsADLogic.CreateUserFromAD(user);
    }
}

using Signum.Authorization.LoginAttempt;
using System.Security.Cryptography;
using Signum.Mailing;
using Signum.Mailing.Templates;

namespace Signum.Authorization.ResetPassword;

public static class ResetPasswordRequestLogic
{
    /// <summary>Reset password requests from the same address, whatever the e-mail. Requires LoginAttemptLogic. Null to disable.</summary>
    public static LoginDelayRule? AddressDelay = new LoginDelayRule
    {
        FreeAttempts = 5,
        BaseDelay = TimeSpan.FromSeconds(30),
        MaxDelay = TimeSpan.FromMinutes(15),
    };

    /// <summary>E-mails sent for the same e-mail address, whatever the caller. Further requests are ignored silently. Requires LoginAttemptLogic. Null to disable.</summary>
    public static LoginDelayRule? EmailDelay = new LoginDelayRule
    {
        FreeAttempts = 2,
        BaseDelay = TimeSpan.FromMinutes(1),
        MaxDelay = TimeSpan.FromMinutes(30),
    };

    const string CodeChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>A user connected to an external provider can not set a local password, so no reset code is sent.</summary>
    public static Func<UserEntity, bool> CanHaveLocalPassword = u => u.ExternalId == null || UserEntity.AllowPasswordForUserWithExternalId;

    /// <summary>
    /// Lets users with a local password recover it by e-mail. Do not start it by default.
    /// </summary>
    /// <param name="confirmation">
    /// Pass <c>true</c> only after checking all of the following. The parameter has no default on purpose.
    /// <list type="bullet">
    /// <item>The application has users with a local password who need to recover it. If everybody signs in through
    /// Azure AD / External ID, remove the module instead: this call, the project reference and the tsconfig reference.</item>
    /// <item>It exposes three anonymous endpoints: <c>api/auth/forgotPasswordEmail</c>, <c>api/auth/resetPassword</c> and
    /// <c>api/auth/requestNewLink</c>. They work even if the client pages are not registered.</item>
    /// <item>The client registers the pages with <c>ResetPasswordClient.startPublic({ routes })</c>, otherwise the mailed link leads nowhere.</item>
    /// <item>No role other than administrators can read <c>EmailMessageEntity</c> or <see cref="ResetPasswordRequestEntity"/> from the UI:
    /// both contain the reset code, and whoever reads it can take over the account.</item>
    /// <item><c>LoginAttemptLogic</c> is started, so requests are recorded and delayed.</item>
    /// <item>The system user and other service accounts have no e-mail address.</item>
    /// </list>
    /// </param>
    public static void Start(SchemaBuilder sb, bool confirmation)
    {
        if (!confirmation)
            throw new InvalidOperationException($"{nameof(ResetPasswordRequestLogic)}.{nameof(Start)} requires {nameof(confirmation)}: true. Read the documentation of the parameter, or remove the module.");

        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        sb.Include<ResetPasswordRequestEntity>()
            .WithQuery(() => e => new
            {
                Entity = e,
                e.Id,
                e.RequestDate,
                e.Code,
                e.User,
                e.User.Email
            });

        AuthLogic.OnDeactivateUser = u =>
        {
            var config = EmailLogic.Configuration;
            var request = ResetPasswordRequestLogic.ResetPasswordRequest(u);
            var url = $"{config.UrlLeft}/auth/resetPassword?code={request.Code}";

            var mail = new UserLockedMail(u, url);
            mail.SendMailAsync();
        };

        EmailLogic.AssertStarted(sb);

        EmailModelLogic.RegisterEmailModel<ResetPasswordRequestEmail>(() => new EmailTemplateEntity
        {
            Messages = CultureInfoLogic.ForEachCulture(culture => new EmailTemplateMessageEmbedded(culture)
            {
                Text =
                    "<p>{0}</p>".FormatWith(ResetPasswordMessage.YouRecentlyRequestedANewPassword.NiceToString()) +
                    "<p>{0} @[User.UserName]</p>".FormatWith(ResetPasswordMessage.YourUsernameIs.NiceToString()) +
                    "<p>{0}</p>".FormatWith(ResetPasswordMessage.YouCanResetYourPasswordByFollowingTheLinkBelow
                        .NiceToString()) +
                    "<p><a href=\"@[m:Url]\">@[m:Url]</a></p>",
                Subject = ResetPasswordMessage.ResetPasswordRequestSubject.NiceToString()
            }).ToMList()
        });

        EmailModelLogic.RegisterEmailModel<UserLockedMail>(() => new EmailTemplateEntity
        {
            Messages = CultureInfoLogic.ForEachCulture(culture => new EmailTemplateMessageEmbedded(culture)
            {
                Text =
                    "<p>{0}</p>".FormatWith(ResetPasswordMessage.YourAccountHasBeenLockedDueToSeveralFailedLogins.NiceToString()) +
                    "<p>{0}</p>".FormatWith(ResetPasswordMessage.YouCanResetYourPasswordByFollowingTheLinkBelow.NiceToString()) +
                    "<p><a href=\"@[m:Url]\">@[m:Url]</a></p>",
                Subject = ResetPasswordMessage.YourAccountHasBeenLocked.NiceToString()
            }).ToMList()
        });

        new Graph<ResetPasswordRequestEntity>.Execute(ResetPasswordRequestOperation.Execute)
        {
            CanBeNew = false,
            CanBeModified = false,
            CanExecute = (e) => e.Validate(),
            Execute = (e, args) =>
            {
                string password = args.GetArg<string>();
                e.Used = true;
                var user = e.User;

                var error = UserEntity.OnValidatePassword(password, user);
                if (error != null)
                    throw new ResetPasswordException(error);

                if (user.State == UserState.Deactivated)
                {
                    user.Execute(UserOperation.Reactivate);
                }

                user.PasswordHash = PasswordEncoding.HashPassword(user.UserName, password);
                user.LoginFailedCounter = 0;
                using (AuthLogic.Disable())
                {
                    user.Execute(UserOperation.Save);
                }
            }
        }.Register();
    }

    public static ResetPasswordRequestEntity? ResetPasswordRequestExecute(string code, string password, out string? passwordError)
    {
        passwordError = null;

        using (AuthLogic.Disable())
        {
            var rpr = Database.Query<ResetPasswordRequestEntity>()
                 .Where(r => r.Code == code)
                 .SingleOrDefaultEx();

            if (rpr == null)
                throw new ResetPasswordException(ResetPasswordMessage.TheCodeOfYourLinkIsIncorrect.NiceToString());

            var error = rpr.Validate();

            if (error.HasText())
                throw new ResetPasswordException(error);

            passwordError = UserEntity.OnValidatePassword(password, rpr.User);

            if (passwordError != null)
                return null;

			RemoveOtherRequests(rpr);
            
			using (UserHolder.UserSession(rpr.User))
            {
                rpr.Execute(ResetPasswordRequestOperation.Execute, password);
            }
            return rpr;
        }
    }

    static TimeSpan? GetAddressRetryAfter(string? userHostAddress)
    {
        var failures = LoginAttemptLogic.GetAddressFailuresRetryAfter(userHostAddress);

        if (AddressDelay == null || !LoginAttemptLogic.IsClientAddress(userHostAddress))
            return failures;

        var requests = LoginAttemptLogic.GetRetryAfter(Database.Query<LoginAttemptEntity>()
            .Where(a => a.Type == LoginAttemptType.ResetPasswordRequest && a.UserHostAddress == userHostAddress && a.Result != LoginAttemptResult.Delayed), AddressDelay);

        return LoginAttemptLogic.Longest(failures, requests);
    }

    static TimeSpan? GetEmailRetryAfter(string email)
    {
        if (EmailDelay == null)
            return null;

        var normalized = LoginAttemptLogic.NormalizeUserName(email);

        return LoginAttemptLogic.GetRetryAfter(Database.Query<LoginAttemptEntity>()
            .Where(a => a.Type == LoginAttemptType.ResetPasswordRequest && a.UserName == normalized && a.Result == LoginAttemptResult.Success), EmailDelay);
    }

    static void Record(string email, UserEntity? user, LoginAttemptResult result, string? userHostAddress, string? userAgent)
    {
        if (LoginAttemptLogic.IsStarted)
            LoginAttemptLogic.Record(LoginAttemptType.ResetPasswordRequest, email, user?.ToLite(), result, userHostAddress, userAgent);
    }

    public static void RequestNewLink(string code, string? userHostAddress = null, string? userAgent = null)
    {
        using (AuthLogic.Disable())
        {
            var rpr = Database.Query<ResetPasswordRequestEntity>()
                 .Where(r => r.Code == code)
                 .SingleOrDefaultEx();

            if (rpr == null)
                throw new ResetPasswordException(ResetPasswordMessage.TheCodeOfYourLinkIsIncorrect.NiceToString());

            SendResetPasswordRequestEmail(rpr.User.Email!, userHostAddress, userAgent);
        }
    }

    public static void SendResetPasswordRequestEmail(string email, string? userHostAddress = null, string? userAgent = null)
    {
        try
        {
            if (LoginAttemptLogic.IsStarted)
            {
                var retryAfter = GetAddressRetryAfter(userHostAddress);
                if (retryAfter != null)
                {
                    LoginAttemptLogic.RecordDelayed(LoginAttemptType.ResetPasswordRequest, email, userHostAddress, userAgent);
                    throw new ApplicationException(LoginAttemptLogic.TooManyAttemptsMessage(retryAfter.Value));
                }
            }

            List<UserEntity> users;
            try
            {
                using (AuthLogic.Disable())
                {
                    users = Database
                        .Query<UserEntity>()
                        .Where(u => u.Email == email && u.State != UserState.Deactivated)
                        .ToList();

                    if (users.IsEmpty())
                    {
                        Record(email, null, LoginAttemptResult.UnknownUser, userHostAddress, userAgent);
                        throw new ApplicationException(ResetPasswordMessage.EmailNotFound.NiceToString());
                    }
                }
            }
            catch (Exception ex)
            {
                ex.LogException();
                throw;
            }

            foreach (var user in users.Where(u => !CanHaveLocalPassword(u)))
                Record(email, user, LoginAttemptResult.NoLocalPassword, userHostAddress, userAgent);

            users = users.Where(u => CanHaveLocalPassword(u)).ToList();
            if (users.IsEmpty())
                return;

            if (LoginAttemptLogic.IsStarted && GetEmailRetryAfter(email) != null)
            {
                LoginAttemptLogic.RecordDelayed(LoginAttemptType.ResetPasswordRequest, email, userHostAddress, userAgent);
                return;
            }

            try
            {
                foreach (var user in users)
                {
                    var request = ResetPasswordRequest(user);

                    string url = EmailLogic.Configuration.UrlLeft + @"/auth/ResetPassword?code={0}".FormatWith(request.Code);

                    using (AuthLogic.Disable())
                        new ResetPasswordRequestEmail(request, url).SendMail();

                    Record(email, user, LoginAttemptResult.Success, userHostAddress, userAgent);
                }
            }
            catch (Exception ex)
            {
                ex.LogException();
                Record(email, null, LoginAttemptResult.Error, userHostAddress, userAgent);
                throw new ApplicationException(LoginAuthMessage.AnErrorOccurredRequestNotProcessed.NiceToString());
            }
        }
        catch
        {
            if (!AuthServer.AvoidExplicitErrorMessages)
                throw;
        }
    }

    public static ResetPasswordRequestEntity ResetPasswordRequest(UserEntity user, int maxValidCodes = 5)
    {
        using (OperationLogic.AllowSave<UserEntity>())
        using (AuthLogic.Disable())
        {

            CancelExcess(user, maxValidCodes-1);

            var rpr = new ResetPasswordRequestEntity
            {
                Code = RandomNumberGenerator.GetString(CodeChars, 32),
                User = user,
                RequestDate = Clock.Now,
            }.Save();


            //RemoveOtherRequests(rpr);
            return rpr; ;
        }
    }



    private static void RemoveOtherRequests(ResetPasswordRequestEntity rpr)
    {
        Database.Query<ResetPasswordRequestEntity>()
            .Where(r => r.User.Is(rpr.User) && r.IsValid && !r.Is(rpr))
            .UnsafeUpdate()
            .Set(e => e.Used, e => true)
            .Execute();
    }

    private static void CancelExcess(UserEntity user, int maxValidCodes)
    {
        var valid = Database.Query<ResetPasswordRequestEntity>()
             .Where(r => r.User.Is(user) && r.IsValid)
             .OrderByDescending(r => r.RequestDate)
             .Select(r => r.ToLite()).Take(maxValidCodes).ToList();



        Database.Query<ResetPasswordRequestEntity>()
      .Where(r => r.User.Is(user) && r.IsValid && !valid.Any(c => c.Is(r)))
      .UnsafeUpdate()
      .Set(e => e.Used, e => true)
      .Execute();
    }

    private static void CancelResetPasswordRequests(UserEntity user)
    {
        Database.Query<ResetPasswordRequestEntity>()
            .Where(r => r.User.Is(user) && r.IsValid)
            .UnsafeUpdate()
            .Set(e => e.Used, e => true)
            .Execute();
    }
}

public class ResetPasswordRequestEmail : EmailModel<ResetPasswordRequestEntity>
{
    public string Url;

    public ResetPasswordRequestEmail(ResetPasswordRequestEntity entity) : this(entity, "http://wwww.tesurl.com") { }

    public ResetPasswordRequestEmail(ResetPasswordRequestEntity entity, string url) : base(entity)
    {
        this.Url = url;
    }

    public override List<EmailOwnerRecipientData> GetRecipients()
    {
        return SendTo(Entity.User.EmailOwnerData);
    }
}

public class UserLockedMail : EmailModel<UserEntity>
{
    public string Url;

    public UserLockedMail(UserEntity entity) : this(entity, "http://testurl.com") { }

    public UserLockedMail(UserEntity entity, string url) : base(entity)
    {
        this.Url = url;
    }

    public override List<EmailOwnerRecipientData> GetRecipients()
    {
        return SendTo(Entity.EmailOwnerData);
    }
}

using System.Net;

namespace Signum.Authorization.LoginAttempt;

public class LoginDelayRule
{
    /// <summary>Attempts allowed inside the window without delay. The next one has to wait.</summary>
    public int FreeAttempts;
    /// <summary>Delay once <see cref="FreeAttempts"/> are used up. Doubles with every further attempt.</summary>
    public TimeSpan BaseDelay;
    public TimeSpan MaxDelay;

    /// <param name="attempts">Attempts already made inside the window.</param>
    public TimeSpan GetDelay(int attempts)
    {
        var extra = attempts - FreeAttempts;
        if (extra < 0)
            return TimeSpan.Zero;

        var seconds = BaseDelay.TotalSeconds * Math.Pow(2, Math.Min(extra, 30));

        return TimeSpan.FromSeconds(Math.Min(seconds, MaxDelay.TotalSeconds));
    }
}

public static class LoginAttemptLogic
{
    public static bool IsStarted { get; private set; }

    /// <summary>Only attempts newer than this are considered to calculate the delay.</summary>
    public static TimeSpan Window = TimeSpan.FromHours(1);

    /// <summary>Consecutive failed logins for the same user name from the same address. Null to disable.</summary>
    public static LoginDelayRule? UserAndAddressDelay = new LoginDelayRule
    {
        FreeAttempts = 3,
        BaseDelay = TimeSpan.FromSeconds(30),
        MaxDelay = TimeSpan.FromMinutes(15),
    };

    /// <summary>Failures of any type from the same address, whatever the user name. Null to disable.</summary>
    public static LoginDelayRule? AddressDelay = new LoginDelayRule
    {
        FreeAttempts = 10,
        BaseDelay = TimeSpan.FromSeconds(30),
        MaxDelay = TimeSpan.FromMinutes(15),
    };

    /// <summary>At most one <see cref="LoginAttemptResult.Delayed"/> attempt is recorded per address and type in this period.</summary>
    public static TimeSpan DelayedRecordInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Loopback, link-local or missing addresses identify a reverse proxy, not the caller, so no delay is applied to them.
    /// Configure forwarded headers in the application to get the real client address behind a proxy.
    /// </summary>
    public static Func<string?, bool> IsClientAddress = address =>
    {
        if (address == null || !IPAddress.TryParse(address, out var ip))
            return false;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        if (IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal)
            return false;

        var bytes = ip.GetAddressBytes();

        return !(bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254);
    };

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        AuthLogic.AssertStarted(sb);

        sb.Include<LoginAttemptEntity>()
            .WithIndex(a => new { a.UserHostAddress, a.Date })
            .WithIndex(a => new { a.UserName, a.Date })
            .WithQuery(() => a => new
            {
                Entity = a,
                a.Id,
                a.Date,
                a.Type,
                a.UserName,
                a.User,
                a.Result,
                a.UserHostAddress,
                a.UserAgent,
            });

        ExceptionLogic.DeleteLogs += ExceptionLogic_DeleteLogs;

        IsStarted = true;
    }

    public static void ExceptionLogic_DeleteLogs(DeleteLogParametersEmbedded parameters, StringBuilder sb, CancellationToken token)
    {
        var dateLimit = parameters.GetDateLimitDelete(typeof(LoginAttemptEntity).ToTypeEntity());
        if (dateLimit != null)
            Database.Query<LoginAttemptEntity>().Where(a => a.Date < dateLimit.Value).UnsafeDeleteChunksLog(parameters, sb, token);
    }

    public static string? NormalizeUserName(string? userName) => userName?.Trim().ToLowerInvariant().TryStart(100).DefaultToNull();

    public static string TooManyAttemptsMessage(TimeSpan retryAfter) =>
        LoginAuthMessage.TooManyAttemptsTryAgainIn0Seconds.NiceToString((int)Math.Ceiling(retryAfter.TotalSeconds));

    public static TimeSpan? Longest(TimeSpan? a, TimeSpan? b) =>
        a == null ? b :
        b == null ? a :
        a.Value > b.Value ? a : b;

    /// <summary>Time the caller has to wait before trying to login again, or null. Does not write anything.</summary>
    public static TimeSpan? GetLoginRetryAfter(string userName, string? userHostAddress)
    {
        if (!IsClientAddress(userHostAddress))
            return null;

        var normalized = NormalizeUserName(userName);

        var result = GetAddressFailuresRetryAfter(userHostAddress);

        if (UserAndAddressDelay != null)
        {
            using (AuthLogic.Disable())
            {
                var now = Clock.Now;
                var from = now - Window;

                var recent = Database.Query<LoginAttemptEntity>()
                    .Where(a => a.Type == LoginAttemptType.Login && a.UserHostAddress == userHostAddress && a.UserName == normalized && a.Date > from)
                    .Where(a => a.Result != LoginAttemptResult.Delayed && a.Result != LoginAttemptResult.Error)
                    .OrderByDescending(a => a.Date)
                    .Select(a => new { a.Date, a.IsFailure })
                    .Take(UserAndAddressDelay.FreeAttempts + 32)
                    .ToList();

                var failures = recent.TakeWhile(a => a.IsFailure).ToList();

                if (failures.Any())
                {
                    var until = failures.First().Date + UserAndAddressDelay.GetDelay(failures.Count);
                    if (until > now)
                        result = Longest(result, until - now);
                }
            }
        }

        return result;
    }

    /// <summary>Delay because of failures of any type (login or reset password) from the address. A success does not reset it.</summary>
    public static TimeSpan? GetAddressFailuresRetryAfter(string? userHostAddress)
    {
        if (AddressDelay == null || !IsClientAddress(userHostAddress))
            return null;

        return GetRetryAfter(Database.Query<LoginAttemptEntity>().Where(a => a.UserHostAddress == userHostAddress && a.IsFailure), AddressDelay);
    }

    /// <summary>Counts the attempts inside the window and applies the rule starting from the last one.</summary>
    public static TimeSpan? GetRetryAfter(IQueryable<LoginAttemptEntity> attempts, LoginDelayRule rule)
    {
        using (AuthLogic.Disable())
        {
            var now = Clock.Now;
            var from = now - Window;

            var recent = attempts.Where(a => a.Date > from);

            var count = recent.Count();
            if (count < rule.FreeAttempts)
                return null;

            var until = recent.Max(a => a.Date) + rule.GetDelay(count);

            return until > now ? until - now : null;
        }
    }

    public static void Record(LoginAttemptType type, string? userName, Lite<UserEntity>? user, LoginAttemptResult result, string? userHostAddress, string? userAgent)
    {
        using (AuthLogic.Disable())
        using (var tr = Transaction.ForceNew())
        {
            new LoginAttemptEntity
            {
                Date = Clock.Now,
                Type = type,
                UserName = NormalizeUserName(userName),
                User = user,
                Result = result,
                UserHostAddress = userHostAddress?.TryStart(100),
                UserAgent = userAgent?.TryStart(300),
            }.Save();

            tr.Commit();
        }
    }

    /// <summary>Records a delayed attempt, at most one per address (or user name if there is no address) and type every <see cref="DelayedRecordInterval"/>.</summary>
    public static void RecordDelayed(LoginAttemptType type, string? userName, string? userHostAddress, string? userAgent)
    {
        var normalized = NormalizeUserName(userName);
        var from = Clock.Now - DelayedRecordInterval;

        using (AuthLogic.Disable())
        {
            var delayed = Database.Query<LoginAttemptEntity>().Where(a => a.Type == type && a.Result == LoginAttemptResult.Delayed && a.Date > from);

            var alreadyRecorded = userHostAddress != null ?
                delayed.Any(a => a.UserHostAddress == userHostAddress) :
                delayed.Any(a => a.UserName == normalized);

            if (alreadyRecorded)
                return;
        }

        Record(type, userName, null, LoginAttemptResult.Delayed, userHostAddress, userAgent);
    }

    public static LoginAttemptResult GetLoginResult(Exception e) => e switch
    {
        IncorrectUsernameException => LoginAttemptResult.UnknownUser,
        NoLocalPasswordException => LoginAttemptResult.NoLocalPassword,
        IncorrectPasswordException => LoginAttemptResult.WrongPassword,
        UserLockedException => LoginAttemptResult.UserLocked,
        _ => LoginAttemptResult.Error,
    };
}

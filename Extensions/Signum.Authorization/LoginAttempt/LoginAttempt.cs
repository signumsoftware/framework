namespace Signum.Authorization.LoginAttempt;

[EntityKind(EntityKind.System, EntityData.Transactional)]
public class LoginAttemptEntity : Entity
{
    public DateTime Date { get; set; }

    public LoginAttemptType Type { get; set; }

    /// <summary>User name typed in the login, or e-mail typed in the reset password request.</summary>
    [StringLengthValidator(Max = 100)]
    public string? UserName { get; set; }

    public Lite<UserEntity>? User { get; set; }

    public LoginAttemptResult Result { get; set; }

    [StringLengthValidator(Max = 100)]
    public string? UserHostAddress { get; set; }

    [StringLengthValidator(Max = 300)]
    public string? UserAgent { get; set; }

    [AutoExpressionField]
    public bool IsFailure => As.Expression(() =>
        Result == LoginAttemptResult.UnknownUser ||
        Result == LoginAttemptResult.NoLocalPassword ||
        Result == LoginAttemptResult.WrongPassword ||
        Result == LoginAttemptResult.UserLocked ||
        Result == LoginAttemptResult.InvalidCode);

    public override string ToString()
    {
        return "{0} {1} {2} ({3})".FormatWith(Type, UserName, Result, Date);
    }
}

public enum LoginAttemptType
{
    Login,
    ResetPasswordRequest,
    ResetPasswordExecute,
    PasskeyLogin,
}

public enum LoginAttemptResult
{
    Success,
    UnknownUser,
    NoLocalPassword,
    WrongPassword,
    UserLocked,
    InvalidCode,
    /// <summary>Rejected without being processed because of too many previous attempts. Does not count for the delay.</summary>
    Delayed,
    Error,
}

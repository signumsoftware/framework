namespace Signum.Authorization.AuthToken;

public class AuthTokenConfigurationEmbedded : EmbeddedEntity
{
    [Unit("mins")]
    public int RefreshTokenEvery { get; set; } = 30;

    [DateInPastValidator]
    public DateTime? RefreshAnyTokenPreviousTo { get; set; }

    /// <summary>Hours after the login after which a token cannot be used or refreshed anymore: the user has to log in again. Null: no limit.</summary>
    [Unit("hours"), NumberIsValidator(ComparisonType.GreaterThan, 0)]
    public int? MaxSessionDuration { get; set; }

    /// <summary>Hours without any request after which a token cannot be used anymore (a token is refreshed at most every <see cref="RefreshTokenEvery"/>). Null: no limit.</summary>
    [Unit("hours"), NumberIsValidator(ComparisonType.GreaterThan, 0)]
    public int? MaxIdleTime { get; set; }

    protected override string? PropertyValidation(PropertyInfo pi)
    {
        if (pi.Name == nameof(MaxIdleTime) && MaxIdleTime * 60 <= RefreshTokenEvery)
            return ValidationMessage._0ShouldBeGreaterThan1.NiceToString(pi.NiceName(), NicePropertyName(() => RefreshTokenEvery));

        return base.PropertyValidation(pi);
    }
}

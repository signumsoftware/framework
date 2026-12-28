using System.ComponentModel;

namespace Signum.Security;

/// <summary>
/// A secret (client secret, password, API key) of an entity, or a reference to where it is kept.
/// The property that holds it has to declare a <see cref="SecretScopeAttribute"/>, and the value is only
/// obtained with <see cref="SecretLogic.Resolve"/>.
/// </summary>
public class SecretEmbedded : EmbeddedEntity
{
    public SecretSource Source { get; set; } = SecretSource.ConfigurationKey;

    /// <summary>
    /// <see cref="SecretSource.ConfigurationKey"/> or <see cref="SecretSource.VaultKey"/>: an optional instance name,
    /// appended to the scope of the property. Not a secret.
    /// </summary>
    [StringLengthValidator(Max = 100)]
    public string? Key { get; set; }

    /// <summary>
    /// <see cref="SecretSource.UnsafePlainText"/>: the secret itself, stored in the database.
    /// Write-only in the API (see SignumServer), not available in queries and not dumped.
    /// </summary>
    [StringLengthValidator(Max = 300), AvoidDump, QueryableProperty(false)]
    public string? UnsafeValue { get; set; }

    public bool IsSet() => Source != SecretSource.UnsafePlainText || UnsafeValue.HasText();

    protected internal override string? PropertyValidation(PropertyInfo pi)
    {
        if (pi.Name == nameof(Key) && Key.HasText() && !SecretLogic.IsValidName(Key))
            return SecretMessage._0CanOnlyContainLettersDigitsUnderscoreAndHyphen.NiceToString(pi.NiceName());

        return base.PropertyValidation(pi);
    }

    /// <summary>Only the field of the current <see cref="Source"/> is kept.</summary>
    protected internal override void PreSaving(PreSavingContext ctx)
    {
        if (Source == SecretSource.UnsafePlainText)
            Key = null;
        else
            UnsafeValue = null;

        base.PreSaving(ctx);
    }

    public SecretEmbedded Clone() => new SecretEmbedded
    {
        Source = Source,
        Key = Key,
        UnsafeValue = UnsafeValue,
    };

    public override string ToString() => Source == SecretSource.UnsafePlainText ? "*****" : $"{Source.NiceToString()} {Key}".Trim();
}

public enum SecretSource
{
    /// <summary>The secret is stored in the database (<see cref="SecretEmbedded.UnsafeValue"/>). Kept for existing data and local development.</summary>
    [Description("Plain text (unsafe)")]
    UnsafePlainText = 0,

    /// <summary>Read from IConfiguration: Secrets:{Scope} or Secrets:{Scope}:{Name}.</summary>
    [Description("Configuration")]
    ConfigurationKey = 1,

    /// <summary>Read from a vault through <see cref="SecretLogic.VaultResolver"/>: {Scope} or {Scope}-{Name}.</summary>
    [Description("Vault")]
    VaultKey = 2,
}

/// <summary>
/// Fixes in code where the secret of a <see cref="SecretEmbedded"/> property can come from. The scope is not stored
/// and can not be edited: a reference can only reach secrets of its own scope.
/// </summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = false)]
public sealed class SecretScopeAttribute : Attribute
{
    public string Scope { get; }

    public SecretScopeAttribute(string scope)
    {
        if (!SecretLogic.IsValidName(scope))
            throw new ArgumentException($"'{scope}' is not a valid secret scope: only letters, digits, '_' and '-'.", nameof(scope));

        Scope = scope;
    }
}

public enum SecretMessage
{
    [Description("{0} can only contain letters, digits, '_' and '-'")]
    _0CanOnlyContainLettersDigitsUnderscoreAndHyphen,

    [Description("Read from configuration key {0} (environment variable {1})")]
    ReadFromConfigurationKey0EnvironmentVariable1,

    [Description("Read from vault secret {0}")]
    ReadFromVaultSecret0,

    [Description("Writing secrets in plain text is not allowed. Use configuration or a vault")]
    WritingSecretsInPlainTextIsNotAllowed,

    [Description("Stored in plain text in the database. Leave empty to keep the current value")]
    StoredInPlainTextInTheDatabaseLeaveEmptyToKeepTheCurrentValue,

    [Description("Stored in plain text in the database. Choose configuration or a vault to replace it")]
    StoredInPlainTextInTheDatabaseChooseConfigurationOrAVaultToReplaceIt,

    Name,

    NotSet,

    RemoveTheStoredSecret,
}

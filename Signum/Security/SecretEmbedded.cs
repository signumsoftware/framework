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
    /// <see cref="SecretSource.UnsafePlainText"/>: the secret itself.
    /// Otherwise an optional instance name, appended to the scope of the property.
    /// </summary>
    [StringLengthValidator(Max = 300), AvoidDump]
    public string? Value { get; set; }

    public bool IsSet() => Source != SecretSource.UnsafePlainText || Value.HasText();

    protected internal override string? PropertyValidation(PropertyInfo pi)
    {
        if (pi.Name == nameof(Value) && Value.HasText())
        {
            if (Source == SecretSource.UnsafePlainText)
            {
                if (!SecretLogic.AllowUnsafePlainText)
                    return SecretMessage.SecretsInPlainTextAreNotAllowed.NiceToString();
            }
            else
            {
                if (!SecretLogic.IsValidName(Value))
                    return SecretMessage._0CanOnlyContainLettersDigitsUnderscoreAndHyphen.NiceToString(pi.NiceName());
            }
        }

        return base.PropertyValidation(pi);
    }

    public SecretEmbedded Clone() => new SecretEmbedded
    {
        Source = Source,
        Value = Value,
    };

    public override string ToString() => Source == SecretSource.UnsafePlainText ? "*****" : $"{Source.NiceToString()} {Value}".Trim();
}

public enum SecretSource
{
    /// <summary>The secret is stored in the database. Kept for existing data and local development.</summary>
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
    [Description("Secrets in plain text are not allowed. Use configuration or a vault")]
    SecretsInPlainTextAreNotAllowed,

    [Description("{0} can only contain letters, digits, '_' and '-'")]
    _0CanOnlyContainLettersDigitsUnderscoreAndHyphen,

    [Description("Read from configuration key {0}")]
    ReadFromConfigurationKey0,

    [Description("Read from vault secret {0}")]
    ReadFromVaultSecret0,

    [Description("Stored in the database. Leave empty to keep the current value")]
    StoredInTheDatabaseLeaveEmptyToKeepTheCurrentValue,

    Name,
}

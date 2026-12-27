using Microsoft.Extensions.Configuration;
using Signum.Engine.Maps;
using Signum.Utilities.Reflection;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Signum.Security;

public static class SecretLogic
{
    /// <summary>Section of IConfiguration where <see cref="SecretSource.ConfigurationKey"/> secrets are read from.</summary>
    public static string ConfigurationSection = "Secrets";

    /// <summary>Set by SignumServer.Start from the WebApplication. Set it by hand in a console application.</summary>
    public static IConfiguration? Configuration;

    /// <summary>
    /// Returns the secret with the given name from a vault (for example Azure Key Vault), or null if it does not exist.
    /// Not set by default: register one to use <see cref="SecretSource.VaultKey"/>.
    /// </summary>
    public static Func<string, string?>? VaultResolver;

    /// <summary>
    /// The entity types (with a table) that contain a <see cref="SecretEmbedded"/>, directly or in an embedded entity.
    /// Filled from the schema when it is completed. A user needs to see one of them in the user interface to receive
    /// the metadata of <see cref="SecretSource"/> and <see cref="SecretMessage"/>.
    /// </summary>
    public static HashSet<Type> TypesWithSecrets = new HashSet<Type>();

    /// <summary>Whether the current user can see, in the user interface, any of the <see cref="TypesWithSecrets"/>.</summary>
    public static bool CanViewTypesWithSecrets() => TypesWithSecrets.Any(t => Schema.Current.IsAllowed(t, inUserInterface: true) == null);

    /// <summary>
    /// Whether the API accepts a new <see cref="SecretSource.UnsafePlainText"/> secret: typing a value, or switching a property to plain text.
    /// False by default; meant to be set in a development environment only.
    /// Existing plain text secrets are resolved and can be saved unchanged either way, and C# code can always assign them.
    /// </summary>
    public static bool AllowWritingUnsafePlainText = false;

    /// <summary>
    /// The entity types (with a table) that contain a <see cref="SecretEmbedded"/>, directly or in an embedded entity.
    /// Filled from the schema when it is completed. A user needs to see one of them in the user interface to receive
    /// the metadata of <see cref="SecretSource"/> and <see cref="SecretMessage"/>.
    /// </summary>
    public static HashSet<Type> TypesWithSecrets = new HashSet<Type>();

    /// <summary>Whether the current user can see, in the user interface, any of the <see cref="TypesWithSecrets"/>.</summary>
    public static bool CanViewTypesWithSecrets() => TypesWithSecrets.Any(t => Schema.Current.IsAllowed(t, inUserInterface: true) == null);

    static readonly Regex NameRegex = new Regex(@"^[A-Za-z0-9_\-]+$");

    public static bool IsValidName(string name) => NameRegex.IsMatch(name);

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        sb.Schema.SchemaCompleted += () =>
        {
            var secrets = sb.Schema.Tables.Keys
                .SelectMany(t => PropertyRoute.GenerateRoutes(t))
                .Where(pr => pr.PropertyInfo != null && pr.PropertyInfo.PropertyType == typeof(SecretEmbedded))
                .ToList();

            TypesWithSecrets.AddRange(secrets.Select(pr => pr.RootType));

            var withoutScope = secrets.Where(pr => !pr.PropertyInfo!.HasAttribute<SecretScopeAttribute>()).ToList();

            if (withoutScope.Any())
                throw new InvalidOperationException($"The following {nameof(SecretEmbedded)} properties have no [{nameof(SecretScopeAttribute).Before("Attribute")}]:\n" +
                    withoutScope.ToString(pr => pr.ToString(), "\n"));
        };
    }

    static ConcurrentDictionary<PropertyInfo, string> scopes = new ConcurrentDictionary<PropertyInfo, string>();

    public static string GetScope(PropertyInfo pi) => scopes.GetOrAdd(pi, p =>
        p.GetCustomAttribute<SecretScopeAttribute>()?.Scope ??
        throw new InvalidOperationException($"Property {p.DeclaringType!.Name}.{p.Name} has no [{nameof(SecretScopeAttribute).Before("Attribute")}]"));

    /// <summary>
    /// The secret of a <see cref="SecretEmbedded"/> property. The property has to be named so its
    /// <see cref="SecretScopeAttribute"/> decides where the secret can come from.
    /// </summary>
    /// <example>SecretLogic.Resolve(service, s => s.Azure_ClientSecret)</example>
    public static string? Resolve<T>(T entity, Expression<Func<T, SecretEmbedded?>> property)
        where T : ModifiableEntity
    {
        var pi = ReflectionTools.GetPropertyInfo(property);

        var scope = GetScope(pi);

        var secret = (SecretEmbedded?)pi.GetValue(entity);

        if (secret == null)
            return null;

        if (secret.Source == SecretSource.UnsafePlainText)
            return secret.UnsafeValue;

        var name = secret.Key.DefaultToNull();

        if (name != null && !IsValidName(name))
            throw new InvalidOperationException($"'{name}' is not a valid secret name for {pi.DeclaringType!.Name}.{pi.Name}");

        switch (secret.Source)
        {
            case SecretSource.ConfigurationKey:
                {
                    var key = GetConfigurationKey(scope, name);

                    var config = Configuration ?? throw new InvalidOperationException($"{nameof(SecretLogic)}.{nameof(Configuration)} is not set, necessary to read '{key}'");

                    return config[key].DefaultToNull() ?? throw new InvalidOperationException($"Secret '{key}' not found in the configuration");
                }
            case SecretSource.VaultKey:
                {
                    var key = GetVaultKey(scope, name);

                    var resolver = VaultResolver ?? throw new InvalidOperationException($"{nameof(SecretLogic)}.{nameof(VaultResolver)} is not set, necessary to read '{key}'");

                    return resolver(key).DefaultToNull() ?? throw new InvalidOperationException($"Secret '{key}' not found in the vault");
                }
            default:
                throw new UnexpectedValueException(secret.Source);
        }
    }

    public static string GetConfigurationKey(string scope, string? name) =>
        name == null ? $"{ConfigurationSection}:{scope}" : $"{ConfigurationSection}:{scope}:{name}";

    public static string GetVaultKey(string scope, string? name) =>
        name == null ? scope : $"{scope}-{name}";
}

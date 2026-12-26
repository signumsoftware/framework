using System.IO;
using Microsoft.Extensions.Configuration.UserSecrets;
using Microsoft.Extensions.FileProviders;

namespace Microsoft.Extensions.Configuration;

public static class UserSecretsPerEnvironmentExtensions
{
    /// <summary>
    /// Adds the user secrets of one environment: <c>secrets.{environment}.json</c>, in the same folder as the
    /// <c>secrets.json</c> that <c>AddUserSecrets</c> reads (on Windows %APPDATA%\Microsoft\UserSecrets\{UserSecretsId}).
    /// Call it after <c>AddUserSecrets</c> so the environment file wins.
    /// Meant for the developer machine, to keep the connection strings of test or live out of the repository.
    /// </summary>
    /// <typeparam name="T">A type of the assembly that declares the <c>UserSecretsId</c>.</typeparam>
    /// <param name="environment">Typically the value of ASPNETCORE_ENVIRONMENT. Nothing is added if null or empty.</param>
    /// <param name="optional">If false, a missing <c>UserSecretsId</c> or a missing file throws.</param>
    public static IConfigurationBuilder AddUserSecretsPerEnvironment<T>(this IConfigurationBuilder configuration, string? environment, bool optional = true)
        where T : class
    {
        return configuration.AddUserSecretsPerEnvironment(typeof(T).Assembly, environment, optional);
    }

    /// <inheritdoc cref="AddUserSecretsPerEnvironment{T}(IConfigurationBuilder, string?, bool)"/>
    public static IConfigurationBuilder AddUserSecretsPerEnvironment(this IConfigurationBuilder configuration, Assembly assembly, string? environment, bool optional = true)
    {
        if (string.IsNullOrEmpty(environment))
            return configuration;

        var attribute = assembly.GetCustomAttribute<UserSecretsIdAttribute>();
        if (attribute == null)
        {
            if (optional)
                return configuration;

            throw new InvalidOperationException($"The assembly '{assembly.GetName().Name}' has no UserSecretsId. Add <UserSecretsId> to its project file.");
        }

        var path = GetUserSecretsPerEnvironmentPath(attribute.UserSecretsId, environment);
        var directory = Path.GetDirectoryName(path)!;

        if (!Directory.Exists(directory))
        {
            if (optional)
                return configuration;

            throw new FileNotFoundException($"The user secrets folder '{directory}' does not exist.", path);
        }

        return configuration.AddJsonFile(new PhysicalFileProvider(directory), Path.GetFileName(path), optional, reloadOnChange: false);
    }

    /// <summary>Full path of <c>secrets.{environment}.json</c> for a <c>UserSecretsId</c>.</summary>
    public static string GetUserSecretsPerEnvironmentPath(string userSecretsId, string environment)
    {
        if (environment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"'{environment}' is not valid as part of a file name.", nameof(environment));

        var secretsFile = PathHelper.GetSecretsPathFromSecretsId(userSecretsId);

        return Path.Combine(Path.GetDirectoryName(secretsFile)!, $"secrets.{environment}.json");
    }
}

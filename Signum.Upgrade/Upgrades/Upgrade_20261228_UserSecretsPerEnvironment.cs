using System;
using System.Text.RegularExpressions;
using Signum.Utilities;

namespace Signum.Upgrade.Upgrades;

class Upgrade_20261228_UserSecretsPerEnvironment : CodeUpgradeBase
{
    public override string Description => "Add AddUserSecretsPerEnvironment after AddUserSecrets in Program.cs (Server and Terminal)";

    const string EnvironmentVariable = "Environment.GetEnvironmentVariable(\"ASPNETCORE_ENVIRONMENT\")";

    // .AddUserSecrets<Program>(optional: true)        in a ConfigurationBuilder chain
    static readonly Regex Fluent = new Regex(@"^(?<indent>[ \t]*)\.AddUserSecrets<(?<type>\w+)>\([^)\r\n]*\)(?<end>;?)[ \t]*(?<nl>\r?)$", RegexOptions.Multiline);

    // builder.Configuration.AddUserSecrets(typeof(Program).Assembly);
    static readonly Regex Statement = new Regex(@"^(?<indent>[ \t]*)(?<target>[\w.]+)\.AddUserSecrets\(typeof\((?<type>\w+)\)\.Assembly[^)\r\n]*\);[ \t]*(?<nl>\r?)$", RegexOptions.Multiline);

    public override void Execute(UpgradeContext uctx)
    {
        foreach (var fileName in new[] { "Southwind.Server/Program.cs", "Southwind.Terminal/Program.cs" })
        {
            uctx.ChangeCodeFile(fileName, file =>
            {
                if (file.Content.Contains("AddUserSecretsPerEnvironment"))
                    return;

                if (!file.Content.Contains("AddUserSecrets"))
                {
                    file.Warning($"AddUserSecrets not found, add .AddUserSecretsPerEnvironment<Program>(env, optional: true) by hand if the application uses user secrets");
                    return;
                }

                var hasEnvVariable = Regex.IsMatch(file.Content, @"\bvar env\s*=|\bstring\?? env\s*=");

                if (Fluent.IsMatch(file.Content))
                    file.Replace(Fluent, m =>
                {
                    var env = hasEnvVariable ? "env" : EnvironmentVariable;
                    var end = m.Groups["end"].Value;
                    var line = m.Value.TrimEnd('\r');

                    if (end.Length > 0) //the chain ends here: the ; moves to the new line
                        line = line.TrimEnd().TrimEnd(';');

                    return line + m.Groups["nl"].Value + "\n" +
                        m.Groups["indent"].Value + $".AddUserSecretsPerEnvironment<{m.Groups["type"].Value}>({env}, optional: true){end}" + m.Groups["nl"].Value;
                });

                if (Statement.IsMatch(file.Content))
                    file.Replace(Statement, m =>
                {
                    var target = m.Groups["target"].Value;
                    var env = target.EndsWith(".Configuration") ? target.Substring(0, target.Length - ".Configuration".Length) + ".Environment.EnvironmentName" :
                        hasEnvVariable ? "env" :
                        EnvironmentVariable;

                    return m.Value.TrimEnd('\r') + m.Groups["nl"].Value + "\n" +
                        m.Groups["indent"].Value + $"{target}.AddUserSecretsPerEnvironment<{m.Groups["type"].Value}>({env}, optional: true);" + m.Groups["nl"].Value;
                });

                if (!file.Content.Contains("AddUserSecretsPerEnvironment"))
                    file.Warning($"AddUserSecrets has an unexpected form, add .AddUserSecretsPerEnvironment<Program>(env, optional: true) after it by hand");
            }, WarningLevel.Warning);
        }

        SafeConsole.WriteLineColor(ConsoleColor.Green, "AddUserSecretsPerEnvironment reads secrets.{environment}.json next to the secrets.json of the user secrets, if it exists.");
    }
}

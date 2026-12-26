using System;
using System.Text.RegularExpressions;
using Signum.Utilities;

namespace Signum.Upgrade.Upgrades;

class Upgrade_20261226_RemoveSimpleUserNameMatching : CodeUpgradeBase
{
    public override string Description => "AllowMatchUsersBySimpleUserName removed; AutoCreateUsers / AutoUpdateUsers are now methods of the authorizer (Azure AD, OpenID, Windows AD)";

    public override void Execute(UpgradeContext uctx)
    {
        var assignment = new Regex(@"^\s*(AllowMatchUsersBySimpleUserName|AutoCreateUsers|AutoUpdateUsers)\s*=\s*(?<value>true|false)\s*,?\s*$");
        var anyAssignment = new Regex(assignment.ToString(), RegexOptions.Multiline);
        var autoCreateOff = new Regex(@"^\s*AutoCreateUsers\s*=\s*false\s*,?\s*$", RegexOptions.Multiline);

        uctx.ForeachCodeFile("*.cs", file =>
        {
            if (!file.Content.Contains("AllowMatchUsersBySimpleUserName") && !file.Content.Contains("AutoCreateUsers") && !file.Content.Contains("AutoUpdateUsers"))
                return;

            if (autoCreateOff.IsMatch(file.Content))
                file.Warning($"AutoCreateUsers = false was set here. It is now always on: override AutoCreateUsers in the authorizer to return false, or everybody in the directory gets a user with the default role");

            if (anyAssignment.IsMatch(file.Content))
                file.RemoveAllLines(l => assignment.IsMatch(l));
        }, codeWarning: WarningLevel.Warning);

        SafeConsole.WriteLineColor(ConsoleColor.Yellow, "Sign-in with Azure AD / External ID, OpenID and Windows AD changed:");
        Console.WriteLine(" - A sign-in is only attached to an existing user by external id, or by the exact user name if that user has no external id");
        Console.WriteLine("   and no local password. No matching by e-mail or by the part before the '@'.");
        Console.WriteLine(" - Users are always created and updated on sign-in, whatever the old checkboxes said. If the application had 'Auto create users'");
        Console.WriteLine("   unchecked IN THE DATABASE, override AutoCreateUsers in the authorizer to return false BEFORE deploying.");
        Console.WriteLine(" - The role is only set when the user is created, not on every sign-in.");
        Console.WriteLine(" - Everything is overridable in AzureADAuthorizer / OpenIDAuthorizer / WindowsADAuthorizer:");
        Console.WriteLine("   AutoCreateUsers, AutoUpdateUsers, FindUsersByFullUserName, FindExistingUser, OnDifferentExternalId, OnUserWithLocalPassword.");
    }
}

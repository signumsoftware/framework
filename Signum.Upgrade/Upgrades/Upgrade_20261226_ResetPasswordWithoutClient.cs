using System;
using System.Linq;
using Signum.Utilities;

namespace Signum.Upgrade.Upgrades;

class Upgrade_20261226_ResetPasswordWithoutClient : CodeUpgradeBase
{
    public override string Description => "ResetPasswordRequestLogic started in the server but not in the client: ask to remove the module";

    public override void Execute(UpgradeContext uctx)
    {
        var starter = uctx.TryGetCodeFile("Southwind/Starter.cs");
        if (starter == null || !starter.Content.Contains("ResetPasswordRequestLogic.Start("))
            return;

        var clientStarted = new[] { "Southwind/MainPublic.tsx", "Southwind/MainAdmin.tsx" }
            .Any(f => uctx.TryGetCodeFile(f)?.Content.Contains("ResetPasswordClient.start") == true);

        if (clientStarted)
            return;

        SafeConsole.WriteLineColor(ConsoleColor.Yellow, "ResetPasswordRequestLogic.Start(sb) is called in Starter.cs, but ResetPasswordClient is not started in MainPublic.tsx / MainAdmin.tsx.");
        Console.WriteLine(" The server exposes the anonymous endpoints api/auth/forgotPasswordEmail, api/auth/resetPassword and api/auth/requestNewLink,");
        Console.WriteLine(" but the application has no page to use them: the link sent by e-mail leads nowhere.");
        Console.WriteLine(" If everybody signs in through Azure AD / External ID the module is only attack surface and should be removed.");
        Console.WriteLine(" To keep it, answer no and add to MainPublic.tsx:");
        SafeConsole.WriteLineColor(ConsoleColor.Gray, "   import { ResetPasswordClient } from \"@extensions/Signum.Authorization.ResetPassword/ResetPasswordClient\"");
        SafeConsole.WriteLineColor(ConsoleColor.Gray, "   ResetPasswordClient.startPublic({ routes });");

        if (!SafeConsole.Ask("Remove Signum.Authorization.ResetPassword from the application?"))
            return;

        uctx.ChangeCodeFile("Southwind/Starter.cs", file =>
        {
            file.RemoveAllLines(l => l.Contains("ResetPasswordRequestLogic.Start("));
        });

        uctx.ForeachCodeFile("*.cs", file =>
        {
            if (!file.Content.Contains("using Signum.Authorization.ResetPassword;"))
                return;

            file.RemoveAllLines(l => l.Contains("using Signum.Authorization.ResetPassword;"));

            if (file.Content.Contains("ResetPassword"))
                file.Warning($"Still mentions ResetPassword after removing the module, review it by hand");
        }, codeWarning: WarningLevel.Warning);

        uctx.ChangeCodeFile("Southwind/Southwind.csproj", file =>
        {
            file.RemoveAllLines(l => l.Contains(@"Signum.Authorization.ResetPassword\Signum.Authorization.ResetPassword.csproj"));
        }, WarningLevel.Warning);

        uctx.ChangeCodeFile("Southwind/tsconfig.json", file =>
        {
            file.RemoveAllLines(l => l.Contains("Extensions/Signum.Authorization.ResetPassword\""));
        }, WarningLevel.Warning);

        uctx.ChangeCodeFile("Southwind.sln", file =>
        {
            file.Solution_RemoveProject("Signum.Authorization.ResetPassword", WarningLevel.Warning);
        }, WarningLevel.Warning);

        SafeConsole.WriteLineColor(ConsoleColor.Green, "Removed. The synchronizer will propose to drop the ResetPasswordRequest table and its two e-mail models.");
    }
}

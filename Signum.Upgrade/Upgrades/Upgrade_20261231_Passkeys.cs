using System;
using Signum.Utilities;

namespace Signum.Upgrade.Upgrades;

class Upgrade_20261231_Passkeys : CodeUpgradeBase
{
    public override string Description => "Passkeys: offers to add Signum.Authorization.Passkey, to sign in with fingerprint, face, screen lock or a security key";

    public override void Execute(UpgradeContext uctx)
    {
        var starter = uctx.TryGetCodeFile("Southwind/Starter.cs");
        if (starter == null || !starter.Content.Contains("AuthLogic.Start(") || starter.Content.Contains("PasskeyLogic.Start("))
            return;

        SafeConsole.WriteLineColor(ConsoleColor.Yellow, "New module Signum.Authorization.Passkey: users with a local password can sign in with a passkey (WebAuthn) instead.");
        Console.WriteLine(" It adds a button to the login page (only while the user name and password form is visible), the page /auth/passkeys");
        Console.WriteLine(" for the users to manage their own passkeys, and invites them to add one after signing in with password.");
        Console.WriteLine(" Users of an external provider (Azure AD, OpenID...) keep signing in there and can not have passkeys.");
        Console.WriteLine(" Browsers only allow passkeys in https (or localhost), and a passkey is bound to the domain where it was created.");

        if (!SafeConsole.Ask("Add Signum.Authorization.Passkey to the application?"))
            return;

        uctx.ChangeCodeFile("Southwind/Starter.cs", file =>
        {
            file.InsertAfterFirstLine(a => a.Contains("using Signum.Authorization;"), "using Signum.Authorization.Passkey;");
            file.InsertAfterFirstLine(a => a.Contains("AuthLogic.StartAllModules("), "PasskeyLogic.Start(sb);");
        });

        uctx.ChangeCodeFile("Southwind/Southwind.csproj", file =>
        {
            file.InsertAfterFirstLine(a => a.Contains(@"Signum.Authorization\Signum.Authorization.csproj"),
                @"<ProjectReference Include=""..\Framework\Extensions\Signum.Authorization.Passkey\Signum.Authorization.Passkey.csproj"" />");
        });

        uctx.ChangeCodeFile("Southwind.sln", file =>
        {
            file.Solution_AddProject(@"Framework\Extensions\Signum.Authorization.Passkey\Signum.Authorization.Passkey.csproj", "2.Extensions");
        });

        uctx.ChangeCodeFile("Southwind/tsconfig.json", file =>
        {
            file.InsertAfterFirstLine(a => a.Contains("Extensions/Signum.Authorization\""), """
                { "path": "../Framework/Extensions/Signum.Authorization.Passkey" },
                """);
        });

        // Public bundle: the button in the login page, /auth/passkeys and the suggestion after signing in with password
        uctx.ChangeCodeFile("Southwind/MainPublic.tsx", file =>
        {
            file.InsertAfterFirstLine(a => a.Contains("@extensions/Signum.Authorization/AuthClient\""),
                "import { PasskeyClient } from \"@extensions/Signum.Authorization.Passkey/PasskeyClient\"");
            file.InsertAfterFirstLine(a => a.Contains("AuthClient.startPublic("),
                "PasskeyClient.startPublic({ routes, suggestAfterPasswordLogin: true });");
        });

        // The view of PasskeyEntity for administrators
        uctx.ChangeCodeFile("Southwind/MainAdmin.tsx", file =>
        {
            file.InsertAfterFirstLine(a => a.Contains("@extensions/Signum.Authorization/AuthAdminClient\""),
                "import { PasskeyAdminClient } from \"@extensions/Signum.Authorization.Passkey/PasskeyAdminClient\"");
            file.InsertAfterFirstLine(a => a.Contains("AuthAdminClient.start("),
                "PasskeyAdminClient.start({ routes });");
        });

        // The link to /auth/passkeys in the menu of the user
        uctx.ChangeCodeFile("Southwind/Layout.tsx", file =>
        {
            if (!file.Content.Contains("extraMenuItems={u => hasUser && <CultureDropdownMenuItem />}"))
            {
                file.Warning($"LoginDropdown without the usual extraMenuItems: import PasskeyMenuItem from '@extensions/Signum.Authorization.Passkey/PasskeyClient' and add <PasskeyMenuItem /> to the menu of the user by hand.");
                return;
            }

            file.InsertAfterFirstLine(a => a.Contains("@extensions/Signum.Authorization/AuthClient'"),
                "import { PasskeyMenuItem } from '@extensions/Signum.Authorization.Passkey/PasskeyClient'");

            file.ReplaceLine(a => a.Contains("extraMenuItems={u => hasUser && <CultureDropdownMenuItem />}"), """
                extraMenuItems={u => hasUser && <>
                  <PasskeyMenuItem />
                  <CultureDropdownMenuItem />
                </>}
                """);
        }, WarningLevel.Warning);

        SafeConsole.WriteLineColor(ConsoleColor.Green, "Added. The synchronizer will propose to create the Passkey table and the new LoginAttemptType PasskeyLogin.");
        Console.WriteLine(" PasskeyLogic.CustomizeRegistration and PasskeyLogic.ValidatePasskey decide which authenticators are accepted (password managers, security keys...).");
    }
}

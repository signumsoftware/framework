using System.Text.RegularExpressions;

namespace Signum.Upgrade.Upgrades;

class Upgrade_20261218_McpOAuth : CodeUpgradeBase
{
    public override string Description => "MCP 2: SkillInstructions, AgentMcpServer with OAuth instead of API keys, McpLink, no API key in URLs";

    public override void Execute(UpgradeContext uctx)
    {
        // SkillActivation.Eager / Lazy -> SkillInstructions.Inline / OnDemand: OnDemand defers the instructions only, every tool is listed
        uctx.ForeachCodeFile("*.cs", file =>
        {
            file.Replace("SkillActivation.Eager", "SkillInstructions.Inline");
            file.Replace("SkillActivation.Lazy", "SkillInstructions.OnDemand");
        });

        uctx.ForeachCodeFile("*.csproj", file =>
        {
            file.UpdateNugetReferences("""
                <PackageReference Include="ModelContextProtocol.AspNetCore" Version="2.5.0" />
                """);
        });

        // The MCP server: OAuth through App Grants (a token issued for /api/mcp only) instead of an API key in the URL
        string? agent = null;
        uctx.ChangeCodeFile("Southwind.Server/Program.cs", file =>
        {
            file.Replace(new Regex(@"builder\.Services\.AddMcpServer\(\)\s*\.WithSignumSkill\((?<agent>[^()]+?)\s*\);"), m =>
            {
                agent = m.Groups["agent"].Value.Trim();
                return $"builder.Services.AddAgentMcpServer({agent});";
            });

            if (agent == null)
            {
                file.Warning($"No 'builder.Services.AddMcpServer().WithSignumSkill(agent)' found: call builder.Services.AddAgentMcpServer(agent) and app.MapAgentMcpServer(agent) by hand if the application serves MCP.");
                return;
            }

            file.ReplaceBetweenIncluded(
                a => a.Contains("app.MapGroup(\"/mcp-server\")"),
                a => a.Contains("MapMcp();"),
                $"""
                // The MCP server: OAuth through App Grants (a token issued for /api/mcp only), no API keys
                app.MapAgentMcpServer({agent}); //MCP
                """);
        });

        uctx.ChangeCodeFile("Southwind/Layout.tsx", file =>
        {
            if (file.Content.Contains("function handleMcpClick"))
            {
                file.ReplaceBetweenIncluded(a => a.Contains("function handleMcpClick"), a => a.Contains("} //MCP"), "");
                file.ReplaceLine(a => a.Contains("onClick={handleMcpClick}"), "<React.Suspense fallback={null}><McpLink /></React.Suspense>");
                file.InsertAfterFirstLine(a => a.Contains("React.lazy(() => import(\"@extensions/Signum.Agent/ChatbotButton\"))"),
                    "const McpLink = React.lazy(() => import(\"@extensions/Signum.Agent/McpLink\"));");
            }

            // The Swagger UI sends the key in the X-ApiKey header from its Authorize dialog: none in the URL
            if (file.Content.Contains("/swagger/index.html?apiKey="))
            {
                file.ReplaceBetweenIncluded(
                    a => a.Contains("import(\"@extensions/Signum.Rest/RestApiKeyClient\")"),
                    a => a.Contains("/swagger/index.html?apiKey="),
                    """
                    // No key in the URL: the Swagger UI sends it in the X-ApiKey header, from its Authorize dialog
                    window.location.assign(AppContext.toAbsoluteUrl("/swagger/index.html"));
                    """);
            }

            if (!Regex.IsMatch(file.Content, @"\bMessageModal\.|<MessageModal\b"))
                file.RemoveAllLines(a => a.StartsWith("import MessageModal from '@framework/Modals/MessageModal'"));
            if (!Regex.IsMatch(file.Content, @"<CopyButton\b"))
                file.RemoveAllLines(a => a.StartsWith("import CopyButton from '@framework/Components/CopyButton'"));
        });

        uctx.ChangeCodeFile("Southwind/SwaggerConfig.cs", file =>
        {
            file.Replace("The API Key has either to be sent in the `X-ApiKey` HTTP Header:", "The API Key has to be sent in the `X-ApiKey` HTTP Header, never in the URL:");
            file.Replace(new Regex(@"\r?\n\r?\nor as the `apiKey` query parameter:\r?\n\r?\n```\r?\n[^\r\n]*\?apiKey=YOUR_API_KEY\r?\n```"), "");
        }, WarningLevel.None);

        // A key in the URL is refused now: the address-bar login is gone, and who still sends ?apiKey= must move it to the header
        uctx.ForeachCodeFile("*.tsx", file =>
        {
            if (file.Content.Contains("RestApiKeyClient.registerAuthenticator"))
                file.Warning($"RestApiKeyClient.registerAuthenticator() is removed (no login from ?apiKey= in the address bar). Remove the call, and ask who still sends ?apiKey= (bookmarks, scripts, partners): it must go in the X-ApiKey header.");
        });

        uctx.ForeachCodeFile("*.tsx", file =>
        {
            if (file.Content.Contains("?apiKey="))
                file.Warning($"This file builds a URL with ?apiKey=: API keys are accepted only in the X-ApiKey header now.");
        });
    }
}

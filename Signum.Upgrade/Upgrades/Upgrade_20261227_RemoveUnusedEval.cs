using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Signum.Utilities;

namespace Signum.Upgrade.Upgrades;

class Upgrade_20261227_RemoveUnusedEval : CodeUpgradeBase
{
    public override string Description => "EvalLogic started but neither Workflow, Dynamic nor an own EvalEmbedded uses it: ask to remove Signum.Eval";

    static readonly Regex CSharpUse = new Regex(@"EvalEmbedded<|EvalLogic\.(?!Start\()|TypeHelpLogic|EvalXml\.|Signum\.Eval\.");
    static readonly Regex TypeScriptUse = new Regex(@"Signum\.Eval/(?!EvalClient)|EvalClient\.(?!start\()");

    public override void Execute(UpgradeContext uctx)
    {
        var starter = uctx.TryGetCodeFile("Southwind/Starter.cs");
        if (starter == null || !starter.Content.Contains("EvalLogic.Start("))
            return;

        var usedBy = new List<string>();

        foreach (var file in uctx.GetCodeFiles(uctx.RootFolder, ["*.csproj"], null, WarningLevel.None))
        {
            if (file.Content.Contains(@"Signum.Workflow\Signum.Workflow.csproj") || file.Content.Contains(@"Signum.Dynamic\Signum.Dynamic.csproj"))
                return; //Both modules need Signum.Eval
        }

        foreach (var file in uctx.GetCodeFiles(uctx.RootFolder, ["*.cs"], null, WarningLevel.None))
        {
            if (CSharpUse.IsMatch(file.Content))
                usedBy.Add(file.FilePath);
        }

        foreach (var file in uctx.GetCodeFiles(uctx.RootFolder, ["*.tsx", "*.ts"], null, WarningLevel.None))
        {
            if (TypeScriptUse.IsMatch(file.Content))
                usedBy.Add(file.FilePath);
        }

        if (usedBy.Any())
        {
            Console.WriteLine("Signum.Eval is kept, the application has its own scripts in:");
            foreach (var f in usedBy.Take(10))
                SafeConsole.WriteLineColor(ConsoleColor.Gray, "   " + f);
            if (usedBy.Count > 10)
                SafeConsole.WriteLineColor(ConsoleColor.Gray, $"   ... and {usedBy.Count - 10} more");
            Console.WriteLine(" Remember that an EvalEmbedded is C# stored in the database, compiled and run by the server:");
            Console.WriteLine(" whoever can write the entity that contains it can run code.");
            return;
        }

        SafeConsole.WriteLineColor(ConsoleColor.Yellow, "EvalLogic.Start(sb) is called in Starter.cs, but nothing in the application uses Signum.Eval.");
        Console.WriteLine(" EmailTemplate and WordTemplate no longer have an Applicable script (see EmailTemplateLogic.IsApplicable / WordTemplateLogic.IsApplicable),");
        Console.WriteLine(" and the application references neither Signum.Workflow nor Signum.Dynamic and declares no EvalEmbedded of its own.");
        Console.WriteLine(" The module only adds the C# compiler, the eval panel and its endpoints to the application.");

        if (!SafeConsole.Ask("Remove Signum.Eval from the application?"))
            return;

        uctx.ChangeCodeFile("Southwind/Starter.cs", file =>
        {
            file.RemoveAllLines(l => l.Contains("EvalLogic.Start("));
        });

        uctx.ForeachCodeFile("*.cs", file =>
        {
            if (file.Content.Contains("using Signum.Eval;"))
                file.RemoveAllLines(l => l.Contains("using Signum.Eval;"));
        });

        uctx.ForeachCodeFile("*.tsx, *.ts", file =>
        {
            if (!file.Content.Contains("Signum.Eval/EvalClient"))
                return;

            file.RemoveAllLines(l => l.Contains("Signum.Eval/EvalClient"));
            file.RemoveAllLines(l => l.Contains("EvalClient.start("));
        });

        uctx.ForeachCodeFile("*.csproj", file =>
        {
            if (file.Content.Contains(@"Signum.Eval\Signum.Eval.csproj"))
                file.RemoveAllLines(l => l.Contains(@"Signum.Eval\Signum.Eval.csproj"));
        });

        uctx.ForeachCodeFile("tsconfig.json", file =>
        {
            if (file.Content.Contains("Extensions/Signum.Eval\""))
                file.RemoveAllLines(l => l.Contains("Extensions/Signum.Eval\""));
        });

        uctx.ChangeCodeFile("Southwind.sln", file =>
        {
            file.Solution_RemoveProject("Signum.Eval", WarningLevel.Warning);
        }, WarningLevel.Warning);

        uctx.ForeachCodeFile("AuthRules.xml", file =>
        {
            if (file.Content.Contains("EvalPanelPermission"))
                file.Warning($"Has rules for EvalPanelPermission.ViewDynamicPanel, remove them by hand before importing the rules");
        }, codeWarning: WarningLevel.Warning);

        SafeConsole.WriteLineColor(ConsoleColor.Green, "Removed. The synchronizer will propose to remove the permission EvalPanelPermission.ViewDynamicPanel.");
    }
}

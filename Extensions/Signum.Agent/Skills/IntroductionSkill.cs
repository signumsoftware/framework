
using ModelContextProtocol.Server;
using Signum.Authorization;
using System.ComponentModel;

namespace Signum.Agent.Skills;


public class IntroductionSkill : SkillCode
{
    public IntroductionSkill()
    {
        ShortDescription = "Introduction to the application's Chatbot";
        IsAllowed = () => true;
        Replacements = new Dictionary<string, Func<object?, string>>()
        {
            { "<CurrentApplication>", obj => Assembly.GetEntryAssembly()!.GetName().Name!.Before(".") },
        };
    }

    /// <summary>
    /// The root of a tree served over MCP (<see cref="AgentMcpServer"/>). Its instructions (IntroductionMcp.md) tell a foreign
    /// assistant what the application offers; the ones of the chatbot (Introduction.md) tell a model to BE the application's chatbot.
    /// </summary>
    public static IntroductionSkill ForMcp() => new IntroductionSkill
    {
        ShortDescription = "Introduction to the application's MCP server",
        OriginalInstructions = ReadInstructionsFile("IntroductionMcp.md"),
    };

    [McpServerTool(ReadOnly = true), Description("Gets the full instructions of a skill, to read before using its tools")]
    public string Describe(string skillName)
    {
        if (skillName.Contains("error"))
            throw new Exception(skillName + " has an error");

        // Only an allowed skill: Describe must not reveal what the user cannot use.
        var skill = this.FindAllowedSkill(skillName)
            ?? throw new KeyNotFoundException($"Skill '{skillName}' not found");

        return skill.GetInstruction(null);
    }
}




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

    [McpServerTool(ReadOnly = true), Description("Gets the instructions for a skill and discovers its tools")]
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



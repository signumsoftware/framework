using Microsoft.Extensions.AI;
using ModelContextProtocol.Server;
using Signum.API;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Signum.Agent;

public abstract class SkillCode
{
    public SkillCode()
    {
        if (SkillCodeLogic.IsAutoRegister)
            SkillCodeLogic.Register(this.GetType());
        else
        {
            if (!SkillCodeLogic.RegisteredCodes.ContainsKey(this.GetType().Name))
                throw new InvalidOperationException($"Type '{this.GetType().Name}' must be registered in SkillCodeLogic.Register<{this.GetType().TypeName()}>()");
        }
    }

    public string Name => this.GetType().Name;

    public Lite<SkillCustomizationEntity>? Customization { get; internal set; }

    public string ShortDescription { get; set; } = "";
    public Func<bool> IsAllowed { get; set; } = () => true;
    public Dictionary<string, Func<object?, string>>? Replacements;

    public static string SkillsDirectory = Path.Combine(
        Path.GetDirectoryName(typeof(SkillCode).Assembly.Location)!, "Skills");

    string? originalInstructions;
    public string OriginalInstructions
    {
        get { return originalInstructions ??= ReadInstructionsFile(this.GetType().Name.Before("Skill") + ".md"); }
        set { originalInstructions = value; }
    }

    protected static string ReadInstructionsFile(string fileName) => File.ReadAllText(Path.Combine(SkillsDirectory, fileName));

    public bool IsDefault()
    {
        if (SubSkills.Count > 0) return false;

        var defaultCode = (SkillCode)Activator.CreateInstance(GetType())!;
        if (ShortDescription != defaultCode.ShortDescription) return false;
        if (OriginalInstructions != defaultCode.OriginalInstructions) return false;

        foreach (var pi in GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attr = pi.GetCustomAttribute<SkillPropertyAttribute>();
            if (attr == null) continue;
            var currentStr = attr.ConvertValueToString(pi.GetValue(this), pi.PropertyType);
            var defaultStr = attr.ConvertValueToString(pi.GetValue(defaultCode), pi.PropertyType);
            if (currentStr != defaultStr) return false;
        }

        return true;
    }

    // Populated from DB at resolve time, or from code when building a default tree for a factory.
    public List<(SkillCode Code, SkillInstructions Instructions)> SubSkills { get; } = new();

    public SkillCode WithSubSkill(SkillInstructions instructions, SkillCode sub)
    {
        SubSkills.Add((sub, instructions));
        return this;
    }

    public string GetInstruction(object? context)
    {
        var text = OriginalInstructions;
        if (!Replacements.IsNullOrEmpty())
            text = text.Replace(Replacements.SelectDictionary(k => k, v => v(context)));

        if (SubSkills.Any())
        {
            var sb = new StringBuilder(text);
            foreach (var (sub, instructions) in SubSkills)
            {
                if (!sub.IsAllowed())
                    continue;

                sb.AppendLineLF("# Skill " + sub.Name);
                sb.AppendLineLF("**Summary**: " + sub.ShortDescription);
                sb.AppendLineLF();
                if (instructions == SkillInstructions.Inline)
                    sb.AppendLineLF(sub.GetInstruction(null));
                else
                    sb.AppendLineLF($"Before using this skill's tools, call the tool 'Describe' with skillName \"{sub.Name}\" to read its full instructions.");
            }
            return sb.ToString();
        }

        return text;
    }

    public void ApplyPropertyOverrides(SkillCustomizationEntity entity)
    {
        foreach (var po in entity.Properties)
        {
            var pi = this.GetType()
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(p => p.Name == po.PropertyName
                    && p.GetCustomAttribute<SkillPropertyAttribute>() != null);

            if (pi == null) continue;

            var attr = pi.GetCustomAttribute<SkillPropertyAttribute>()!;
            var value = attr.ConvertFromString(po.Value, pi.PropertyType);
            pi.SetValue(this, value);
        }
    }

    public SkillCode? FindSkill(string name)
    {
        if (this.Name == name) return this;
        foreach (var (sub, _) in SubSkills)
        {
            var found = sub.FindSkill(name);
            if (found != null) return found;
        }
        return null;
    }

    /// <summary>A tool of the allowed part of the tree, by name (case-insensitive).</summary>
    public AITool? FindTool(string toolName)
    {
        return GetAllowedSkillsRecursive()
            .SelectMany(s => s.Skill.GetTools())
            .FirstOrDefault(t => t.Name.Equals(toolName, StringComparison.InvariantCultureIgnoreCase));
    }

    /// <summary>An allowed skill of this tree, what Describe may reveal. Takes "SearchSkill", "Search" or "search".</summary>
    public SkillCode? FindAllowedSkill(string name)
    {
        static string Key(string n) => n.Replace("-", "").Let(a => a.EndsWith("Skill") ? a.Before("Skill") : a).ToLowerInvariant();
        var wanted = Key(name);
        return GetAllowedSkillsRecursive().Select(s => s.Skill).FirstOrDefault(s => Key(s.Name) == wanted);
    }

    public IEnumerable<SkillCode> GetSkillsRecursive()
    {
        yield return this;
        foreach (var (sub, _) in SubSkills)
            foreach (var s in sub.GetSkillsRecursive())
                yield return s;
    }

    /// <summary>
    /// The skills the current user may use, each with the OnDemand ancestor whose Describe carries its instructions
    /// (null when they are already inline). A skill that is not allowed hides its subtree.
    /// </summary>
    public IEnumerable<(SkillCode Skill, SkillCode? DescribeVia)> GetAllowedSkillsRecursive(SkillCode? describeVia = null)
    {
        if (!IsAllowed())
            yield break;

        yield return (this, describeVia);
        foreach (var (sub, instructions) in SubSkills)
            foreach (var s in sub.GetAllowedSkillsRecursive(describeVia ?? (instructions == SkillInstructions.OnDemand ? sub : null)))
                yield return s;
    }

    /// <summary>
    /// Every allowed tool of the tree. OnDemand defers a skill's INSTRUCTIONS, never its tools, so the list is stable for a
    /// user and a model's prompt cache survives the conversation. A tool whose instructions are not inline says which
    /// Describe to read first.
    /// </summary>
    public IEnumerable<AITool> GetToolsRecursive() =>
        GetAllowedSkillsRecursive().SelectMany(s => s.Skill.GetTools(s.DescribeVia?.Name));

    internal IEnumerable<McpServerTool> GetMcpServerToolsRecursive() =>
        GetAllowedSkillsRecursive().SelectMany(s => s.Skill.GetMcpServerTools(s.DescribeVia?.Name));

    HashSet<string>? readOnlyToolNames;
    /// <summary>The tools declared [McpServerTool(ReadOnly = true)]: hosts may call them without asking the user.</summary>
    HashSet<string> ReadOnlyToolNames => readOnlyToolNames ??= this.GetType()
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => m.GetCustomAttribute<McpServerToolAttribute>()?.ReadOnly == true)
        .Select(m => m.Name)
        .ToHashSet();

    IEnumerable<AITool>? cachedTools;
    System.Collections.Concurrent.ConcurrentDictionary<string, List<AITool>>? cachedHintedTools;

    internal IEnumerable<AITool> GetTools() => cachedTools ??= CreateTools(null);

    internal IEnumerable<AITool> GetTools(string? describeVia) => describeVia == null ? GetTools() :
        (cachedHintedTools ??= new()).GetOrAdd(describeVia, d => CreateTools($" (Call Describe(\"{d}\") before first use.)"));

    List<AITool> CreateTools(string? descriptionSuffix)
    {
        return this.GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() != null)
            .Select(m =>
            {
                Type delType = Expression.GetDelegateType(
                    m.GetParameters().Select(a => a.ParameterType).And(m.ReturnType).ToArray());
                Delegate del = m.IsStatic
                    ? Delegate.CreateDelegate(delType, m)
                    : Delegate.CreateDelegate(delType, this, m);
                string? description = m.GetCustomAttribute<DescriptionAttribute>()?.Description;
                if (descriptionSuffix != null)
                    description = (description + descriptionSuffix).Trim();
                return (AITool)AIFunctionFactory.Create(del, new AIFunctionFactoryOptions
                {
                    Name = m.Name,
                    Description = description,
                    SerializerOptions = GetJsonSerializerOptions(),
                    JsonSchemaCreateOptions = ToolSchema.Options,
                });
            })
            .ToList();
    }

    internal IEnumerable<McpServerTool> GetMcpServerTools(string? describeVia = null) =>
        GetTools(describeVia).Select(t => McpServerTool.Create((AIFunction)t, new McpServerToolCreateOptions
        {
            SerializerOptions = GetJsonSerializerOptions(),
            ReadOnly = ReadOnlyToolNames.Contains(t.Name) ? true : null,
        }));

    static JsonSerializerOptions JsonSerializationOptions = new JsonSerializerOptions
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    }.AddSignumJsonConverters();

    public virtual JsonSerializerOptions GetJsonSerializerOptions() => JsonSerializationOptions;
}

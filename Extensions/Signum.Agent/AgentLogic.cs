using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Signum.Agent.Skills;
using Signum.Engine.Sync;
using Signum.Utilities.DataStructures;
using Signum.Utilities.Reflection;
using System.Collections.Concurrent;
using System.Collections.Frozen;

namespace Signum.Agent;


public static class AgentLogic
{
    public static readonly AsyncThreadVariable<bool> IsMCP = Statics.ThreadVariable<bool>("IsMCP");

    public static Dictionary<AgentSymbol, Func<SkillCode>> RegisteredAgents = new();

    public static ResetLazy<FrozenDictionary<AgentSymbol, SkillCode>> SkillCodeByAgent = null!;


    public static void RegisterAgent(AgentSymbol agent, Func<SkillCode> factory)
    {
        RegisteredAgents[agent] = factory;

        using (SkillCodeLogic.AutoRegister())
            factory(); //Check if it works at registration time
    }

    public static void Start(SchemaBuilder sb, Func<SkillCode>? getChatBot)
    {
        if (sb.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        SkillCodeLogic.Start(sb);

        SkillCodeLogic.Register<ConversationSumarizerSkill>();
        SkillCodeLogic.Register<QuestionSumarizerSkill>();

        if (getChatBot != null)
            RegisterAgent(DefaultAgent.Chatbot, getChatBot);

        RegisterAgent(DefaultAgent.QuestionSummarizer, () => new QuestionSumarizerSkill());
        RegisterAgent(DefaultAgent.ConversationSumarizer, () => new ConversationSumarizerSkill());

        SemiSymbolLogic<AgentSymbol>.Start(sb, () => RegisteredAgents.Keys);


        QueryLogic.Queries.Register(typeof(AgentSymbol), () => Database.Query<AgentSymbol>().Select(a => new
        {
            Entity = a,
            a.Key,
            a.SkillCustomization
        }));

        new Graph<AgentSymbol>.Execute(AgentOperation.Save)
        {
            CanBeNew = true,
            CanBeModified = true,
            Execute = (e, _) => { },
        }.Register();
        
        sb.Include<SkillCustomizationEntity>()
            .WithSave(SkillCustomizationOperation.Save)
            .WithDelete(SkillCustomizationOperation.Delete)
            .WithQuery(() => e => new
            {
                Entity = e,
                e.Id,
                e.SkillCode,
                e.ShortDescription,
            });

        new Graph<SkillCustomizationEntity>.ConstructFrom<AgentSymbol>(SkillCustomizationOperation.CreateFromAgent)
        {
            Construct = (agentSymbol, _) =>
            {
                if (!RegisteredAgents.TryGetValue(agentSymbol, out var factory))
                    return new SkillCustomizationEntity();

                var code = factory();
                return code.ToCustomizationEntity();
            }
        }.Register();

        sb.Schema.EntityEvents<SkillCustomizationEntity>().Saving += entity =>
        {
            if (!entity.IsNew && entity.SubSkills.IsGraphModified)
                ValidateNoCircularReferences(entity);
        };

        SkillCodeByAgent = sb.GlobalLazy(() =>
        {
            var list = Database.Query<AgentSymbol>()
                .Select(a => new { Agent = a, SkillCustomization = a.SkillCustomization!.Entity })
                .ToFrozenDictionary(x => x.Agent, x => x.SkillCustomization?.ToSkillCode() ?? RegisteredAgents.GetOrThrow(x.Agent).Invoke());

            return list;
        }, new InvalidateWith(typeof(SkillCustomizationEntity), typeof(AgentSymbol)));
    }
   
    public static SkillCode ToSkillCode(this SkillCustomizationEntity entity)
    {
        var code = (SkillCode)Activator.CreateInstance(entity.SkillCode.ToType())!;
        code.Customization = entity.ToLite();

        if (entity.ShortDescription != null)
            code.ShortDescription = entity.ShortDescription;
        if (entity.Instructions != null)
            code.OriginalInstructions = entity.Instructions;

        code.ApplyPropertyOverrides(entity);

        foreach (var ss in entity.SubSkills)
        {
            SkillCode subCode =
                ss.Skill is SkillCustomizationEntity c ? c.ToSkillCode() :
                ss.Skill is SkillCodeEntity sc ? (SkillCode)Activator.CreateInstance(sc.ToType())! :
                    throw new UnexpectedValueException(ss.Skill);

            code.SubSkills.Add((subCode, ss.Instructions));
        }

        return code;
    }

    static void ValidateNoCircularReferences(SkillCustomizationEntity entity)
    {
        using (new EntityCache(EntityCacheType.ForceNew))
        {
            EntityCache.AddFullGraph(entity);
            var allEntities = Database.RetrieveAll<SkillCustomizationEntity>();

            var graph = DirectedGraph<SkillCustomizationEntity>.Generate(
                allEntities,
                e =>
                {
                    var subSkills = e.Is(entity) ? entity.SubSkills : e.SubSkills;
                    return subSkills
                        .Where(s => s.Skill is SkillCustomizationEntity)
                        .Select(s => (SkillCustomizationEntity)s.Skill)
                        .ToList();
                }
            );

            var problems = graph.FeedbackEdgeSet().Edges.ToList();
            if (problems.Count > 0)
                throw new ApplicationException(
                    $"{problems.Count} cycle(s) found in AgentSkill graph:\n" +
                    problems.ToString(e => $"  {e.From} → {e.To}", "\n"));
        }
    }

    public static SkillCode GetEffectiveSkillCode(this AgentSymbol agentSymbol)
    {
        return SkillCodeByAgent.Value.GetOrThrow(agentSymbol);
    }

    static SkillCustomizationEntity ToCustomizationEntity(this SkillCode code)
    {
        var type = code.GetType();

        var entity = new SkillCustomizationEntity
        {
            SkillCode = SkillCodeLogic.ToSkillCodeEntity(type),
            ShortDescription = code.ShortDescription,
            Instructions = code.OriginalInstructions,
        };

        foreach (var pi in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attr = pi.GetCustomAttribute<SkillPropertyAttribute>();
            if (attr == null) continue;

            var currentStr = attr.ConvertValueToString(pi.GetValue(code), pi.PropertyType);
            entity.Properties.Add(new SkillPropertyEmbedded
            {
                PropertyName = pi.Name,
                Value = currentStr,
            });
        }

        foreach (var (sub, instructions) in code.SubSkills)
        {
            Entity skillLite = !sub.IsDefault() ? sub.ToCustomizationEntity() :
                SkillCodeLogic.ToSkillCodeEntity(sub.GetType());
            entity.SubSkills.Add(new SubSkillEmbedded { Skill = skillLite, Instructions = instructions });
        }

        return entity;
    }

    
}

[AttributeUsage(AttributeTargets.Property)]
public class SkillPropertyAttribute : Attribute
{
    public virtual object? ConvertFromString(string? value, Type targetType)
    {
        if (value == null)
            return null;

        return ReflectionTools.ChangeType(value, targetType);
    }

    public virtual string? ConvertValueToString(object? value, Type targetType) => value?.ToString();

    public virtual string? ValidateValue(string? value, Type targetType) => null;

    public virtual string? ValueHint => null;
}

[AttributeUsage(AttributeTargets.Property)]
public class SkillProperty_QueryListAttribute : SkillPropertyAttribute
{
    public override object? ConvertFromString(string? value, Type targetType)
    {
        if (value == null)
            return null;

        return value
            .Split(',')
            .Select(k => QueryLogic.ToQueryName(k.Trim()))
            .ToHashSet();
    }

    public override string? ConvertValueToString(object? value, Type targetType)
    {
        if (value is not System.Collections.IEnumerable enumerable) return value?.ToString();
        return enumerable.Cast<object>().Select(q => QueryLogic.GetQueryEntity(q).Key).ToString(", ");
    }

    public override string? ValidateValue(string? value, Type targetType)
    {
        if (value == null)
            return null;

        var errors = value.Split(',')
            .Select(k => k.Trim())
            .Where(k => k.HasText() && QueryLogic.ToQueryName(k) == null)
            .ToList();

        return errors.Any()
            ? $"Unknown query key(s): {errors.ToString(", ")}"
            : null;
    }

    public override string? ValueHint => "Comma-separated query keys";
}

/// <summary>
/// Where a sub-skill's instructions go. Inline: in the parent's instructions. OnDemand: behind the tool Describe, so a
/// large tree does not fill the context; its TOOLS are listed either way.
/// </summary>
public enum SkillInstructions
{
    Inline,
    OnDemand,
}

/// <summary>
/// Marks a [McpServerTool] as a UI tool: the server never invokes its body.
/// The controller routes the call to the client via the $!AssistantUITool streaming command.
/// The method body must throw InvalidOperationException.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class UIToolAttribute : Attribute { }

public static partial class SignumMcpServerBuilderExtensions
{
    /// <summary>
    /// Serves the agent's skill tree over MCP: every tool the user may use, from the first request, so the list does not
    /// change within a conversation (OnDemand skills defer their instructions to Describe, never their tools).
    /// </summary>
    public static IMcpServerBuilder WithSignumSkill(this IMcpServerBuilder builder, AgentSymbol useCase)
    {
        SkillCode GetRoot() =>
            AgentLogic.GetEffectiveSkillCode(useCase)
            ?? throw new InvalidOperationException($"No active AgentSkillEntity with UseCase = {useCase.Key}");

        return builder
            .WithListToolsHandler(async (ctx, ct) =>
            {
                var tools = GetRoot().GetMcpServerToolsRecursive().Select(t => t.ProtocolTool).ToList();
                return new ListToolsResult { Tools = tools };
            })
            .WithCallToolHandler(async (ctx, ct) =>
            {
                var toolName = ctx.Params!.Name;
                var tool = GetRoot().GetMcpServerToolsRecursive().FirstOrDefault(t => t.ProtocolTool.Name == toolName)
                    ?? throw new McpException($"Tool '{toolName}' not found");

                using (AgentLogic.IsMCP.Override(true))
                    return await tool.InvokeAsync(ctx, ct);
            });
    }
}

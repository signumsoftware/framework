using ModelContextProtocol.Server;
using Signum.API;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Signum.Agent.Skills;

public class OperationSkill : SkillCode
{
    public OperationSkill()
    {
        ShortDescription = @"Executes operations in an entity like Construct / Construct_From / Execute (like Save) / Delete. 
IMPORTANT: Most user actions are operations on entities (typically also QueryName), so check for available operations on an entity before rejecting the request.";

        IsAllowed = () => true;
    }

    [McpServerTool(ReadOnly = true), Description("Gets the type information of a type")]
    public static TypeInfoTS GetTypeInfo(string cleanTypeName, CancellationToken token)
    {
        Type type = GetTypeWithHint(cleanTypeName);

        if (type.IsEnumEntity())
            return ReflectionServer.GetEnumTypeInfo(type)!;

        if (type.IsEntity())
            return ReflectionServer.GetEntityTypeInfo(type)!;

        throw new InvalidOperationException("type is not an entity or an enum");
    }

    private static Type GetTypeWithHint(string cleanTypeName)
    {
        var s = Schema.Current;
        Type type;
        try
        {
            type = TypeLogic.GetType(cleanTypeName);
        }
        catch (Exception e)
        {
            StringDistance sd = new StringDistance();
            var similar = from kvp in TypeLogic.NameToType
                          where s.IsAllowed(kvp.Value, inUserInterface: true) == null
                          let dist = sd.SmithWatermanScore(kvp.Key, cleanTypeName)
                          where dist > cleanTypeName.Length
                          orderby dist descending
                          select kvp.Key;

            if (similar.Any())
                e.Data["Hint"] = $"Similar type names are {similar}";

            throw;
        }

        s.AssertAllowed(type, inUserInterface: true);
        return type;
    }

    [McpServerTool(Destructive = true), Description("Construct an entity using an operation")]
    public static EntityPackTS Operation_Construct(string typeName, string operationKey, CancellationToken token)
    {
        var type = GetTypeWithHint(typeName);

        var operation = SymbolLogic<OperationSymbol>.ToSymbol(operationKey);

        var newEntity = OperationLogic.ServiceConstruct(type, operation);

        var canExecutes = OperationLogic.ServiceCanExecute(newEntity);

        var result = new EntityPackTS(newEntity,
            canExecutes.ToDictionary(a => a.Key.Key, a => a.Value));

        return result;
    }

    [McpServerTool(Destructive = true), Description("Construct an entity from another entity using an operation")]
    public static EntityPackTS Operation_ConstructFrom(JsonObject entityJson, string operationKey, CancellationToken token)
    {
        Entity entity = DeserializeEntity(entityJson);

        var operation = SymbolLogic<OperationSymbol>.ToSymbol(operationKey);

        var newEntity = OperationLogic.ServiceConstructFrom(entity, operation);

        var canExecutes = OperationLogic.ServiceCanExecute(newEntity);

        var result = new EntityPackTS(newEntity,
            canExecutes.ToDictionary(a => a.Key.Key, a => a.Value));

        return result;
    }

    [McpServerTool(Destructive = true), Description("Construct an entity from many entities using an operation")]
    public static EntityPackTS Operation_ConstructFromMany(List<Lite<Entity>> entities, string operationKey, CancellationToken token)
    {
        var lites = entities;

        var operation = SymbolLogic<OperationSymbol>.ToSymbol(operationKey);

        var onlyType = lites.Select(a => a.EntityType).Distinct().Only()
            ?? throw new InvalidOperationException("All lites must be of the same type when no common base type can be inferred");

        var newEntity = OperationLogic.ServiceConstructFromMany(lites.Cast<Lite<IEntity>>().ToList(), onlyType, operation);

        var canExecutes = OperationLogic.ServiceCanExecute(newEntity);

        var result = new EntityPackTS(newEntity,
            canExecutes.ToDictionary(a => a.Key.Key, a => a.Value));

        return result;
    }

    public class SimpleLite
    {
        public object Id { get; set; }
        public string EntityType { get; set; }
        public object Model { get; set; }
    }

    private static Entity DeserializeEntity(JsonObject entityJson)
    {
        try
        {
            return entityJson.Deserialize<Entity>(SignumServer.JsonSerializerOptions)!;
        }
        catch (Exception e)
        {
            if (e.Data["PropertyRoute"] is string pr)
                e.Data["Hint"] = $"Error deserializing property at '{pr}'";
            throw;
        }
    }

    [McpServerTool(Destructive = true), Description("Executes an operation on an entity")]
    public static EntityPackTS Operation_Execute(JsonObject entityJson, string operationKey, CancellationToken token)
    {
        var entity = DeserializeEntity(entityJson)!;

        var operation = SymbolLogic<OperationSymbol>.ToSymbol(operationKey);

        var newEntity = OperationLogic.ServiceExecute(entity, operation);

        var canExecutes = OperationLogic.ServiceCanExecute(newEntity);

        var result = new EntityPackTS(newEntity,
            canExecutes.ToDictionary(a => a.Key.Key, a => a.Value));

        return result;
    }

    [McpServerTool(Destructive = true), Description("Executes an operation on an entity")]
    public static void Operation_Delete(JsonObject entityJson, string operationKey, CancellationToken token)
    {
        var entity = DeserializeEntity(entityJson)!;

        var operation = SymbolLogic<OperationSymbol>.ToSymbol(operationKey);

        OperationLogic.ServiceDelete(entity, operation);
    }
}

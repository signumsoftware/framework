using Signum.Authorization.Rules;
using Signum.Utilities.Reflection;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.Immutable;

namespace Signum.Authorization;

public static partial class TypeAuthLogic
{
    static TypeCache cache = null!;

    public static IManualAuth<Type, WithConditions<TypeAllowed>> Manual { get { return cache; } }

    public static bool IsStarted { get { return cache != null; } }

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodInfo.GetCurrentMethod()))
            return;

        TypeLogic.AssertStarted(sb);
        AuthLogic.AssertStarted(sb);
        TypeConditionLogic.Start(sb);

        sb.Schema.EntityEventsGlobal.Saving += Schema_Saving; //because we need Modifications propagated
        sb.Schema.EntityEventsGlobal.Retrieved += EntityEventsGlobal_Retrieved;
        sb.Schema.IsAllowedCallback += Schema_IsAllowedCallback;

        sb.Schema.SchemaCompleted += () =>
        {
            foreach (var type in TypeConditionLogic.Types)
            {
                miRegister.GetInvoker(type)(Schema.Current);
            }
        };


        sb.Schema.EntityEventsGlobal.PreUnsafeDelete += query =>
        {
            return OnIsWriting(query.ElementType);
        };

        sb.Include<RuleTypeEntity>()
            .WithCascadeDeleteBy(a => a.Role)
            .WithUniqueIndex(rt => new { rt.Resource, rt.Role })
            .WithVirtualMList(rt => rt.ConditionRules, c => c.RuleType);

        cache = new TypeCache(sb);

        sb.Schema.Synchronizing += rep => TypeConditionRuleSync.NotDefinedTypeCondition<RuleTypeConditionEntity>(rep, rt => rt.Conditions, rtc => rtc.RuleType.Entity.Resource, rtc => rtc.RuleType.Entity.Role);
        sb.Schema.EntityEvents<RoleEntity>().PreDeleteSqlSync += role => Administrator.UnsafeDeletePreCommandVirtualMList(Database.Query<RuleTypeEntity>().Where(a => a.Role.Is(role)));
        sb.Schema.EntityEvents<TypeEntity>().PreDeleteSqlSync += t => Administrator.UnsafeDeletePreCommandVirtualMList(Database.Query<RuleTypeEntity>().Where(a => a.Resource.Is(t)));
        sb.Schema.EntityEvents<TypeConditionSymbol>().PreDeleteSqlSync += condition => TypeConditionRuleSync.DeletedTypeCondition<RuleTypeConditionEntity>(rt => rt.Conditions, mle => mle.Element.Is(condition));

        Validator.PropertyValidator((RuleTypeEntity r) => r.ConditionRules).StaticPropertyValidation += TypeAuthCache_StaticPropertyValidation;




        AuthLogic.ExportToXml += cache.ExportXml;
        AuthLogic.ImportFromXml += cache.ImportXml;

        AuthLogic.HasRuleOverridesEvent += role => cache.HasRealOverrides(role);
        TypeConditionLogic.RegisterCompile(UserTypeCondition.DeactivatedUsers, (UserEntity u) => u.State == UserState.Deactivated);
    }

    static string? TypeAuthCache_StaticPropertyValidation(ModifiableEntity sender, PropertyInfo pi)
    {
        RuleTypeEntity rt = (RuleTypeEntity)sender;
        if (rt.Resource == null)
        {
            if (rt.ConditionRules.Any())
                return "Default {0} should not have conditions".FormatWith(typeof(RuleTypeEntity).NiceName());

            return null;
        }

        try
        {
            Type type = TypeLogic.EntityToType.GetOrThrow(rt.Resource);
            var conditions = rt.ConditionRules.Where(a =>
                a.Conditions.Any(c => c.FieldInfo != null && /*Not 100% Sync*/
                !TypeConditionLogic.IsDefined(type, c)));

            if (conditions.IsEmpty())
                return null;

            return "Type {0} has no definitions for the conditions: {1}".FormatWith(type.Name, conditions.CommaAnd(a => a.Conditions.CommaAnd(c => c.Key)));
        }
        catch (Exception ex) when (StartParameters.IgnoredDatabaseMismatches != null)
        {
            //This try { throw } catch is here to alert developers.
            //In production, in some cases its OK to attempt starting an application with a slightly different schema (dynamic entities, green-blue deployments).
            //In development, consider synchronize.
            StartParameters.IgnoredDatabaseMismatches.Add(ex);
            return null;
        }
    }

    static GenericInvoker<Action<Schema>> miRegister =
        new(s => RegisterSchemaEvent<TypeEntity>(s));
    static void RegisterSchemaEvent<T>(Schema schema)
         where T : Entity
    {
        schema.EntityEvents<T>().FilterQuery += new FilterQueryEventHandler<T>(TypeAuthLogic_FilterQuery<T>);

        schema.EntityEvents<T>().RegisterBinding(a => a._TypeConditions,
            () => TypeConditionsForBinding(typeof(T)) != null,
            () =>
            {
                var conditions = TypeConditionsForBinding(typeof(T))!;
                if (conditions == null || conditions.IsEmpty())
                    return (e, rowId) => (IDictionary?)null;

                //The root of Database.Retrieve / RetrieveAll / RetrieveList has passed the filter: what that proves
                //is written as a constant. Any other entity (a reference, a projection) gets everything calculated.
                var proven = Database.ConsumeRootFilteredByQuery(typeof(T)) && !queryFilterDisabled.Value ?
                    ProvenByFilter(GetAllowed(typeof(T)), FilterRequested(typeof(T)), ExecutionMode.InUserInterface) :
                    FrozenDictionary<TypeConditionSymbol, bool>.Empty;

                return GetTypeConditionsDictionary<T>(conditions, proven);
            },
            (e, rowId, ret) => null);
    }

    private static Expression<Func<T, PrimaryKey?, IDictionary?>> GetTypeConditionsDictionary<T>(List<TypeConditionSymbol> conditions, FrozenDictionary<TypeConditionSymbol, bool>? proven = null) where T : Entity
    {
        var entity = Expression.Parameter(typeof(T));
        var rowId = Expression.Parameter(typeof(PrimaryKey?));
        var type = typeof(Dictionary<TypeConditionSymbol, bool>);
        var miAdd = type.GetMethod("Add")!;
        var newDic = Expression.ListInit(Expression.New(type),
            conditions.Select(c => Expression.ElementInit(miAdd, Expression.Constant(c),
                proven != null && proven.TryGetValue(c, out var value) ? Expression.Constant(value) :
                Expression.Invoke(TypeConditionLogic.GetCondition(typeof(T), c, null), entity))));

        return Expression.Lambda<Func<T, PrimaryKey?, IDictionary?>>(newDic, [entity, rowId]);
    }

    // How the value of a type condition is known for an entity in memory (TypeConditionLogic.InTypeCondition):
    //   1. The condition has an in-memory version: it is evaluated, for the current user. Cached types only have these
    //      (their instances are shared between users), and it is the way for parts that are never retrieved alone:
    //      p => p.GetParentEntity<Parent>().InCondition(condition).
    //   2. Otherwise it is in Entity._TypeConditions, written by the query that retrieves the entity:
    //      a. as a constant, if the entity is the root of Database.Retrieve / RetrieveAll / RetrieveList and passing
    //         the filter settles the value (ProvenByFilter): no extra SQL.
    //      b. calculated in the same query in any other case: an entity loaded through a reference of another one
    //         has not passed any filter, so nothing is assumed about it.
    // With this, every entity is asserted when it is retrieved (EntityEventsGlobal_Retrieved) and no check is
    // answered without knowing the value of the conditions.

    /// <summary>
    /// The type conditions that the retrieving query has to write in Entity._TypeConditions: the ones of the rule that
    /// can not be evaluated in memory.
    /// </summary>
    static List<TypeConditionSymbol>? TypeConditionsForBinding(Type type)
    {
        if (!AuthLogic.IsEnabled || ExecutionMode.InGlobal)
            return null;

        var tac = GetAllowed(type);

        if (tac.ConditionRules.Count == 0)
            return null;

        return tac.ConditionRules.SelectMany(a => a.TypeConditions).Distinct()
            .Where(cond => !TypeConditionLogic.HasInMemoryCondition(type, cond))
            .ToList();
    }

    /// <summary>What the query filter asks for when the type is queried now.</summary>
    static TypeAllowedBasic FilterRequested(Type type) => type == IsWriting ? TypeAllowedBasic.Write : TypeAllowedBasic.Read;

    static readonly ConcurrentDictionary<(WithConditions<TypeAllowed> tac, TypeAllowedBasic requested, bool inUserInterface), FrozenDictionary<TypeConditionSymbol, bool>> provenByFilter = new();

    /// <summary>
    /// The type conditions whose value is settled for an entity that has passed the filter of the rule.
    /// Example: with fallback None and Mine -> Write, an entity that passes is Mine. With Mine -> Read and Sent -> Read
    /// it is one of the two, so nothing is settled.
    /// Calculated by trying every combination of values: a condition is settled if it has the same value in all the
    /// combinations that pass. Conditions that depend on each other only make the result more conservative.
    /// </summary>
    public static FrozenDictionary<TypeConditionSymbol, bool> ProvenByFilter(WithConditions<TypeAllowed> tac, TypeAllowedBasic requested, bool inUserInterface)
    {
        return provenByFilter.GetOrAdd((tac, requested, inUserInterface), key =>
        {
            var conditions = key.tac.ConditionRules.SelectMany(a => a.TypeConditions).Distinct().ToList();

            if (conditions.Count == 0 || conditions.Count > 12) //4096 combinations
                return FrozenDictionary<TypeConditionSymbol, bool>.Empty;

            var rules = key.tac.ConditionRules.Select(cr => (
                mask: cr.TypeConditions.Sum(tc => 1 << conditions.IndexOf(tc)),
                passes: cr.Allowed.Get(key.inUserInterface) >= key.requested)).ToList();

            var fallbackPasses = key.tac.Fallback.Get(key.inUserInterface) >= key.requested;

            int alwaysTrue = ~0, alwaysFalse = ~0;
            bool any = false;

            for (int values = 0; values < (1 << conditions.Count); values++)
            {
                bool passes = fallbackPasses;
                for (int i = rules.Count - 1; i >= 0; i--) //The last rule that applies wins
                {
                    if ((values & rules[i].mask) == rules[i].mask)
                    {
                        passes = rules[i].passes;
                        break;
                    }
                }

                if (passes)
                {
                    any = true;
                    alwaysTrue &= values;
                    alwaysFalse &= ~values;
                }
            }

            if (!any)
                return FrozenDictionary<TypeConditionSymbol, bool>.Empty;

            return conditions
                .Select((tc, i) => (tc, isTrue: (alwaysTrue & (1 << i)) != 0, isFalse: (alwaysFalse & (1 << i)) != 0))
                .Where(a => a.isTrue || a.isFalse)
                .ToFrozenDictionary(a => a.tc, a => a.isTrue);
        });
    }


    public static void AssertStarted(SchemaBuilder sb)
    {
        sb.AssertDefined(ReflectionTools.GetMethodInfo(() => TypeAuthLogic.Start(null!)));
    }

    static string? Schema_IsAllowedCallback(Type type, bool inUserInterface)
    {
        var allowed = GetAllowed(type);

        if (allowed.Max(inUserInterface) == TypeAllowedBasic.None)
            return "Type '{0}' is set to None".FormatWith(type.NiceName());

        return null;
    }

    static void Schema_Saving(Entity ident)
    {
        if (ident.IsGraphModified && !inSave.Value)
        {
            WithConditions<TypeAllowed> access = GetAllowed(ident.GetType());

            var requested = TypeAllowedBasic.Write;

            var min = access.MinDB();
            var max = access.MaxDB();
            if (requested <= min && TypeConditionsForBinding(ident.GetType()).IsNullOrEmpty())
                return;

            if (max < requested)
            {
                if (ident.IsNew)
                    throw new UnauthorizedAccessException(AuthMessage.NotAuthorizedTo01.NiceToString().FormatWith(requested.NiceToString(), ident.GetType().NiceName()));
                else
                    throw new UnauthorizedAccessException(AuthMessage.NotAuthorizedTo0The1WithId2.NiceToString().FormatWith(requested.NiceToString(), ident.GetType().NiceName(), ident.IdOrNull));
            }

            Schema_Saving_Instance(ident);
        }
    }


    static void EntityEventsGlobal_Retrieved(Entity ident, PostRetrievingContext ctx)
    {
        Type type = ident.GetType();
        TypeAllowedBasic access = GetAllowed(type).MaxDB();
        if (access < TypeAllowedBasic.Read)
            throw new UnauthorizedAccessException(AuthMessage.NotAuthorizedToRetrieve0.NiceToString().FormatWith(type.NicePluralName()));

        //Every entity that is retrieved has to be allowed, also the ones that come through a reference of another
        //entity: nobody filtered those. It is cheap, the type conditions are in memory or in Entity._TypeConditions.
        //The developer has to design the type conditions so that what an entity holds is visible when the entity is.
        if (!AuthLogic.IsEnabled || ExecutionMode.InGlobal || queryFilterDisabled.Value)
            return;

        //The caller is going to filter these in memory and discard the ones that are not allowed (cached types)
        if (Database.IsRootFilteredInMemory(type))
            return;

        var ui = ExecutionMode.InUserInterface;
        if (!((IEntity)ident).IsAllowedFor(TypeAllowedBasic.Read, ui, null!)) //IEntity: the overload that uses the real type
            throw new UnauthorizedAccessException(AuthMessage.NotAuthorizedTo0The1WithId2.NiceToString().FormatWith(
                TypeAllowedBasic.Read.NiceToString(), type.NiceName(), ident.Id) + (ui ? " in user interface" : null));
    }

    public static TypeRulePack GetTypeRules(Lite<RoleEntity> role)
    {
        using (HeavyProfiler.LogNoStackTrace("GetTypeRules"))
        {
            var result = new TypeRulePack { Role = role };
            Schema s = Schema.Current;
            var types = TypeLogic.TypeToEntity.Where(t => !t.Key.IsEnumEntity() && s.IsAllowed(t.Key, false) == null).Select(a => a.Value);
            cache.GetRules(result, types);

            return result;
        }
    }

    public static Dictionary<Type, WithConditions<TypeAllowed>> GetTypeRulesSimple(Lite<RoleEntity> role)
    {
        using (HeavyProfiler.LogNoStackTrace("GetTypeRulesSimple"))
        {
            Schema s = Schema.Current;
            return TypeLogic.TypeToEntity
                .Where(t => !t.Key.IsEnumEntity() && s.IsAllowed(t.Key, false) == null)
                .ToDictionary(kvp => kvp.Key, kvp => GetAllowed(role, kvp.Key));
        }
    }

    public static void SetTypeRules(TypeRulePack rules)
    {
        cache.SetRules(rules, t => true);
    }

    public static WithConditions<TypeAllowed> GetAllowed(Type type)
    {
        if (!AuthLogic.IsEnabled || ExecutionMode.InGlobal)
            return WithConditions<TypeAllowed>.Simple(TypeAllowed.Write);

        if (!TypeLogic.TypeToEntity.ContainsKey(type))
            return WithConditions<TypeAllowed>.Simple(TypeAllowed.Write);

        if (type.IsEnumEntity())
            return WithConditions<TypeAllowed>.Simple(TypeAllowed.Read);

        var allowed = cache.GetAllowed(RoleEntity.Current, type);

        var overrideTypeAllowed = TypeAuthLogic.GetOverrideTypeAllowed(type);
        if (overrideTypeAllowed != null)
            allowed = overrideTypeAllowed(allowed);

        if (IsGloballyReadOnly != null && IsGloballyReadOnly(type))
            return capAtReadCache.GetOrAdd(allowed, a => a.MapWithConditions(CapAtRead).Intern());

        return allowed;
    }

    /// <summary>
    /// Application-wide freeze: every type this returns true for is capped at <see cref="TypeAllowed.Read"/>,
    /// whatever the role rules say. It applies to the current user's effective rights (<see cref="GetAllowed(Type)"/>),
    /// not to the configured rules (<see cref="GetAllowed(Lite{RoleEntity}, Type)"/>), so the rules screen keeps
    /// showing what is configured. Global execution mode and AuthLogic.Disable() are not affected.
    /// </summary>
    public static Func<Type, bool>? IsGloballyReadOnly;

    /// <summary>
    /// The per-record counterpart of <see cref="IsGloballyReadOnly"/>: when it returns true for an entity, every
    /// operation on it is refused except read-only executes - for a freeze of part of the data, such as one
    /// portfolio. It only decides what is offered; refusing the write itself is up to whoever sets it.
    /// </summary>
    public static Func<Entity, bool>? IsEntityReadOnly;

    static readonly ConcurrentDictionary<WithConditions<TypeAllowed>, WithConditions<TypeAllowed>> capAtReadCache = new();

    static TypeAllowed CapAtRead(TypeAllowed allowed) => TypeAllowedExtensions.Create(
        allowed.GetDB() < TypeAllowedBasic.Read ? allowed.GetDB() : TypeAllowedBasic.Read,
        allowed.GetUI() < TypeAllowedBasic.Read ? allowed.GetUI() : TypeAllowedBasic.Read);

    public static WithConditions<TypeAllowed> GetAllowed(Lite<RoleEntity> role, Type type)
    {
        return cache.GetAllowed(role, type);
    }

    public static WithConditions<TypeAllowed> GetAllowedBase(Lite<RoleEntity> role, Type type)
    {
        return cache.GetAllowedBase(role, type);
    }

    public static DefaultDictionary<Type, WithConditions<TypeAllowed>> AuthorizedTypes()
    {
        return cache.GetDefaultDictionary();
    }

    static readonly Variable<ImmutableStack<(Type type, Func<WithConditions<TypeAllowed>, WithConditions<TypeAllowed>> typeAllowedOverride)>> tempAllowed =
        Statics.ThreadVariable<ImmutableStack<(Type type, Func<WithConditions<TypeAllowed>, WithConditions<TypeAllowed>> typeAllowedOverride)>>("temporallyAllowed");

    public static IDisposable OverrideTypeAllowed<T>(Func<WithConditions<TypeAllowed>, WithConditions<TypeAllowed>> typeAllowedOverride)
        where T : Entity
    {
        var old = tempAllowed.Value;

        tempAllowed.Value = (old ?? ImmutableStack<(Type type, Func<WithConditions<TypeAllowed>, WithConditions<TypeAllowed>> typeAllowedOverride)>.Empty).Push((typeof(T), typeAllowedOverride));

        return new Disposable(() => tempAllowed.Value = tempAllowed.Value.Pop());
    }

    internal static Func<WithConditions<TypeAllowed>, WithConditions<TypeAllowed>>? GetOverrideTypeAllowed(Type type)
    {
        var ta = tempAllowed.Value;
        if (ta == null || ta.IsEmpty)
            return null;

        var pair = ta.FirstOrDefault(a => a.type == type);

        if (pair.type == null)
            return null;

        return pair.typeAllowedOverride;
    }
}


public static class AuthThumbnailExtensions
{
    public static AuthThumbnail? Collapse(this IEnumerable<bool> values)
    {
        bool? acum = null;
        foreach (var item in values)
        {
            if (acum == null)
                acum = item;
            else if (acum.Value != item)
                return AuthThumbnail.Mix;
        }

        if (acum == null)
            return null;

        return acum.Value ? AuthThumbnail.All : AuthThumbnail.None;
    }

    public static AuthThumbnail? Collapse(this IEnumerable<QueryAllowed> values)
    {
        QueryAllowed? acum = null;
        foreach (var item in values)
        {
            if (acum == null)
                acum = item;
            else if (acum.Value != item)
                return AuthThumbnail.Mix;
        }

        if (acum == null)
            return null;

        return
           acum.Value == QueryAllowed.None ? AuthThumbnail.None :
           acum.Value == QueryAllowed.EmbeddedOnly ? AuthThumbnail.Mix : AuthThumbnail.All;
    }

    public static AuthThumbnail? Collapse(this IEnumerable<OperationAllowed> values)
    {
        OperationAllowed? acum = null;
        foreach (var item in values)
        {
            if (acum == null)
                acum = item;
            else if (acum.Value != item)
                return AuthThumbnail.Mix;
        }

        if (acum == null)
            return null;

        return
           acum.Value == OperationAllowed.None ? AuthThumbnail.None :
           acum.Value == OperationAllowed.DBOnly ? AuthThumbnail.Mix : AuthThumbnail.All;
    }

    public static AuthThumbnail? Collapse(this IEnumerable<PropertyAllowed> values)
    {
        PropertyAllowed? acum = null;
        foreach (var item in values)
        {
            if (acum == null)
                acum = item;
            else if (acum.Value != item || acum.Value == PropertyAllowed.Read)
                return AuthThumbnail.Mix;
        }

        if (acum == null)
            return null;

        return
            acum.Value == PropertyAllowed.None ? AuthThumbnail.None :
            acum.Value == PropertyAllowed.Read ? AuthThumbnail.Mix : AuthThumbnail.All;

    }
}

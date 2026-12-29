using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Collections.ObjectModel;
using System.Data;
using System.Xml.Linq;

namespace Signum.Authorization.Rules;

class TypeCache : AuthCache<RuleTypeEntity, TypeAllowedRule, TypeEntity, Type, WithConditions<TypeAllowed>, WithConditionsModel<TypeAllowed>>
{
    public TypeCache(SchemaBuilder sb) : base(sb, invalidateWithTypes: true)
    {
    }

    protected override Expression<Func<TypeEntity, TypeEntity, bool>> IsEqual => (t1, t2) => t1.Is(t2);

    protected override Type ToKey(TypeEntity resource) => resource.ToType();
    protected override TypeEntity ToEntity(Type key) => key.ToTypeEntity();

    protected override WithConditions<TypeAllowed> GetRuleAllowed(RuleTypeEntity rule) => new WithConditions<TypeAllowed>(rule.Fallback, rule.ConditionRules.Select(c =>
    {
        if (c.Conditions.Count == 0)
            throw new InvalidOperationException($"{nameof(RuleTypeConditionEntity)} {c.Id} of '{rule}' has no type conditions. Delete it and import the AuthRules again.");

        return new ConditionRule<TypeAllowed>(c.Conditions.ToFrozenSet(), c.Allowed);
    }).ToReadOnly());

    protected override RuleTypeEntity SetRuleAllowed(RuleTypeEntity rule, WithConditions<TypeAllowed> allowed)
    {
        rule.Fallback = allowed.Fallback;
        var oldConditions = rule.ConditionRules.Select(a => new ConditionRule<TypeAllowed>(a.Conditions.ToFrozenSet(), a.Allowed)).ToReadOnly();

        if (!oldConditions.SequenceEqual(allowed.ConditionRules) || rule.ConditionRules.Where((c, i) => c.Order != i).Any())
            rule.ConditionRules = allowed.ConditionRules.Select(a => new RuleTypeConditionEntity
            {
                Allowed = a.Allowed,
                Conditions = a.TypeConditions.ToMList()
            }).ToMList();

        return rule;
    }

    protected override WithConditions<TypeAllowed> ToAllowed(WithConditionsModel<TypeAllowed> allowedModel) => allowedModel.ToImmutable();
    protected override WithConditionsModel<TypeAllowed> ToAllowedModel(WithConditions<TypeAllowed> allowed) => allowed.ToModel();

    protected override TypeAllowedRule ToAllowedRule(TypeEntity resource, RoleAllowedCache ruleCache)
    {
        var r =  base.ToAllowedRule(resource, ruleCache);

        Type type = r.Resource.ToType();

        if (OperationAuthLogic.IsStarted)
            r.Operations = OperationAuthLogic.GetAllowedThumbnail(ruleCache.Role, type, r.Allowed.ToImmutable());

        if (PropertyAuthLogic.IsStarted)
            r.Properties = PropertyAuthLogic.GetAllowedThumbnail(ruleCache.Role, type, r.Allowed.ToImmutable());

        if (QueryAuthLogic.IsStarted)
            r.Queries = QueryAuthLogic.GetAllowedThumbnail(ruleCache.Role, type);

        r.AvailableConditions = TypeConditionLogic.ConditionsFor(type).ToList();

        return r;
    }
    protected override WithConditions<TypeAllowed> Merge(Type key, Lite<RoleEntity> role, IEnumerable<KeyValuePair<Lite<RoleEntity>, WithConditions<TypeAllowed>>> baseValues)
    {
        return MergeTypeRules(AuthLogic.GetMergeStrategy(role), baseValues.Select(kvp => kvp.Value));
    }

    /// <summary>The rule of a role for a type, from the rules of the roles it inherits from. Without database, so it can be unit tested.</summary>
    internal static WithConditions<TypeAllowed> MergeTypeRules(MergeStrategy strategy, IEnumerable<WithConditions<TypeAllowed>> baseValues)
    {
        var values = baseValues.Select(value =>
        {
            //var hasPrima = TypeAuthLogic.HasTypeConditionInOperations(role, key) ||
            //     TypeAuthLogic.HasTypeConditionInProperties(role, key);
            var hasPrima = !value.IsSimplest(); //Heuristic without using cyclic dependency between operations (or properties) and types

            return value.WithPrima(hasPrima);

        }).ToList();

        var result = strategy == MergeStrategy.Union ? 
            TypeConditionMerger.MergeBase(strategy, values, MaxTypeAllowed, TypeAllowed.Write, TypeAllowed.None):
            TypeConditionMerger.MergeBase(strategy, values, MinTypeAllowed, TypeAllowed.None, TypeAllowed.Write);

        return result.RemovePrima();
    }


    // TypeAllowed holds two levels, database and user interface. They are merged each on its own: comparing the
    // number of the enum is not the same, DBWriteUINone is above Read as a number but below it in the user interface.

    internal static TypeAllowed MinTypeAllowed(IEnumerable<TypeAllowed> collection)
    {
        var db = TypeAllowedBasic.Write;
        var ui = TypeAllowedBasic.Write;

        foreach (var item in collection)
        {
            if (item.GetDB() < db)
                db = item.GetDB();

            if (item.GetUI() < ui)
                ui = item.GetUI();

            if (db == TypeAllowedBasic.None) //The user interface is never above the database
                return TypeAllowed.None;
        }

        return TypeAllowedExtensions.Create(db, ui);
    }

    internal static TypeAllowed MaxTypeAllowed(IEnumerable<TypeAllowed> collection)
    {
        var db = TypeAllowedBasic.None;
        var ui = TypeAllowedBasic.None;

        foreach (var item in collection)
        {
            if (item.GetDB() > db)
                db = item.GetDB();

            if (item.GetUI() > ui)
                ui = item.GetUI();

            if (ui == TypeAllowedBasic.Write) //The database is never below the user interface
                return TypeAllowed.Write;
        }

        return TypeAllowedExtensions.Create(db, ui);
    }

    protected override Func<Type, WithConditions<TypeAllowed>> GetDefaultValue(Lite<RoleEntity> role)
    {
        var allowed = AuthLogic.GetDefaultAllowed(role) ? TypeAllowed.Write : TypeAllowed.None;

        return type =>
        {
            if (type.IsEnumEntity())
                return WithConditions<TypeAllowed>.Simple(TypeAllowed.Read);

            return WithConditions<TypeAllowed>.Simple(allowed);
        };
    }



    public override XElement ExportXml(bool exportAll)
    {
        return ExportXmlInternal("Types", "Type",
            resourceToString: TypeLogic.GetCleanName,
            allowedToXml: taac => [
                new XAttribute("Allowed", taac.Fallback.ToString()),
                taac.ConditionRules.Select(c => new XElement("Condition",
                   new XAttribute("Name", c.TypeConditions.ToString(", ")),
                   new XAttribute("Allowed", c.Allowed.ToString())))
                ],
            allKeys: exportAll ? TypeLogic.TypeToEntity.Keys.ToList() : null);
    }

    internal static readonly string typeReplacementKey = "AuthRules:" + typeof(TypeEntity).Name;
    internal static readonly string typeConditionReplacementKey = "AuthRules:" + typeof(TypeConditionSymbol).Name;

    public override IChangeTable? ImportXml(XElement root, Dictionary<string, Lite<RoleEntity>> roles, Replacements replacements)
    {
        var current = Database.RetrieveAll<RuleTypeEntity>().GroupToDictionary(a => a.Role);
        var xRoles = (root.Element("Types")?.Elements("Role")).EmptyIfNull();
        var should = xRoles.ToDictionary(x => roles.GetOrThrow(x.Attribute("Name")!.Value));

        Table table = Schema.Current.Table(typeof(RuleTypeEntity));
        Table conditionTable = Schema.Current.Table(typeof(RuleTypeConditionEntity));

        replacements.AskForReplacements(
            xRoles.SelectMany(x => x.Elements("Type")).Select(x => x.Attribute("Resource")!.Value).ToHashSet(),
            TypeLogic.NameToType.Where(a => !a.Value.IsEnumEntity()).Select(a => a.Key).ToHashSet(), typeReplacementKey);

        replacements.AskForReplacements(
            xRoles.SelectMany(x => x.Elements("Type")).SelectMany(t => t.Elements("Condition")).SelectMany(x => x.Attribute("Name")!.Value.SplitNoEmpty(",").Select(a => a.Trim()).ToList()).ToHashSet(),
            SymbolLogic<TypeConditionSymbol>.AllUniqueKeys(),
            typeConditionReplacementKey);

        return ImportXmlInternal(root, "Types", "Type", roles,
            toResource: s =>
            {
                Type? type = TypeLogic.NameToType.TryGetC(replacements.Apply(typeReplacementKey, s));

                if (type == null)
                    return null;

                return TypeLogic.TypeToEntity.GetOrThrow(type);
            },
            parseAllowed: (e, resource) =>
            {
                var type = resource.ToType();

                var fallback = e.Attribute("Allowed")!.Value.ToEnum<TypeAllowed>();

                var conditionRules = (from xc in e.Elements("Condition")
                                      let tcs = xc.Attribute("Name")!.Value.SplitNoEmpty(",")
                                      .Select(s => SymbolLogic<TypeConditionSymbol>.TryToSymbol(replacements.Apply(typeConditionReplacementKey, s.Trim())))
                                      .NotNull()
                                      .Where(tc => TypeConditionLogic.IsDefined(type, tc) || 
                                            (replacements.Interactive? !SafeConsole.Ask($"Type condition {tc} is not defined for {type}. Remove it?"): 
                                                throw new Exception($"Type condition {tc} is not defined for {type}. Import AuthRules interactively.")))
                                      .ToFrozenSet()
                                      where tcs.Count > 0
                                      select new ConditionRule<TypeAllowed>(typeConditions: tcs, allowed: xc.Attribute("Allowed")!.Value.ToEnum<TypeAllowed>()))
                                      .ToReadOnly();

                return new WithConditions<TypeAllowed>(fallback: fallback, conditionRules: conditionRules);
            },
            bulkInsertAction: rules =>
            {
                //Role and Resource are unique together, so the ids come back and the condition rules can point at them
                rules.BulkInsertQueryIdsIfAny(a => new { Role = a.Role.Id, Resource = a.Resource.Id });

                //Their own Conditions MList needs their ids in turn, and RuleType and Order are unique together
                rules.SelectMany(r => r.ConditionRules.Select((c, i) =>
                {
                    c.RuleType = r.ToLite();
                    c.Order = i;
                    return c;
                })).ToList().BulkInsertQueryIdsIfAny(a => new { RuleType = a.RuleType.Id, a.Order });
            });
    }

    protected override string AllowedComment(WithConditions<TypeAllowed> allowed)
    {
        if(allowed.ConditionRules.Count == 0)
        return allowed.Fallback.ToString();

        return $"{allowed.Fallback} + {allowed.ConditionRules.Count} conditions";
    }
}

public readonly record struct TypeAllowedPrima(TypeAllowed Allowed, string? Prima);


internal static class TypeConditionMerger
{
    // Used to differentiate type conditions that should be preserved because there could be overrides in properties or operations.

    public static WithConditions<TypeAllowedPrima> WithPrima(this WithConditions<TypeAllowed> tac, bool hasPrima)
    {
        if (!hasPrima)
            return new WithConditions<TypeAllowedPrima>(
                        new TypeAllowedPrima(tac.Fallback, null),
                        tac.ConditionRules.Select((cr, i) => new ConditionRule<TypeAllowedPrima>(cr.TypeConditions, new TypeAllowedPrima(cr.Allowed, null))).ToReadOnly());

        return new WithConditions<TypeAllowedPrima>(
               new TypeAllowedPrima(tac.Fallback, null),
               tac.ConditionRules.Select((cr, i) => new ConditionRule<TypeAllowedPrima>(cr.TypeConditions, new TypeAllowedPrima(cr.Allowed, cr.TypeConditionsHash().ToString()))).ToReadOnly());
    }

    public static WithConditions<TypeAllowed> RemovePrima(this WithConditions<TypeAllowedPrima> tac) => tac.MapWithConditions(a => a.Allowed);

    static ConcurrentDictionary<(MergeStrategy strategy, StructureList<WithConditions<TypeAllowedPrima>> tuple), WithConditions<TypeAllowedPrima>> cache = new();

    public static WithConditions<TypeAllowedPrima> MergeBase(MergeStrategy mergeStrage, List<WithConditions<TypeAllowedPrima>> baseRules, Func<IEnumerable<TypeAllowed>, TypeAllowed> maxMerge, TypeAllowed max, TypeAllowed min)
    {
        return cache.GetOrAdd((mergeStrage, new StructureList<WithConditions<TypeAllowedPrima>>(baseRules)), tuple => MergeBaseImplementations(baseRules, maxMerge, max, min));
    }

    internal static WithConditions<TypeAllowedPrima> MergeBaseImplementations(List<WithConditions<TypeAllowedPrima>> baseRules, Func<IEnumerable<TypeAllowed>, TypeAllowed> maxMerge, TypeAllowed max, TypeAllowed min)
    {
        WithConditions<TypeAllowedPrima>? only = baseRules.Only();
        if (only != null)
            return only;

        WithConditions<TypeAllowedPrima>? onlyNotMin = baseRules.Where(ta => !(ta.ConditionRules.IsEmpty() && ta.Fallback.Allowed == min)).Only();
        if (onlyNotMin != null)
            return onlyNotMin;


        if (baseRules.All(tac => tac.ConditionRules.Count == 0))
            return WithConditions<TypeAllowed>.Simple(maxMerge(baseRules.Select(tap => tap.Fallback.Allowed))).WithPrima(false);

        var conditions = baseRules.SelectMany(ta => ta.ConditionRules)
            .SelectMany(rule => rule.TypeConditions)
            .Distinct()
            .OrderBy(tc => tc.ToString())
            .ToList();

        if (conditions.Count > 31)
            throw new InvalidOperationException("You can not merge more than 31 type conditions");

        var conditionDictionary = conditions.Select((tc, i) => KeyValuePair.Create(tc, 1 << i)).ToDictionaryEx();

        int numCells = 1 << conditionDictionary.Count;

        var matrixes = baseRules.Select(tac => GetMatrix(tac, numCells, conditionDictionary)).ToList();

        var maxMatrix = 0.To(numCells).Select(i =>
        {
            var values = matrixes.Select(m => m[i]);

            return new TypeAllowedPrima(maxMerge(values.Select(a=>a.Allowed)), values.ToString(a => a.Prima ?? "", "-"));
        }).ToArray();

        return GetRules(maxMatrix, numCells, conditionDictionary);
    }


    static ConcurrentDictionary<WithConditions<TypeAllowed>, bool> IsSimplestCache = new ConcurrentDictionary<WithConditions<TypeAllowed>, bool>();

    public static bool IsSimplest(this WithConditions<TypeAllowed> taac)
    {
        return IsSimplestCache.GetOrAdd(taac, taac =>
        {
            var conditions = taac.ConditionRules
            .SelectMany(cr => cr.TypeConditions)
            .Distinct()
            .OrderBy(tc => tc.ToString())
            .ToList();

            if (conditions.Count > 31)
                throw new InvalidOperationException("You can not merge more than 31 type conditions");

            var conditionDictionary = conditions.Select((tc, i) => KeyValuePair.Create(tc, 1 << i)).ToDictionaryEx();

            int numCells = 1 << conditionDictionary.Count;

            var matrix = GetMatrix(taac, numCells, conditionDictionary);

            var rule = GetRules(matrix, numCells, conditionDictionary);

            return rule.Equals(taac);
        });
    }



    static TA[] GetMatrix<TA>(WithConditions<TA> tac, int numCells, Dictionary<TypeConditionSymbol, int> conditionDictionary)
        where TA : struct
    {
        var matrix = 0.To(numCells).Select(TypeAllowed => tac.Fallback).ToArray();

        foreach (var rule in tac.ConditionRules)
        {
            var mask = rule.TypeConditions.Select(tc => conditionDictionary.GetOrThrow(tc)).Aggregate((TypeAllowed, b) => TypeAllowed | b);

            for (int i = 0; i < numCells; i++)
            {
                if ((i & mask) == mask)
                {
                    matrix[i] = rule.Allowed;
                }
            }
        }

        return matrix;
    }

    static WithConditions<TA> GetRules<TA>(TA[] matrix, int numCells, Dictionary<TypeConditionSymbol, int> conditionDictionary)
        where TA: struct
    {
        var array = matrix.Select(ta => (TA?)ta).ToArray();

        var conditionRules = new List<ConditionRule<TA>>();

        var availableTypeConditions = conditionDictionary.Keys.ToList();

        while (true)
        {
            { //0 Conditions
                var ta = OnlyOneValue(0);

                if (ta != null)
                    return new WithConditions<TA>(ta.Value, conditionRules.AsEnumerable().Reverse().ToReadOnly());
            }

            { //1 Condition
                foreach (var tc in availableTypeConditions)
                {
                    var mask = conditionDictionary[tc];

                    var ta = OnlyOneValue(mask);

                    if (ta.HasValue)
                    {
                        conditionRules.Add(new ConditionRule<TA>(new[] { tc }.ToFrozenSet(), ta.Value));
                        availableTypeConditions.Remove(tc);

                        ClearArray(mask);

                        goto next;
                    }
                }

            }

            //>= 2 Conditions
            for (int numConditions = 2; numConditions <= availableTypeConditions.Count; numConditions++)
            {
                foreach (var mask in GetMasksOf(numConditions, availableTypeConditions))
                {
                    var ta = OnlyOneValue(mask);

                    if (ta.HasValue)
                    {
                        conditionRules.Add(new ConditionRule<TA>(availableTypeConditions.Where(tc => (conditionDictionary[tc] & mask) == conditionDictionary[tc]).ToFrozenSet(), ta.Value));

                        ClearArray(mask);

                        goto next;
                    }
                }
            }

        next: continue;
        }


        TA? OnlyOneValue(int mask)
        {
            TA? currentValue = null;

            for (int i = 0; i < numCells; i++)
            {
                if ((i & mask) == mask)
                {
                    var v = array![i];
                    if (v != null)
                    {
                        if (currentValue == null)
                            currentValue = v;
                        else if (!currentValue.Equals(v))
                            return null;
                    }
                }
            }

            return currentValue;
        }

        void ClearArray(int mask)
        {
            for (int i = 0; i < numCells; i++)
            {
                if ((i & mask) == mask)
                {
                    array![i] = null;
                }
            }
        }


        IEnumerable<int> GetMasksOf(int numConditions, List<TypeConditionSymbol> availableTypeConditions, int skip = 0)
        {
            if (numConditions == 1)
            {
                for (int i = skip; i < availableTypeConditions.Count; i++)
                {
                    yield return conditionDictionary[availableTypeConditions[i]];
                }
            }
            else
            {
                for (int i = skip; i < availableTypeConditions.Count; i++)
                {
                    var val = conditionDictionary[availableTypeConditions[i]];

                    foreach (var item in GetMasksOf(numConditions - 1, availableTypeConditions, skip + 1))
                    {
                        yield return item | val;
                    }
                }
            }
        }
    }
}


public class StructureList<T> : ReadOnlyCollection<T>
{
    public StructureList(IList<T> list) : base(list) { }

    public override bool Equals(object? obj)
    {
        if (obj is StructureList<T> otherList)
        {
            // Check if both lists have the same count and contents in the same order
            return this.Count == otherList.Count && this.SequenceEqual(otherList);
        }
        return false;
    }

    public override int GetHashCode()
    {
        // Aggregate the hash codes of all elements in the list
        unchecked
        {
            int hash = 17;
            foreach (var item in this)
            {
                hash = hash * 31 + (item?.GetHashCode() ?? 0);
            }
            return hash;
        }
    }
}

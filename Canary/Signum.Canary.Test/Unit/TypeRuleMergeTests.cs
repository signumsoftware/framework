using Signum.Authorization;
using Signum.Authorization.Rules;
using System.Collections.Frozen;

namespace Signum.Canary.Test.Unit;

/// <summary>
/// The rule that a role gets for a type when it inherits from several roles (TypeCache.MergeTypeRules).
/// Pure logic: no host and no database.
///
/// The specification used here does not look at how the merge is done: a rule is a function from "which type
/// conditions are true for the entity" to a level (the last rule that applies wins). The merged rule has to give,
/// for EVERY combination of conditions, the best level of the inherited roles (Union) or the worst (Intersection).
/// </summary>
public class TypeRuleMergeTests
{
    static readonly TypeConditionSymbol A = CanaryTypeCondition.Active;
    static readonly TypeConditionSymbol B = CanaryTypeCondition.Sent;
    static readonly TypeConditionSymbol C = CanaryTypeCondition.UserEntities;

    static WithConditions<TypeAllowed> Rule(TypeAllowed fallback, params (TypeConditionSymbol[] conditions, TypeAllowed allowed)[] rules) =>
        new(fallback, rules.Select(r => new ConditionRule<TypeAllowed>(r.conditions.ToFrozenSet(), r.allowed)).ToReadOnly());

    static (TypeConditionSymbol[] conditions, TypeAllowed allowed) When(TypeAllowed allowed, params TypeConditionSymbol[] conditions) => (conditions, allowed);

    static WithConditions<TypeAllowed> Merge(MergeStrategy strategy, params WithConditions<TypeAllowed>[] rules) =>
        TypeCache.MergeTypeRules(strategy, rules);

    /// <summary>The level of an entity for which exactly these type conditions are true: the last rule that applies wins.</summary>
    static TypeAllowed Evaluate(WithConditions<TypeAllowed> rule, IReadOnlySet<TypeConditionSymbol> trueConditions)
    {
        foreach (var cr in rule.ConditionRules.Reverse())
            if (cr.TypeConditions.All(trueConditions.Contains))
                return cr.Allowed;

        return rule.Fallback;
    }

    static IEnumerable<HashSet<TypeConditionSymbol>> Combinations(params TypeConditionSymbol[] conditions) =>
        Enumerable.Range(0, 1 << conditions.Length).Select(mask => conditions.Where((c, i) => (mask & (1 << i)) != 0).ToHashSet());

    //Database and user interface are two independent levels, the specification treats them so
    static TypeAllowed Best(IEnumerable<TypeAllowed> values) => Combine(values.Max(a => a.GetDB()), values.Max(a => a.GetUI()));
    static TypeAllowed Worst(IEnumerable<TypeAllowed> values) => Combine(values.Min(a => a.GetDB()), values.Min(a => a.GetUI()));
    static TypeAllowed Combine(TypeAllowedBasic db, TypeAllowedBasic ui) => (TypeAllowed)(((int)db << 2) | (int)ui);

    static TypeAllowed Expected(MergeStrategy strategy, IEnumerable<TypeAllowed> values) =>
        strategy == MergeStrategy.Union ? Best(values) : Worst(values);

    static void AssertMerge(MergeStrategy strategy, TypeConditionSymbol[] conditions, params WithConditions<TypeAllowed>[] rules)
    {
        var merged = Merge(strategy, rules);

        foreach (var combination in Combinations(conditions))
        {
            var expected = Expected(strategy, rules.Select(r => Evaluate(r, combination)));
            var actual = Evaluate(merged, combination);

            Assert.True(expected == actual,
                $"{strategy} of\n{rules.ToString(Show, "\n")}\nis\n{Show(merged)}\n" +
                $"For an entity with [{combination.ToString(c => c.Key.After('.'), ", ")}] true: expected {expected}, the merged rule gives {actual}");
        }
    }

    static string Show(WithConditions<TypeAllowed> rule) =>
        "  " + rule.Fallback + rule.ConditionRules.ToString(cr => $" | {cr.TypeConditions.OrderBy(c => c.Key).ToString(c => c.Key.After('.'), "+")} -> {cr.Allowed}", "");

    static readonly MergeStrategy[] strategies = [MergeStrategy.Union, MergeStrategy.Intersection];

    public static TheoryData<MergeStrategy> Strategies() => new(strategies);

    // ---------------------------------------------------------------- Levels

    /// <summary>
    /// Two roles without conditions: every pair of levels. The database level and the user interface level are merged
    /// each on its own: Read (DB Read, UI Read) with DBWriteUINone (DB Write, UI None) is DBWriteUIRead in a Union
    /// and DBReadUINone in an Intersection.
    /// </summary>
    [Theory, MemberData(nameof(Strategies))]
    public void LevelsWithoutConditions(MergeStrategy strategy)
    {
        var problems = new List<string>();

        foreach (var one in Enum.GetValues<TypeAllowed>())
            foreach (var two in Enum.GetValues<TypeAllowed>())
            {
                var merged = Merge(strategy, Rule(one), Rule(two));
                var expected = Expected(strategy, [one, two]);

                if (merged.ConditionRules.Count != 0 || merged.Fallback != expected)
                    problems.Add($"{strategy}({one}, {two}): expected {expected}, got {Show(merged).Trim()}");
            }

        Assert.True(problems.Count == 0, "\n" + problems.ToString("\n"));
    }

    // ---------------------------------------------------------------- Trivial cases

    [Theory, MemberData(nameof(Strategies))]
    public void OneRoleIsItself(MergeStrategy strategy)
    {
        var rule = Rule(TypeAllowed.None, When(TypeAllowed.Read, A), When(TypeAllowed.Write, A, B));

        Assert.Equal(rule, Merge(strategy, rule));
    }

    [Theory, MemberData(nameof(Strategies))]
    public void SameRoleTwiceIsItself(MergeStrategy strategy)
    {
        var rule = Rule(TypeAllowed.None, When(TypeAllowed.Read, A), When(TypeAllowed.Write, B));

        AssertMerge(strategy, [A, B], rule, rule);
    }

    /// <summary>A role that gives nothing (Union) or everything (Intersection) does not change the other one, also not its shape.</summary>
    [Fact]
    public void NeutralRoleChangesNothing()
    {
        var rule = Rule(TypeAllowed.None, When(TypeAllowed.Read, A), When(TypeAllowed.Write, A, B));

        Assert.Equal(rule, Merge(MergeStrategy.Union, rule, Rule(TypeAllowed.None)));
        Assert.Equal(rule, Merge(MergeStrategy.Union, Rule(TypeAllowed.None), rule));
        Assert.Equal(rule, Merge(MergeStrategy.Intersection, rule, Rule(TypeAllowed.Write)));
        Assert.Equal(rule, Merge(MergeStrategy.Intersection, Rule(TypeAllowed.Write), rule));
    }

    // ---------------------------------------------------------------- Examples with the expected rule written down

    /// <summary>"Mine" from one role and "sent" from another: the user sees what is his or is sent.</summary>
    [Fact]
    public void Union_TwoConditions()
    {
        var merged = Merge(MergeStrategy.Union,
            Rule(TypeAllowed.None, When(TypeAllowed.Read, A)),
            Rule(TypeAllowed.None, When(TypeAllowed.Read, B)));

        Assert.Equal(TypeAllowed.None, merged.Fallback);
        Assert.Equal(2, merged.ConditionRules.Count);
        Assert.All(merged.ConditionRules, cr => Assert.Equal(TypeAllowed.Read, cr.Allowed));
        Assert.Equal(new[] { A, B }.ToHashSet(), merged.ConditionRules.Select(cr => cr.TypeConditions.Single()).ToHashSet());
    }

    /// <summary>One role reads everything, the other writes what is "mine".</summary>
    [Fact]
    public void Union_ReadEverythingAndWriteMine()
    {
        var merged = Merge(MergeStrategy.Union,
            Rule(TypeAllowed.Read),
            Rule(TypeAllowed.None, When(TypeAllowed.Write, A)));

        Assert.Equal(Rule(TypeAllowed.Read, When(TypeAllowed.Write, A)), merged);
    }

    /// <summary>Both roles have to agree: only what is "mine" AND "sent" is visible.</summary>
    [Fact]
    public void Intersection_TwoConditions()
    {
        var merged = Merge(MergeStrategy.Intersection,
            Rule(TypeAllowed.None, When(TypeAllowed.Read, A)),
            Rule(TypeAllowed.None, When(TypeAllowed.Read, B)));

        Assert.Equal(Rule(TypeAllowed.None, When(TypeAllowed.Read, A, B)), merged);
    }

    /// <summary>The same condition with different levels in each role.</summary>
    [Fact]
    public void SameConditionDifferentLevels()
    {
        var read = Rule(TypeAllowed.None, When(TypeAllowed.Read, A));
        var write = Rule(TypeAllowed.None, When(TypeAllowed.Write, A));

        Assert.Equal(write, Merge(MergeStrategy.Union, read, write));
        Assert.Equal(read, Merge(MergeStrategy.Intersection, read, write));
    }

    /// <summary>A later rule that takes away what an earlier one gave ("mine", but not when "sent").</summary>
    [Theory, MemberData(nameof(Strategies))]
    public void RuleThatTakesAway(MergeStrategy strategy)
    {
        AssertMerge(strategy, [A, B, C],
            Rule(TypeAllowed.None, When(TypeAllowed.Write, A), When(TypeAllowed.None, B)),
            Rule(TypeAllowed.None, When(TypeAllowed.Read, C)));
    }

    // ---------------------------------------------------------------- Every pair of small rules

    /// <summary>Every rule with up to two condition rules over two type conditions.</summary>
    static List<WithConditions<TypeAllowed>> SmallRules(TypeAllowed[] levels)
    {
        TypeConditionSymbol[][] conditionSets = [[A], [B], [A, B]];

        var conditionRules = (from cs in conditionSets from level in levels select (cs, level)).ToList();

        var result = new List<WithConditions<TypeAllowed>>();
        foreach (var fallback in levels)
        {
            result.Add(Rule(fallback));

            foreach (var first in conditionRules)
            {
                result.Add(Rule(fallback, first));

                foreach (var second in conditionRules)
                    result.Add(Rule(fallback, first, second));
            }
        }
        return result;
    }

    /// <summary>Every pair of small rules with the levels None, Read and Write: 74 529 pairs, four combinations of conditions each.</summary>
    [Theory, MemberData(nameof(Strategies))]
    public void EveryPairOfSmallRules(MergeStrategy strategy)
    {
        var rules = SmallRules([TypeAllowed.None, TypeAllowed.Read, TypeAllowed.Write]);

        foreach (var one in rules)
            foreach (var two in rules)
                AssertMerge(strategy, [A, B], one, two);
    }

    /// <summary>The same with the levels that are different for database and user interface.</summary>
    [Theory, MemberData(nameof(Strategies))]
    public void EveryPairOfSmallRules_DatabaseAndUserInterfaceLevels(MergeStrategy strategy)
    {
        var rules = SmallRules([TypeAllowed.None, TypeAllowed.DBReadUINone, TypeAllowed.DBWriteUIRead]);

        foreach (var one in rules)
            foreach (var two in rules)
                AssertMerge(strategy, [A, B], one, two);
    }

    /// <summary>Three roles and three type conditions, a fixed random sample.</summary>
    [Theory, MemberData(nameof(Strategies))]
    public void ThreeRolesThreeConditions(MergeStrategy strategy)
    {
        var random = new Random(20261229);
        TypeAllowed[] levels = [TypeAllowed.None, TypeAllowed.Read, TypeAllowed.Write];
        TypeConditionSymbol[] conditions = [A, B, C];

        WithConditions<TypeAllowed> RandomRule() => Rule(levels[random.Next(3)],
            Enumerable.Range(0, random.Next(4)).Select(_ =>
            {
                var mask = random.Next(1, 8);
                return When(levels[random.Next(3)], conditions.Where((c, i) => (mask & (1 << i)) != 0).ToArray());
            }).ToArray());

        for (int i = 0; i < 5000; i++)
            AssertMerge(strategy, conditions, RandomRule(), RandomRule(), RandomRule());
    }

    // ---------------------------------------------------------------- Shape

    /// <summary>
    /// A rule like "Read, and Read when A" looks redundant, but it is how a role says that a property or an operation
    /// depends on A (their rules need the same conditions as the type rule). The merge has to keep the condition.
    /// </summary>
    [Theory, MemberData(nameof(Strategies))]
    public void ConditionsThatLookRedundantAreKept(MergeStrategy strategy)
    {
        var withA = Rule(TypeAllowed.Read, When(TypeAllowed.Read, A));
        var withB = Rule(TypeAllowed.Read, When(TypeAllowed.Read, B));

        var merged = Merge(strategy, withA, withB);

        AssertMerge(strategy, [A, B], withA, withB);

        var kept = merged.ConditionRules.SelectMany(cr => cr.TypeConditions).ToHashSet();
        Assert.True(kept.Contains(A) && kept.Contains(B), "The merged rule lost a condition: " + Show(merged));
    }
}

using Signum.Cache;
using Signum.Canary.GridA;
using Signum.Canary.GridB;
using System.Collections.Frozen;

namespace Signum.Canary;

public record CanaryTypeInfo(Type Type, bool Cached, IReadOnlyList<string> Fields)
{
    public string CleanName => CanaryMarker.CleanName(Type);
}

public static class CanaryLogic
{
    /// <summary>Every type that holds markers, in registration order. Used by the loader and by the tests.</summary>
    public static List<CanaryTypeInfo> Types = new List<CanaryTypeInfo>();

    public static ResetLazy<FrozenDictionary<Lite<TenantEntity>, FrozenSet<Lite<UserEntity>>>> MembersByTenant = null!;

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        sb.Include<TenantEntity>()
            .WithSave(TenantOperation.Save)
            .WithQuery(() => t => new
            {
                Entity = t,
                t.Id,
                t.Name,
            });

        MembersByTenant = sb.GlobalLazy(() =>
        {
            using (AuthLogic.Disable())
                return Database.Query<TenantEntity>().ToList().ToFrozenDictionary(t => t.ToLite(), t => t.Members.ToFrozenSet());
        }, new InvalidateWith(typeof(TenantEntity)));

        GridALogic.Start(sb);
        GridBLogic.Start(sb);
    }

    /// <summary>
    /// Includes a canary type with its default query, Save operation and the three type conditions.
    /// Later grids add their types with the same call, so loader and tests pick them up from <see cref="Types"/>.
    /// </summary>
    public static FluentInclude<T> Register<T>(SchemaBuilder sb, ExecuteSymbol<T> save, bool cached, string[]? extraFields = null)
        where T : CanaryEntity
    {
        var fi = sb.Include<T>()
            .WithSave(save)
            .WithQuery(() => e => new
            {
                Entity = e,
                e.Id,
                e.Name,
                e.Secret,
                e.Owner,
                e.Tenant,
                e.Published,
            });

        if (cached)
            fi.WithCache();

        TypeConditionLogic.RegisterCompile<T>(CanaryCondition.Mine, e => e.Owner.Is(UserEntity.Current));
        TypeConditionLogic.RegisterCompile<T>(CanaryCondition.Published, e => e.Published);

        if (cached)
        {
            //CacheLogic refuses to start if a cached type has a condition without in-memory version
            TypeConditionLogic.Register<T>(CanaryCondition.MyTenant,
                e => e.Tenant.Entity.Members.Contains(UserEntity.Current),
                e => MembersByTenant.Value.TryGetC(e.Tenant)?.Contains(UserEntity.Current) == true);
        }
        else
        {
            //SQL only: in memory the condition can only be answered by going back to the database
            TypeConditionLogic.Register<T>(CanaryCondition.MyTenant,
                e => e.Tenant.Entity.Members.Contains(UserEntity.Current));
        }

        Types.Add(new CanaryTypeInfo(typeof(T), cached, [nameof(CanaryEntity.Name), nameof(CanaryEntity.Secret), .. extraFields ?? []]));

        return fi;
    }
}

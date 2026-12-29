using Signum.Canary.GridA;
using Signum.Canary.GridB;
using Signum.Files;
using System.Collections.Frozen;

namespace Signum.Canary;

/// <summary>
/// The authorization rules of the Canary application, one line per type and role.
/// The expectation table of the tests is written by hand from the same grid, it does not read these rules.
/// </summary>
public static class CanaryRules
{
    public static void Load()
    {
        var reader = AuthLogic.GetRole(CanaryRoles.Reader);
        var writer = AuthLogic.GetRole(CanaryRoles.Writer);

        //Nobody and Operator: Union without rules, everything is None
        //Admin: Intersection without rules, everything is allowed

        //Like in a normal application, properties, queries and operations follow the type rules unless a rule says otherwise.
        //Without it a Union role without parents sees no property and no query, and every test would pass for the wrong reason.
        foreach (var role in new[] { reader, writer })
        {
            PermissionAuthLogic.Manual.SetAllowed(role, BasicPermission.AutomaticUpgradeOfProperties, true);
            PermissionAuthLogic.Manual.SetAllowed(role, BasicPermission.AutomaticUpgradeOfQueries, true);
            PermissionAuthLogic.Manual.SetAllowed(role, BasicPermission.AutomaticUpgradeOfOperations, true);

            //Any role that works with files can read the file types. Without it a download is refused because of the file type, not because of the entity.
            Type<FileTypeSymbol>(role, TypeAllowed.Read);
        }

        // Grid A (Reader)
        Type<ReadEntity>(reader, TypeAllowed.Read);
        Type<ReadCachedEntity>(reader, TypeAllowed.Read);

        Type<DBReadUINoneEntity>(reader, TypeAllowed.DBReadUINone);
        Type<DBReadUINoneCachedEntity>(reader, TypeAllowed.DBReadUINone);

        Type<NoneMineReadEntity>(reader, TypeAllowed.None, (CanaryCondition.Mine, TypeAllowed.Read));
        Type<NoneMineReadCachedEntity>(reader, TypeAllowed.None, (CanaryCondition.Mine, TypeAllowed.Read));

        Type<NoneMyTenantReadEntity>(reader, TypeAllowed.None, (CanaryCondition.MyTenant, TypeAllowed.Read));
        Type<NoneMyTenantReadCachedEntity>(reader, TypeAllowed.None, (CanaryCondition.MyTenant, TypeAllowed.Read));

        // Grid B (Reader)
        Type<BigTextEntity>(reader, TypeAllowed.DBWriteUINone);

        Type<SecretToStringEntity>(reader, TypeAllowed.Read);
        Property(reader, (SecretToStringEntity e) => e.Secret, PropertyAllowed.None);

        // Writer: positive control
        foreach (var t in CanaryLogic.Types)
            TypeAuthLogic.Manual.SetAllowed(writer, t.Type, WithConditions<TypeAllowed>.Simple(TypeAllowed.Write));
    }

    static void Type<T>(Lite<RoleEntity> role, TypeAllowed fallback, params (TypeConditionSymbol condition, TypeAllowed allowed)[] rules)
        where T : Entity
    {
        TypeAuthLogic.Manual.SetAllowed(role, typeof(T), new WithConditions<TypeAllowed>(fallback,
            rules.Select(r => new ConditionRule<TypeAllowed>(new[] { r.condition }.ToFrozenSet(), r.allowed)).ToReadOnly()));
    }

    static void Property<T>(Lite<RoleEntity> role, Expression<Func<T, object?>> property, PropertyAllowed allowed)
        where T : Entity
    {
        PropertyAuthLogic.Manual.SetAllowed(role, PropertyRoute.Construct(property), WithConditions<PropertyAllowed>.Simple(allowed));
    }
}

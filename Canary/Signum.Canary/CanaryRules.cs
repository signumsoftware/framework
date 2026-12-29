using Signum.Files;
using System.Collections.Frozen;

namespace Signum.Canary;

/// <summary>
/// The authorization rules of the Canary application: one role per way of configuring authorization.
/// The expectation table of the tests is written by hand, it does not read these rules.
/// </summary>
public static class CanaryRules
{
    public static void Load()
    {
        //Nobody: Union without rules, everything is None
        //Admin: Intersection without rules, everything is allowed

        foreach (var role in new[] { CanaryRoles.Reader, CanaryRoles.DBReadUINone, CanaryRoles.DBWriteUINone, CanaryRoles.Writer })
        {
            var allowed = role switch
            {
                CanaryRoles.Reader => TypeAllowed.Read,
                CanaryRoles.DBReadUINone => TypeAllowed.DBReadUINone,
                CanaryRoles.DBWriteUINone => TypeAllowed.DBWriteUINone,
                _ => TypeAllowed.Write,
            };

            Common(role);
            Type<ProductEntity>(role, allowed);
            Type<CustomerEntity>(role, allowed);
            Type<OrderEntity>(role, allowed);
        }

        // Type conditions on the entity, by state
        Common(CanaryRoles.StateReader);
        Type<ProductEntity>(CanaryRoles.StateReader, TypeAllowed.None, (CanaryTypeCondition.Active, TypeAllowed.Read));
        Type<CustomerEntity>(CanaryRoles.StateReader, TypeAllowed.Read);
        Type<OrderEntity>(CanaryRoles.StateReader, TypeAllowed.None, (CanaryTypeCondition.Sent, TypeAllowed.Read));

        // Type conditions on the entity, by user
        Common(CanaryRoles.OwnReader);
        Type<ProductEntity>(CanaryRoles.OwnReader, TypeAllowed.Read);
        Type<CustomerEntity>(CanaryRoles.OwnReader, TypeAllowed.None, (CanaryTypeCondition.AccountManager, TypeAllowed.Read));
        Type<OrderEntity>(CanaryRoles.OwnReader, TypeAllowed.None, (CanaryTypeCondition.UserEntities, TypeAllowed.Read));

        // A visible entity that holds a hidden one as full entity
        Common(CanaryRoles.OrderOnly);
        Type<ProductEntity>(CanaryRoles.OrderOnly, TypeAllowed.Read);
        Type<CustomerEntity>(CanaryRoles.OrderOnly, TypeAllowed.None);
        Type<OrderEntity>(CanaryRoles.OrderOnly, TypeAllowed.Read);

        // Type conditions only for a property. The type rule has the condition too (with the same value),
        // because the rule of a property needs the same conditions as the rule of its type.
        Common(CanaryRoles.SecretByState);
        Type<ProductEntity>(CanaryRoles.SecretByState, TypeAllowed.Read, (CanaryTypeCondition.Active, TypeAllowed.Read));
        Property(CanaryRoles.SecretByState, (ProductEntity p) => p.Secret, PropertyAllowed.None, (CanaryTypeCondition.Active, PropertyAllowed.Read));
        Type<CustomerEntity>(CanaryRoles.SecretByState, TypeAllowed.Read);
        Type<OrderEntity>(CanaryRoles.SecretByState, TypeAllowed.Read, (CanaryTypeCondition.Sent, TypeAllowed.Read));
        Property(CanaryRoles.SecretByState, (OrderEntity o) => o.Secret, PropertyAllowed.None, (CanaryTypeCondition.Sent, PropertyAllowed.Read));

        // A hidden property in a visible type
        Common(CanaryRoles.NameHidden);
        Type<ProductEntity>(CanaryRoles.NameHidden, TypeAllowed.Read);
        Property(CanaryRoles.NameHidden, (ProductEntity p) => p.Name, PropertyAllowed.None);
        Type<CustomerEntity>(CanaryRoles.NameHidden, TypeAllowed.Read);
        Property(CanaryRoles.NameHidden, (CustomerEntity c) => c.Name, PropertyAllowed.None);
        Type<OrderEntity>(CanaryRoles.NameHidden, TypeAllowed.Read);
        Property(CanaryRoles.NameHidden, (OrderEntity o) => o.Name, PropertyAllowed.None);

        // Type conditions only for operations
        Common(CanaryRoles.Operator);
        Type<ProductEntity>(CanaryRoles.Operator, TypeAllowed.Read);
        Type<CustomerEntity>(CanaryRoles.Operator, TypeAllowed.Read);
        Type<OrderEntity>(CanaryRoles.Operator, TypeAllowed.Write, (CanaryTypeCondition.UserEntities, TypeAllowed.Write));
        Operation<OrderEntity>(CanaryRoles.Operator, OrderOperation.Save, OperationAllowed.None, (CanaryTypeCondition.UserEntities, OperationAllowed.Allow));
        Operation<OrderEntity>(CanaryRoles.Operator, OrderOperation.Send, OperationAllowed.None, (CanaryTypeCondition.UserEntities, OperationAllowed.Allow));
        Operation<OrderEntity>(CanaryRoles.Operator, OrderOperation.Delete, OperationAllowed.None, (CanaryTypeCondition.UserEntities, OperationAllowed.Allow));
    }

    /// <summary>What every role with rules has, like in a normal application.</summary>
    static void Common(string roleName)
    {
        var role = AuthLogic.GetRole(roleName);

        //Properties, queries and operations follow the type rules unless a rule says otherwise.
        //Without it a Union role without parents sees no property and no query, and every test would pass for the wrong reason.
        PermissionAuthLogic.Manual.SetAllowed(role, BasicPermission.AutomaticUpgradeOfProperties, true);
        PermissionAuthLogic.Manual.SetAllowed(role, BasicPermission.AutomaticUpgradeOfQueries, true);
        PermissionAuthLogic.Manual.SetAllowed(role, BasicPermission.AutomaticUpgradeOfOperations, true);

        //Without it a download is refused because of the file type, not because of the entity.
        TypeAuthLogic.Manual.SetAllowed(role, typeof(FileTypeSymbol), WithConditions<TypeAllowed>.Simple(TypeAllowed.Read));
    }

    static void Type<T>(string roleName, TypeAllowed fallback, params (TypeConditionSymbol condition, TypeAllowed allowed)[] rules)
        where T : Entity
    {
        TypeAuthLogic.Manual.SetAllowed(AuthLogic.GetRole(roleName), typeof(T), Rule(fallback, rules));
    }

    static void Property<T>(string roleName, Expression<Func<T, object?>> property, PropertyAllowed fallback, params (TypeConditionSymbol condition, PropertyAllowed allowed)[] rules)
        where T : Entity
    {
        PropertyAuthLogic.Manual.SetAllowed(AuthLogic.GetRole(roleName), PropertyRoute.Construct(property), Rule(fallback, rules));
    }

    static void Operation<T>(string roleName, IOperationSymbolContainer operation, OperationAllowed fallback, params (TypeConditionSymbol condition, OperationAllowed allowed)[] rules)
        where T : Entity
    {
        OperationAuthLogic.Manual.SetAllowed(AuthLogic.GetRole(roleName), (operation.Symbol, typeof(T)), Rule(fallback, rules));
    }

    static WithConditions<A> Rule<A>(A fallback, (TypeConditionSymbol condition, A allowed)[] rules) where A : struct, Enum =>
        new WithConditions<A>(fallback, rules.Select(r => new ConditionRule<A>(new[] { r.condition }.ToFrozenSet(), r.allowed)).ToReadOnly());
}

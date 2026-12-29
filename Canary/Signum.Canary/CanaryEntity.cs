namespace Signum.Canary;

// The model of Canary is a small shop: products (cached master data), customers (master data, not cached)
// and orders (transactional). The interesting part is not the model but the ROLES (CanaryRoles / CanaryRules):
// each role is one way of configuring authorization on these three types.

/// <summary>
/// Base of every entity that holds markers. Name and Secret hold a unique marker (see <see cref="CanaryMarker"/>),
/// so a response that contains the marker of a row the caller is not entitled to proves a leak.
/// </summary>
public abstract class CanaryEntity : Entity
{
    [StringLengthValidator(Max = 200)]
    public string Name { get; set; }

    [StringLengthValidator(Max = 200)]
    public string Secret { get; set; }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

[AutoInit]
public static class CanaryTypeCondition
{
    /// <summary>Product: State == Active. Compiled, so it can be evaluated in memory (the type is cached).</summary>
    public static TypeConditionSymbol Active;

    /// <summary>Order: State == Sent. Compiled.</summary>
    public static TypeConditionSymbol Sent;

    /// <summary>Order: User is the current user. Compiled.</summary>
    public static TypeConditionSymbol UserEntities;

    /// <summary>Customer: the current user is in AccountManagers. Goes through a collection and has no in-memory version: SQL only.</summary>
    public static TypeConditionSymbol AccountManager;
}

public static class CanaryMarker
{
    public const string Prefix = "CNRY";

    /// <summary>CNRY-{type}-{id}-{field}, only letters, digits and dashes: it survives JSON, URLs and files unchanged.</summary>
    public static string Format(Type type, int id, string field) => $"{Prefix}-{CleanName(type)}-{id}-{field}";

    public static string CleanName(Type type) => type.Name.EndsWith("Entity") ? type.Name[..^"Entity".Length] : type.Name;
}

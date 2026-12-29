namespace Signum.Canary;

/// <summary>
/// Base of every entity in the Canary application. Name and Secret hold a unique marker (see <see cref="CanaryMarker"/>),
/// so a response that contains the marker of a row the caller is not entitled to proves a leak.
/// </summary>
public abstract class CanaryEntity : Entity
{
    [StringLengthValidator(Max = 200)]
    public string Name { get; set; }

    [StringLengthValidator(Max = 200)]
    public string Secret { get; set; }

    public Lite<UserEntity> Owner { get; set; }

    public Lite<TenantEntity> Tenant { get; set; }

    public bool Published { get; set; }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

[EntityKind(EntityKind.String, EntityData.Master)]
public class TenantEntity : Entity
{
    [UniqueIndex]
    [StringLengthValidator(Max = 100)]
    public string Name { get; set; }

    [NoRepeatValidator]
    public MList<Lite<UserEntity>> Members { get; set; } = new MList<Lite<UserEntity>>();

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

[AutoInit]
public static class TenantOperation
{
    public static ExecuteSymbol<TenantEntity> Save;
}

[AutoInit]
public static class CanaryCondition
{
    /// <summary>The owner is the current user. Compiled, so it can be evaluated in memory.</summary>
    public static TypeConditionSymbol Mine;

    /// <summary>The tenant has the current user as member. SQL only for types that are not cached.</summary>
    public static TypeConditionSymbol MyTenant;

    /// <summary>State of the entity. Compiled, so it can be evaluated in memory.</summary>
    public static TypeConditionSymbol Published;
}

public static class CanaryMarker
{
    public const string Prefix = "CNRY";

    /// <summary>CNRY-{type}-{id}-{field}, only letters, digits and dashes: it survives JSON, URLs and files unchanged.</summary>
    public static string Format(Type type, int id, string field) => $"{Prefix}-{CleanName(type)}-{id}-{field}";

    public static string CleanName(Type type) => type.Name.EndsWith("Entity") ? type.Name[..^"Entity".Length] : type.Name;
}

using System.ComponentModel;
using Signum.Files;

namespace Signum.Canary;

// The model of Canary is a small shop: products (cached master data), customers (master data, not cached)
// and orders (transactional). The interesting part is not the model but the ROLES (CanaryRoles / AuthRules.xml):
// each role is one way of configuring authorization on these three types.
//
// Every string property holds a unique marker (see CanaryMarker), so a response that contains
// the marker of a row or a property the caller is not entitled to proves a leak.

/// <summary>Cached master data: retrieved from memory, where the rules are evaluated by other code than in SQL.</summary>
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class ProductEntity : Entity
{
    [StringLengthValidator(Max = 200)]
    public string Name { get; set; }

    /// <summary>The sensitive property: who we buy it from and at which price.</summary>
    [StringLengthValidator(Max = 200)]
    public string SupplierInfo { get; set; }

    public ProductState State { get; set; }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

public enum ProductState
{
    Active,
    Discontinued,
}

[AutoInit]
public static class ProductOperation
{
    public static ExecuteSymbol<ProductEntity> Save;
    public static ExecuteSymbol<ProductEntity> Discontinue;
    public static ExecuteSymbol<ProductEntity> Reactivate;
    public static DeleteSymbol<ProductEntity> Delete;
}

/// <summary>
/// Master data that is not cached. It is here for two reasons: api/fetchAll and api/query/allLites refuse transactional
/// types, so this is the only type that takes the SQL path there; and its type condition can only be evaluated in SQL.
/// </summary>
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class CustomerEntity : Entity
{
    [StringLengthValidator(Max = 200)]
    public string Name { get; set; }

    /// <summary>The sensitive property: credit limit and payment behaviour.</summary>
    [StringLengthValidator(Max = 200)]
    public string CreditInfo { get; set; }

    [NoRepeatValidator]
    public MList<Lite<UserEntity>> AccountManagers { get; set; } = new MList<Lite<UserEntity>>();

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Name);
}

[AutoInit]
public static class CustomerOperation
{
    public static ExecuteSymbol<CustomerEntity> Save;
    public static DeleteSymbol<CustomerEntity> Delete;
}

/// <summary>
/// Transactional and not cached. Holds its customer as a full entity and its product as a lite, so a visible order can point to a hidden row.
/// Notes is the e-mail body case: a big text stored as a file, that can be asked for through
/// api/files/downloadEmbeddedFilePath without going through the serializer that hides types and properties.
/// </summary>
[EntityKind(EntityKind.Main, EntityData.Transactional)]
public class OrderEntity : Entity
{
    [StringLengthValidator(Max = 200)]
    public string Reference { get; set; }

    /// <summary>The sensitive property: what the sales team says about the order.</summary>
    [StringLengthValidator(Max = 200)]
    public string InternalComment { get; set; }

    public OrderState State { get; set; }

    public Lite<UserEntity> User { get; set; }

    public CustomerEntity Customer { get; set; }

    public Lite<ProductEntity> Product { get; set; }

    [DbType(Size = int.MaxValue)]
    BigStringEmbedded notes = new BigStringEmbedded();
    [BindParent]
    public BigStringEmbedded Notes
    {
        get { return notes; }
        set { Set(ref notes, value); }
    }

    [AutoExpressionField]
    public override string ToString() => As.Expression(() => Reference);
}

public enum OrderMessage
{
    [Description("The order is already sent")]
    TheOrderIsAlreadySent,
}

public enum OrderState
{
    Draft,
    Sent,
}

[AutoInit]
public static class OrderOperation
{
    public static ExecuteSymbol<OrderEntity> Save;
    public static ExecuteSymbol<OrderEntity> Send;
    public static DeleteSymbol<OrderEntity> Delete;

    public static ConstructSymbol<OrderEntity>.Simple Create;
    public static ConstructSymbol<OrderEntity>.From<CustomerEntity> CreateFromCustomer;
    public static ConstructSymbol<OrderEntity>.FromMany<ProductEntity> CreateFromProducts;
}

[AutoInit]
public static class CanaryFileType
{
    public static FileTypeSymbol OrderNotes;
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

    /// <summary>CNRY-{type}-{id}-{property}, only letters, digits and dashes: it survives JSON, URLs and files unchanged.</summary>
    public static string Format(Type type, int id, string field) => $"{Prefix}-{CleanName(type)}-{id}-{field}";

    public static string CleanName(Type type) => type.Name.EndsWith("Entity") ? type.Name[..^"Entity".Length] : type.Name;
}

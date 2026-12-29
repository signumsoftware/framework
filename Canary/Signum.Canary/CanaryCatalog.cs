namespace Signum.Canary;

// The catalog is plain data: which roles, users and rows exist.
// It must NOT call any authorization code, the tests build their expectations on it.

/// <summary>Each role is one way of configuring authorization on the three types. The roles and their rules are in AuthRules.xml.</summary>
public static class CanaryRoles
{
    /// <summary>Everything Read.</summary>
    public const string Reader = "Reader";
    /// <summary>Everything DBReadUINone: the server may read, the user interface may not.</summary>
    public const string DBReadUINone = "DBReadUINone";
    /// <summary>Everything DBWriteUINone.</summary>
    public const string DBWriteUINone = "DBWriteUINone";
    /// <summary>Type conditions on the entity, by state: active products and sent orders. Customers Read.</summary>
    public const string StateReader = "StateReader";
    /// <summary>Type conditions on the entity, by user: own orders and the customers the user manages. Products Read.</summary>
    public const string OwnReader = "OwnReader";
    /// <summary>
    /// Orders and products Read, customers None. An order holds its customer as a full entity: retrieving the order
    /// has to work (the rules of Customer are not applied to the join), but the customer must not be serialized.
    /// </summary>
    public const string OrderOnly = "OrderOnly";
    /// <summary>Type conditions on the entity for writing: own orders Write, the rest of the orders None. Products and customers Read.</summary>
    public const string OwnWriter = "OwnWriter";
    /// <summary>Type conditions only for a property: everything Read, but SupplierInfo only of active products and InternalComment only of sent orders.</summary>
    public const string SensitiveByState = "SensitiveByState";
    /// <summary>A hidden property in a visible type: everything Read, but the property that ToString returns (Name, Order.Reference) None.</summary>
    public const string ToStringHidden = "ToStringHidden";
    /// <summary>Type conditions only for operations: orders Write, but the operations only on own orders.</summary>
    public const string Operator = "Operator";

    /// <summary>No rules at all.</summary>
    public const string Nobody = "Nobody";
    /// <summary>Everything Write: the positive control.</summary>
    public const string Writer = "Writer";
    /// <summary>Everything allowed.</summary>
    public const string Admin = "Admin";

    public static readonly string[] All = [Reader, DBReadUINone, DBWriteUINone, StateReader, OwnReader, OwnWriter, OrderOnly, SensitiveByState, ToStringHidden, Operator, Nobody, Writer, Admin];
}

public record CanaryUser(string UserName, string Role)
{
    public override string ToString() => UserName;
}

public static class CanaryUsers
{
    public const string SystemUserName = "System";

    /// <summary>The two users of OwnReader. They own all the orders and manage one customer each.</summary>
    public const string Owner1 = "owner1";
    public const string Owner2 = "owner2";

    public static readonly CanaryUser[] All =
    [
        new("reader", CanaryRoles.Reader),
        new("dbReadUINone", CanaryRoles.DBReadUINone),
        new("dbWriteUINone", CanaryRoles.DBWriteUINone),
        new("stateReader", CanaryRoles.StateReader),
        new(Owner1, CanaryRoles.OwnReader),
        new(Owner2, CanaryRoles.OwnReader),
        new("ownWriter1", CanaryRoles.OwnWriter),
        new("ownWriter2", CanaryRoles.OwnWriter),
        new("orderOnly", CanaryRoles.OrderOnly),
        new("sensitiveByState", CanaryRoles.SensitiveByState),
        new("toStringHidden", CanaryRoles.ToStringHidden),
        new("operator", CanaryRoles.Operator),
        new("nobody", CanaryRoles.Nobody),
        new("writer", CanaryRoles.Writer),
        new("admin", CanaryRoles.Admin),
    ];

    public static CanaryUser Get(string userName) => All.SingleEx(a => a.UserName == userName);
}

public record CanaryRow(Type Type, int Id)
{
    /// <summary>Product.</summary>
    public bool Active { get; init; }

    /// <summary>Order.</summary>
    public bool Sent { get; init; }
    /// <summary>Order: user name.</summary>
    public string? Owner { get; init; }
    /// <summary>Order: id of the customer.</summary>
    public int Customer { get; init; }
    /// <summary>Order: id of the product.</summary>
    public int Product { get; init; }

    /// <summary>Customer: user names.</summary>
    public string[] Managers { get; init; } = [];

    public string Marker(string field) => CanaryMarker.Format(Type, Id, field);

    public override string ToString() => $"{CanaryMarker.CleanName(Type)} {Id} (" + (
        Type == typeof(ProductEntity) ? (Active ? "active" : "discontinued") :
        Type == typeof(CustomerEntity) ? "managers: " + (Managers.Length == 0 ? "none" : string.Join(", ", Managers)) :
        $"{(Sent ? "sent" : "draft")}, user {Owner}, customer {Customer}, product {Product}") + ")";
}

public static class CanaryCatalog
{
    // The database is generated from scratch, so the ids are known in advance (the loader checks it).

    public static readonly CanaryRow[] Products =
    [
        new(typeof(ProductEntity), 1) { Active = true },
        new(typeof(ProductEntity), 2) { Active = false },
        new(typeof(ProductEntity), 3) { Active = true },  //3 and 4 are not referenced by any order
        new(typeof(ProductEntity), 4) { Active = false },
    ];

    public static readonly CanaryRow[] Customers =
    [
        new(typeof(CustomerEntity), 1) { Managers = [CanaryUsers.Owner1] },
        new(typeof(CustomerEntity), 2) { Managers = [CanaryUsers.Owner2] },
        new(typeof(CustomerEntity), 3), //not referenced by any order
    ];

    // An order holds its customer as a full entity and its product as a lite.
    // Orders 1 and 3 point to rows their owner can see with every role.
    // Order 2 (owner1) and 4 (owner2) are the cross cases: a visible order can point to a hidden row.
    //   StateReader sees the sent orders 2 and 4: order 2 points to the discontinued product 2.
    //   OwnReader owner1 sees 1 and 2: order 2 points to customer 2, that owner1 does not manage. The same for owner2 with order 4.
    //   OrderOnly sees every order and no customer.
    public static readonly CanaryRow[] Orders =
    [
        new(typeof(OrderEntity), 1) { Owner = CanaryUsers.Owner1, Sent = false, Customer = 1, Product = 1 },
        new(typeof(OrderEntity), 2) { Owner = CanaryUsers.Owner1, Sent = true, Customer = 2, Product = 2 },
        new(typeof(OrderEntity), 3) { Owner = CanaryUsers.Owner2, Sent = false, Customer = 2, Product = 2 },
        new(typeof(OrderEntity), 4) { Owner = CanaryUsers.Owner2, Sent = true, Customer = 1, Product = 1 },
    ];

    /// <summary>The types that hold markers.</summary>
    public static readonly Type[] Types = [typeof(ProductEntity), typeof(CustomerEntity), typeof(OrderEntity)];

    public static IReadOnlyList<CanaryRow> Rows(Type type) =>
        type == typeof(ProductEntity) ? Products :
        type == typeof(CustomerEntity) ? Customers :
        type == typeof(OrderEntity) ? Orders :
        throw new InvalidOperationException($"No rows in the catalog for {type.Name}");
}

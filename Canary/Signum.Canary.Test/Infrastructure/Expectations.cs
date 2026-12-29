namespace Signum.Canary.Test.Infrastructure;

/// <summary>What one user is entitled to see of one type.</summary>
/// <param name="TypeVisible">False when the type does not exist for the user.</param>
public record Access(bool TypeVisible, Func<CanaryUser, CanaryRow, bool> Row, Func<CanaryRow, string, bool> Field)
{
    public static readonly Access Nothing = new(false, (u, r) => false, (r, f) => true);
    public static readonly Access Everything = new(true, (u, r) => true, (r, f) => true);

    /// <summary>Only some rows of the type.</summary>
    public static Access Rows(Func<CanaryUser, CanaryRow, bool> row) => new(true, row, (r, f) => true);

    /// <summary>Every row, but not every field.</summary>
    public static Access Hiding(Func<CanaryRow, string, bool> hidden) => new(true, (u, r) => true, (r, f) => !hidden(r, f));

    public bool Sees(CanaryUser? user, CanaryRow row) => user != null && Row(user, row);

    /// <summary>For a row that the user sees.</summary>
    public bool SeesField(CanaryRow row, string field) => Field(row, field);
}

/// <summary>
/// What every user is entitled to see in the USER INTERFACE (any HTTP request), written by hand from the description of the roles.
/// IMPORTANT: this file must never call the authorization code of the Framework (TypeAuthLogic, IsAllowedFor, InCondition...),
/// otherwise a bug there would be copied into the expectation and the tests would agree with it.
/// </summary>
public static class Expectations
{
    public static Access For(CanaryUser? user, Type type)
    {
        if (user == null) //no session
            return Access.Nothing;

        bool product = type == typeof(ProductEntity);
        bool customer = type == typeof(CustomerEntity);
        bool order = type == typeof(OrderEntity);

        if (!product && !customer && !order)
            throw new InvalidOperationException($"No expectation written for {type.Name}. Add it to {nameof(Expectations)}.");

        switch (user.Role)
        {
            case CanaryRoles.Admin:
            case CanaryRoles.Writer:
            case CanaryRoles.Reader:
            case CanaryRoles.Operator: //Only its operations have conditions, it reads everything
                return Access.Everything;

            case CanaryRoles.Nobody:
            case CanaryRoles.DBReadUINone:
            case CanaryRoles.DBWriteUINone:
                return Access.Nothing;

            case CanaryRoles.StateReader:
                return
                    product ? Access.Rows((u, r) => r.Active) :
                    order ? Access.Rows((u, r) => r.Sent) :
                    Access.Everything;

            case CanaryRoles.OwnReader:
                return
                    order ? Access.Rows((u, r) => r.Owner == u.UserName) :
                    customer ? Access.Rows((u, r) => r.Managers.Contains(u.UserName)) :
                    Access.Everything;

            case CanaryRoles.OwnWriter: //Has no order of its own in the catalog: the operation tests create them
                return order ? Access.Rows((u, r) => r.Owner == u.UserName) : Access.Everything;

            case CanaryRoles.OrderOnly:
                return customer ? Access.Nothing : Access.Everything;

            case CanaryRoles.SensitiveByState:
                return
                    product ? Access.Hiding((r, f) => f == nameof(ProductEntity.SupplierInfo) && !r.Active) :
                    order ? Access.Hiding((r, f) => f == nameof(OrderEntity.InternalComment) && !r.Sent) :
                    Access.Everything;

            case CanaryRoles.ToStringHidden:
                return order ?
                    Access.Hiding((r, f) => f == nameof(OrderEntity.Reference)) :
                    Access.Hiding((r, f) => f == nameof(ProductEntity.Name)); //Customer.Name is the same string

            default:
                throw new InvalidOperationException("Unexpected role " + user.Role);
        }
    }

    /// <summary>
    /// Who may execute or delete (any operation of the model on an existing row), written by hand like the rest.
    /// </summary>
    /// <param name="own">Order only: the order belongs to the user.</param>
    public static bool CanOperate(CanaryUser? user, Type type, bool own) => user?.Role switch
    {
        CanaryRoles.Admin or CanaryRoles.Writer => true,
        CanaryRoles.Operator => type == typeof(OrderEntity) && own, //Reads everything, operates only its own orders
        CanaryRoles.OwnWriter => type == typeof(OrderEntity) && own, //Sees and operates only its own orders
        _ => false, //Read only roles, roles without access and no session
    };

    /// <summary>
    /// Who may get a new order from a constructor: the roles that can write some order. The source of the constructor
    /// (a customer, products) has to be visible too; the roles that write orders read every customer and product.
    /// </summary>
    public static bool CanConstructOrder(CanaryUser? user) =>
        user?.Role is CanaryRoles.Admin or CanaryRoles.Writer or CanaryRoles.Operator or CanaryRoles.OwnWriter;

    public static List<CanaryRow> VisibleRows(CanaryUser? user, Type type)
    {
        var access = For(user, type);
        return CanaryCatalog.Rows(type).Where(r => access.Sees(user, r)).ToList();
    }

    /// <summary>The markers of the type that the user may receive: the fields he sees of the rows he sees.</summary>
    public static List<string> VisibleMarkers(CanaryUser? user, CanaryTypeInfo type, IEnumerable<string>? fields = null)
    {
        var access = For(user, type.Type);
        return (from row in CanaryCatalog.Rows(type.Type)
                where access.Sees(user, row)
                from field in fields ?? type.Fields
                where access.SeesField(row, field)
                select row.Marker(field)).ToList();
    }

    /// <summary>Every marker in the whole database that the user may receive as the value of a property.</summary>
    public static HashSet<string> AllowedMarkers(CanaryUser? user) =>
        CanaryLogic.Types.SelectMany(t => VisibleMarkers(user, t)).ToHashSet();

    // Three rules of the Framework, as its author states them. They are by design, not findings:
    //
    // 1. The TEXT of a visible row is visible. The text (ToString) belongs to the type, not to the properties it is
    //    made of: a user that sees a row sees its text, also when a property rule hides the property that ToString
    //    returns, even if it hides every property. What stays hidden is the property itself.
    //    It is up to the developer not to put sensitive data in ToString.
    //
    // 2. The TEXT of a referenced row is visible. A reference (a lite, or an entity column of a query) shows the
    //    text of the row it points to, also when the user can not open that row: type conditions are not applied
    //    to references. What stays hidden is everything else of the row.
    //
    // 3. A HELD entity has to be visible. An entity that holds another one in full (Order.Customer) can only be
    //    retrieved if the held entity is allowed too, otherwise the retrieval is refused: it is up to the developer
    //    to design type conditions where this does not happen. The row is still listed by queries.

    /// <summary>The text of every row of the type that the user sees (rule 1).</summary>
    public static List<string> VisibleTexts(CanaryUser? user, CanaryTypeInfo type) =>
        VisibleRows(user, type.Type).Select(row => row.Marker(type.ToStringField)).ToList();

    /// <summary>
    /// The markers that the user may receive as the TEXT of a row (rules 1 and 2): in the toStr of an entity or in
    /// the model of a lite, but not as the value of a property unless they are in <see cref="AllowedMarkers"/> too.
    /// </summary>
    public static HashSet<string> AllowedTexts(CanaryUser? user)
    {
        var own = CanaryLogic.Types.SelectMany(t => VisibleTexts(user, t));

        var referenced = VisibleRows(user, typeof(OrderEntity)).SelectMany(order => new[]
        {
            CanaryCatalog.Products.SingleEx(p => p.Id == order.Product).Marker(nameof(ProductEntity.Name)),
            CanaryCatalog.Customers.SingleEx(c => c.Id == order.Customer).Marker(nameof(CustomerEntity.Name)),
        });

        return own.Concat(referenced).ToHashSet();
    }

    /// <summary>The user sees the row and every entity that the row holds in full (rule 3).</summary>
    public static bool CanRetrieve(CanaryUser? user, CanaryRow row)
    {
        if (!For(user, row.Type).Sees(user, row))
            return false;

        if (row.Type == typeof(OrderEntity))
            return For(user, typeof(CustomerEntity)).Sees(user, CanaryCatalog.Customers.SingleEx(c => c.Id == row.Customer));

        return true;
    }
}

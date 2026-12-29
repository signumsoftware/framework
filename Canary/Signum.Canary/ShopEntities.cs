using Signum.Files;

namespace Signum.Canary;

/// <summary>Cached master data: retrieved from memory, where the rules are evaluated by other code than in SQL.</summary>
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class ProductEntity : CanaryEntity
{
    public ProductState State { get; set; }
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
public class CustomerEntity : CanaryEntity
{
    [NoRepeatValidator]
    public MList<Lite<UserEntity>> AccountManagers { get; set; } = new MList<Lite<UserEntity>>();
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
public class OrderEntity : CanaryEntity
{
    public const string NotesField = "Notes";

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
}

[AutoInit]
public static class CanaryFileType
{
    public static FileTypeSymbol OrderNotes;
}

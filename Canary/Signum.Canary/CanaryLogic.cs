using Signum.Cache;
using Signum.Files;
using Signum.Files.FileTypeAlgorithms;
using System.IO;

namespace Signum.Canary;

/// <param name="Fields">The fields that hold a marker.</param>
/// <param name="QueryColumns">Every column of the default query, besides Entity and Id.</param>
/// <param name="ToStringField">The field that ToString returns, so the text of every lite.</param>
public record CanaryTypeInfo(Type Type, bool Cached, IReadOnlyList<string> Fields, IReadOnlyList<string> QueryColumns, string ToStringField)
{
    public string CleanName => CanaryMarker.CleanName(Type);
}

public static class CanaryLogic
{
    /// <summary>Every type that holds markers, in registration order. Used by the loader and the tests.</summary>
    public static List<CanaryTypeInfo> Types = new List<CanaryTypeInfo>();

    /// <summary>BigString configurations have to be registered before the types are included in the schema.</summary>
    public static void ConfigureBigStrings(SchemaBuilder sb, string filesRoot)
    {
        FileTypeLogic.Register(CanaryFileType.OrderNotes, new FileTypeAlgorithm(fp => Path.Combine(filesRoot, "OrderNotes"), webPrefix: null));
        BigStringLogic.RegisterAll<OrderEntity>(sb, new BigStringConfiguration(BigStringMode.File, CanaryFileType.OrderNotes));
    }

    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        StartProduct(sb);
        StartCustomer(sb);
        StartOrder(sb);
    }

    static void StartProduct(SchemaBuilder sb)
    {
        sb.Include<ProductEntity>()
            .WithSave(ProductOperation.Save)
            .WithDelete(ProductOperation.Delete)
            .WithQuery(() => p => new
            {
                Entity = p,
                p.Id,
                p.Name,
                p.SupplierInfo,
                p.State,
            })
            .WithCache();

        new Graph<ProductEntity>.Execute(ProductOperation.Discontinue)
        {
            Execute = (p, _) => p.State = ProductState.Discontinued,
        }.Register();

        new Graph<ProductEntity>.Execute(ProductOperation.Reactivate)
        {
            Execute = (p, _) => p.State = ProductState.Active,
        }.Register();

        TypeConditionLogic.RegisterCompile<ProductEntity>(CanaryTypeCondition.Active, p => p.State == ProductState.Active);

        Types.Add(new CanaryTypeInfo(typeof(ProductEntity), Cached: true,
            Fields: [nameof(ProductEntity.Name), nameof(ProductEntity.SupplierInfo)],
            QueryColumns: [nameof(ProductEntity.Name), nameof(ProductEntity.SupplierInfo), nameof(ProductEntity.State)],
            ToStringField: nameof(ProductEntity.Name)));
    }

    static void StartCustomer(SchemaBuilder sb)
    {
        sb.Include<CustomerEntity>()
            .WithSave(CustomerOperation.Save)
            .WithDelete(CustomerOperation.Delete)
            .WithQuery(() => c => new
            {
                Entity = c,
                c.Id,
                c.Name,
                c.CreditInfo,
            });

        //SQL only: to answer it for one entity in memory, the Framework has to go back to the database
        TypeConditionLogic.Register<CustomerEntity>(CanaryTypeCondition.AccountManager, c => c.AccountManagers.Contains(UserEntity.Current));

        Types.Add(new CanaryTypeInfo(typeof(CustomerEntity), Cached: false,
            Fields: [nameof(CustomerEntity.Name), nameof(CustomerEntity.CreditInfo)],
            QueryColumns: [nameof(CustomerEntity.Name), nameof(CustomerEntity.CreditInfo)],
            ToStringField: nameof(CustomerEntity.Name)));
    }

    static void StartOrder(SchemaBuilder sb)
    {
        sb.Include<OrderEntity>()
            .WithSave(OrderOperation.Save)
            .WithDelete(OrderOperation.Delete)
            .WithQuery(() => o => new
            {
                Entity = o,
                o.Id,
                o.Reference,
                o.InternalComment,
                o.State,
                o.User,
                Customer = o.Customer.ToLite(),
                o.Product,
            });

        new Graph<OrderEntity>.Execute(OrderOperation.Send)
        {
            //As an expression, so api/operation/stateCanExecutes can ask it for many orders: it tells the state of each
            CanExecuteExpression = o => o.State == OrderState.Sent ? OrderMessage.TheOrderIsAlreadySent.NiceToString() : null,
            Execute = (o, _) => o.State = OrderState.Sent,
        }.Register();

        //Constructors return a new order that is not saved: who may create orders, and from what
        new Graph<OrderEntity>.Construct(OrderOperation.Create)
        {
            Construct = _ => new OrderEntity { State = OrderState.Draft, User = UserEntity.Current },
        }.Register();

        new Graph<OrderEntity>.ConstructFrom<CustomerEntity>(OrderOperation.CreateFromCustomer)
        {
            Construct = (customer, _) => new OrderEntity { State = OrderState.Draft, User = UserEntity.Current, Customer = customer },
        }.Register();

        new Graph<OrderEntity>.ConstructFromMany<ProductEntity>(OrderOperation.CreateFromProducts)
        {
            Construct = (products, _) => new OrderEntity { State = OrderState.Draft, User = UserEntity.Current, Product = products.First() },
        }.Register();

        TypeConditionLogic.RegisterCompile<OrderEntity>(CanaryTypeCondition.Sent, o => o.State == OrderState.Sent);
        TypeConditionLogic.RegisterCompile<OrderEntity>(CanaryTypeCondition.UserEntities, o => o.User.Is(UserEntity.Current));

        Types.Add(new CanaryTypeInfo(typeof(OrderEntity), Cached: false,
            Fields: [nameof(OrderEntity.Reference), nameof(OrderEntity.InternalComment), nameof(OrderEntity.Notes)],
            QueryColumns: [nameof(OrderEntity.Reference), nameof(OrderEntity.InternalComment), nameof(OrderEntity.State), nameof(OrderEntity.User), nameof(OrderEntity.Customer), nameof(OrderEntity.Product)],
            ToStringField: nameof(OrderEntity.Reference)));
    }
}

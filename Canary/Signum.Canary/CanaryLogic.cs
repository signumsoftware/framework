using Signum.Cache;
using Signum.Files;
using Signum.Files.FileTypeAlgorithms;
using System.IO;

namespace Signum.Canary;

/// <param name="Fields">The fields that hold a marker.</param>
/// <param name="QueryColumns">Every column of the default query, besides Entity and Id.</param>
public record CanaryTypeInfo(Type Type, bool Cached, IReadOnlyList<string> Fields, IReadOnlyList<string> QueryColumns)
{
    public string CleanName => CanaryMarker.CleanName(Type);
}

public static class CanaryLogic
{
    /// <summary>Every type that holds markers, in registration order. Used by the loader and the tests.</summary>
    public static List<CanaryTypeInfo> Types = new List<CanaryTypeInfo>();

    static readonly string[] BaseFields = [nameof(CanaryEntity.Name), nameof(CanaryEntity.Secret)];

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
                p.Secret,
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

        Types.Add(new CanaryTypeInfo(typeof(ProductEntity), Cached: true, BaseFields, [.. BaseFields, nameof(ProductEntity.State)]));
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
                c.Secret,
            });

        //SQL only: to answer it for one entity in memory, the Framework has to go back to the database
        TypeConditionLogic.Register<CustomerEntity>(CanaryTypeCondition.AccountManager, c => c.AccountManagers.Contains(UserEntity.Current));

        Types.Add(new CanaryTypeInfo(typeof(CustomerEntity), Cached: false, BaseFields, BaseFields));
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
                o.Name,
                o.Secret,
                o.State,
                o.User,
                Customer = o.Customer.ToLite(),
                o.Product,
            });

        new Graph<OrderEntity>.Execute(OrderOperation.Send)
        {
            Execute = (o, _) => o.State = OrderState.Sent,
        }.Register();

        TypeConditionLogic.RegisterCompile<OrderEntity>(CanaryTypeCondition.Sent, o => o.State == OrderState.Sent);
        TypeConditionLogic.RegisterCompile<OrderEntity>(CanaryTypeCondition.UserEntities, o => o.User.Is(UserEntity.Current));

        Types.Add(new CanaryTypeInfo(typeof(OrderEntity), Cached: false, [.. BaseFields, OrderEntity.NotesField],
            [.. BaseFields, nameof(OrderEntity.State), nameof(OrderEntity.User), nameof(OrderEntity.Customer), nameof(OrderEntity.Product)]));
    }
}

using Signum.Authorization;
using Signum.Engine;
using Signum.Entities;
using Signum.Operations;

namespace Signum.Canary.Test.Infrastructure;

/// <summary>
/// Rows that one operation test case creates, attacks and removes. They are written and read directly with the engine
/// of the host (it runs in the test process), with authorization disabled: this is the arrangement and the verification
/// of the test, never the expectation.
/// Their texts start with <see cref="Prefix"/> instead of the marker prefix, so they are never taken for markers
/// if a case fails to remove its row.
/// </summary>
public static class ScratchRows
{
    public const string Prefix = "SCRATCH";

    static string Text(string field) => $"{Prefix}-{Guid.NewGuid():N}-{field}";

    public static ProductEntity Product()
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<ProductEntity>())
            return new ProductEntity
            {
                Name = Text(nameof(ProductEntity.Name)),
                SupplierInfo = Text(nameof(ProductEntity.SupplierInfo)),
                State = ProductState.Active,
            }.Save();
    }

    public static CustomerEntity Customer()
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<CustomerEntity>())
            return new CustomerEntity
            {
                Name = Text(nameof(CustomerEntity.Name)),
                CreditInfo = Text(nameof(CustomerEntity.CreditInfo)),
            }.Save();
    }

    /// <summary>A draft order of the user, for customer 1 and product 1 of the catalog.</summary>
    public static OrderEntity Order(string ownerUserName)
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave<OrderEntity>())
            return new OrderEntity
            {
                Reference = Text(nameof(OrderEntity.Reference)),
                InternalComment = Text(nameof(OrderEntity.InternalComment)),
                State = OrderState.Draft,
                User = Database.Query<UserEntity>().Where(u => u.UserName == ownerUserName).Select(u => u.ToLite()).SingleEx(),
                Customer = Database.Retrieve<CustomerEntity>(1),
                Product = Database.RetrieveLite<ProductEntity>(1),
                Notes = new BigStringEmbedded(Text(nameof(OrderEntity.Notes))),
            }.Save();
    }

    /// <summary>The row as it is in the database now, null if it was deleted.</summary>
    public static T? Reload<T>(T entity) where T : Entity
    {
        using (AuthLogic.Disable())
            return Database.Query<T>().SingleOrDefaultEx(e => e.Id == entity.Id);
    }

    public static void Remove<T>(T entity) where T : Entity
    {
        using (AuthLogic.Disable())
            Database.Query<T>().Where(e => e.Id == entity.Id).UnsafeDelete();
    }
}

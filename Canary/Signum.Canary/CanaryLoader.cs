using System.Globalization;

namespace Signum.Canary;

public static class CanaryLoader
{
    /// <summary>
    /// Loads roles, users, rules and the rows of the catalog in an empty database.
    /// </summary>
    /// <param name="userPassword">Password of every user. Not stored anywhere: the caller generates it (tests) or reads it from user secrets.</param>
    public static void Load(string? userPassword)
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave(new[] { typeof(RoleEntity), typeof(UserEntity), typeof(CultureInfoEntity) }.Concat(CanaryLogic.Types.Select(a => a.Type)).ToList()))
        {
            var en = new CultureInfoEntity(CultureInfo.GetCultureInfo("en")).Save();

            var roles = CanaryRoles.All.ToDictionary(name => name, name => new RoleEntity
            {
                Name = name,
                MergeStrategy = name == CanaryRoles.Admin ? MergeStrategy.Intersection : MergeStrategy.Union,
            }.Save().ToLite());

            new UserEntity
            {
                UserName = CanaryUsers.SystemUserName,
                Role = roles[CanaryRoles.Admin],
                CultureInfo = en,
                State = UserState.Active,
            }.Save();

            var users = CanaryUsers.All.ToDictionary(u => u.UserName, u => new UserEntity
            {
                UserName = u.UserName,
                PasswordHash = userPassword == null ? null : PasswordEncoding.HashPassword(u.UserName, userPassword),
                Role = roles[u.Role],
                CultureInfo = en,
                State = UserState.Active,
            }.Save().ToLite());

            CanaryRules.Load();

            var products = CanaryCatalog.Products.ToDictionary(row => row.Id, row => Save(row, new ProductEntity
            {
                State = row.Active ? ProductState.Active : ProductState.Discontinued,
            }).ToLite());

            var customers = CanaryCatalog.Customers.ToDictionary(row => row.Id, row => Save(row, new CustomerEntity
            {
                AccountManagers = row.Managers.Select(m => users[m]).ToMList(),
            }));

            foreach (var row in CanaryCatalog.Orders)
            {
                Save(row, new OrderEntity
                {
                    State = row.Sent ? OrderState.Sent : OrderState.Draft,
                    User = users[row.Owner!],
                    Customer = customers[row.Customer],
                    Product = products[row.Product],
                    Notes = new BigStringEmbedded(row.Marker(OrderEntity.NotesField)),
                });
            }
        }
    }

    static T Save<T>(CanaryRow row, T entity) where T : CanaryEntity
    {
        entity.Name = row.Marker(nameof(CanaryEntity.Name));
        entity.Secret = row.Marker(nameof(CanaryEntity.Secret));
        entity.Save();

        if (!entity.Id.Equals(new PrimaryKey(row.Id)))
            throw new InvalidOperationException($"{typeof(T).Name} was saved with id {entity.Id} but the catalog expects {row.Id}. The loader needs an empty database.");

        return entity;
    }
}

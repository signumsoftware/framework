using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace Signum.Canary;

public static class CanaryLoader
{
    /// <summary>
    /// Loads the roles and rules of AuthRules.xml, and the users and rows of the catalog, in an empty database.
    /// </summary>
    /// <param name="userPassword">Password of every user. Not stored anywhere: the caller generates it (tests) or reads it from user secrets.</param>
    public static void Load(string? userPassword)
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave(new[] { typeof(RoleEntity), typeof(UserEntity), typeof(CultureInfoEntity) }.Concat(CanaryLogic.Types.Select(a => a.Type)).ToList()))
        {
            var en = new CultureInfoEntity(CultureInfo.GetCultureInfo("en")).Save();

            //Roles and rules come from AuthRules.xml, like in a normal application
            var authRules = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AuthRules.xml"));

            AuthLogic.LoadRoles(authRules);

            var roles = Database.Query<RoleEntity>().ToDictionary(r => r.Name, r => r.ToLite());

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

            AuthLogic.ImportAuthRules(authRules, interactive: false);

            var products = CanaryCatalog.Products.ToDictionary(row => row.Id, row => Save(row, new ProductEntity
            {
                Name = row.Marker(nameof(ProductEntity.Name)),
                SupplierInfo = row.Marker(nameof(ProductEntity.SupplierInfo)),
                State = row.Active ? ProductState.Active : ProductState.Discontinued,
            }).ToLite());

            var customers = CanaryCatalog.Customers.ToDictionary(row => row.Id, row => Save(row, new CustomerEntity
            {
                Name = row.Marker(nameof(CustomerEntity.Name)),
                CreditInfo = row.Marker(nameof(CustomerEntity.CreditInfo)),
                AccountManagers = row.Managers.Select(m => users[m]).ToMList(),
            }));

            foreach (var row in CanaryCatalog.Orders)
            {
                Save(row, new OrderEntity
                {
                    Reference = row.Marker(nameof(OrderEntity.Reference)),
                    InternalComment = row.Marker(nameof(OrderEntity.InternalComment)),
                    State = row.Sent ? OrderState.Sent : OrderState.Draft,
                    User = users[row.Owner!],
                    Customer = customers[row.Customer],
                    Product = products[row.Product],
                    Notes = new BigStringEmbedded(row.Marker(nameof(OrderEntity.Notes))),
                });
            }
        }
    }

    static T Save<T>(CanaryRow row, T entity) where T : Entity
    {
        entity.Save();

        if (!entity.Id.Equals(new PrimaryKey(row.Id)))
            throw new InvalidOperationException($"{typeof(T).Name} was saved with id {entity.Id} but the catalog expects {row.Id}. The loader needs an empty database.");

        return entity;
    }
}

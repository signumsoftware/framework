using Signum.Canary.GridB;
using System.Globalization;

namespace Signum.Canary;

public static class CanaryLoader
{
    /// <summary>
    /// Loads roles, users, tenants, rules and six rows per canary type in an empty database.
    /// </summary>
    /// <param name="userPassword">Password of every user. Not stored anywhere: the caller generates it (tests) or reads it from user secrets.</param>
    public static void Load(string? userPassword)
    {
        using (AuthLogic.Disable())
        using (OperationLogic.AllowSave(new[] { typeof(RoleEntity), typeof(UserEntity), typeof(TenantEntity), typeof(CultureInfoEntity) }.Concat(CanaryLogic.Types.Select(a => a.Type)).ToList()))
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

            var users = CanaryUsers.All.ToDictionary(u => u, u => new UserEntity
            {
                UserName = u.UserName,
                PasswordHash = userPassword == null ? null : PasswordEncoding.HashPassword(u.UserName, userPassword),
                Role = roles[u.Role],
                CultureInfo = en,
                State = UserState.Active,
            }.Save().ToLite());

            var tenants = CanaryUsers.Tenants.ToDictionary(t => t, t =>
            {
                var tenant = new TenantEntity
                {
                    Name = "Tenant" + t,
                    Members = users.Where(u => u.Key.Tenant == t).Select(u => u.Value).ToMList(),
                }.Save();

                AssertId(tenant, t);

                return tenant.ToLite();
            });

            CanaryRules.Load();

            foreach (var type in CanaryLogic.Types)
            {
                foreach (var row in CanaryCatalog.Rows(type.Type))
                {
                    var entity = (CanaryEntity)Activator.CreateInstance(type.Type)!;
                    entity.Name = row.Marker(nameof(CanaryEntity.Name));
                    entity.Secret = row.Marker(nameof(CanaryEntity.Secret));
                    entity.Owner = users[row.Owner];
                    entity.Tenant = tenants[row.Tenant];
                    entity.Published = row.Published;

                    if (entity is BigTextEntity bt)
                        bt.Body = new BigStringEmbedded(row.Marker(BigTextEntity.BodyField));

                    entity.Save();

                    AssertId(entity, row.Id);
                }
            }
        }
    }

    static void AssertId(Entity entity, int expectedId)
    {
        if (!entity.Id.Equals(new PrimaryKey(expectedId)))
            throw new InvalidOperationException($"{entity.GetType().Name} was saved with id {entity.Id} but the catalog expects {expectedId}. The loader needs an empty database.");
    }
}

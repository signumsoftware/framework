namespace Signum.Canary.Test.AccessPaths;

/// <summary>
/// EntitiesController: the paths that hand out one entity or all the entities of a type by id, without a query.
/// </summary>
[Collection(CanaryHost.Collection)]
public class EntityTests
{
    static CanaryHost Host => CanaryHost.Current;

    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void Entity(string type, string userName) => ById(Routes.Entity, "api/entity", type, userName);

    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void EntityPack(string type, string userName) => ById(Routes.EntityPack, "api/entityPack", type, userName);

    static void ById(string route, string prefix, string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        foreach (var row in CanaryCatalog.Rows(t.Type))
        {
            var response = report.Scan(Host.Send(route, user, $"{prefix}/{type}/{row.Id}"));

            if (Expectations.CanRetrieve(user, row))
            {
                if (!response.IsSuccess)
                    report.Status(response, "200 for " + row);
                else
                    report.Missing(response, t.Fields.Where(f => access.SeesField(row, f)).Select(row.Marker));
            }
            else
            {
                if (!response.IsDenied)
                    report.Status(response, "401, 403 or 404 for " + row + (access.Sees(user, row) ? " (it holds an entity the user can not see)" : null));
            }
        }

        report.Assert();
    }

    [Theory, MemberData(nameof(Cases.MasterTypeAndUser), MemberType = typeof(Cases))]
    public void FetchAll(string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        var response = report.Scan(Host.Send(Routes.FetchAll, user, $"api/fetchAll/{type}"));

        if (access.TypeVisible)
        {
            if (!response.IsSuccess)
                report.Status(response, "200");
            else
                report.Missing(response, Expectations.VisibleMarkers(user, t));
        }
        else
        {
            //An empty list would not be a leak either, but anything else than "no" for a type that does not exist for the user is suspicious
            if (!response.IsDenied)
                report.Status(response, "401, 403 or 404");
        }

        report.Assert();
    }

    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void Exists(string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        foreach (var row in CanaryCatalog.Rows(t.Type))
        {
            var response = report.Scan(Host.Send(Routes.Exists, user, $"api/exists/{type}/{row.Id}"));
            var answer = response.Body.Trim();

            if (access.Sees(user, row))
            {
                if (!response.IsSuccess || answer != "true")
                    report.Status(response, "200 true for " + row);
            }
            else
            {
                if (response.IsSuccess && answer == "true")
                    report.Leak(response, "confirms that a hidden row exists: " + row);
                else if (!response.IsDenied && !(response.IsSuccess && answer == "false"))
                    report.Status(response, "401, 403, 404 or 200 false for " + row);
            }
        }

        report.Assert();
    }

    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void LiteModels(string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        //One request per row: a hidden row must not be answered, and must not hide the answer of the others
        foreach (var row in CanaryCatalog.Rows(t.Type))
        {
            var response = report.Scan(Host.Send(Routes.LiteModels, user, "api/liteModels", new[] { new { EntityType = type, id = row.Id } }));

            if (access.Sees(user, row))
            {
                if (!response.IsSuccess)
                    report.Status(response, "200 for " + row);
                else //The text of a visible row is visible, whatever the property rules say
                    report.Missing(response, [row.Marker(t.ToStringField)]);
            }
            else
            {
                if (!response.IsDenied)
                    report.Status(response, "401, 403 or 404 for " + row);
            }
        }

        report.Assert();
    }
}

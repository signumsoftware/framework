namespace Signum.Canary.Test.AccessPaths;

/// <summary>
/// QueryController: the paths that go through the LINQ provider. These were always right, they are the reference.
/// </summary>
public class QueryTests
{
    static CanaryHost Host => CanaryHost.Current;

    static object QueryRequest(string queryKey, params string[] columns) => new
    {
        queryKey,
        groupResults = false,
        filters = Array.Empty<object>(),
        orders = Array.Empty<object>(),
        columns = columns.Select(c => new { token = c }).ToArray(),
        pagination = new { mode = "All" },
    };

    /// <summary>The default query of the type, asking only for the columns the user can see.</summary>
    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void ExecuteQuery_VisibleColumns(string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        //Only fields of CanaryEntity are columns of the default query
        var columns = new[] { nameof(CanaryEntity.Name), nameof(CanaryEntity.Secret) }.Where(access.SeesField).ToArray();

        var response = report.Scan(Host.Send(Routes.ExecuteQuery, user, $"api/query/executeQuery/{type}", QueryRequest(type, columns)));

        if (access.TypeVisible)
        {
            if (!response.IsSuccess)
                report.Status(response, "200");
            else
                report.Missing(response, from row in Expectations.VisibleRows(user, t.Type)
                                         from field in columns
                                         select row.Marker(field));
        }
        else
        {
            if (!response.IsDenied)
                report.Status(response, "401, 403 or 404");
        }

        report.Assert();
    }

    /// <summary>The default query asking for every column, also the ones the user can not see: it may be refused, but it must not leak.</summary>
    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void ExecuteQuery_AllColumns(string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var report = new Report();

        var response = report.Scan(Host.Send(Routes.ExecuteQuery, user, $"api/query/executeQuery/{type}",
            QueryRequest(type, nameof(CanaryEntity.Name), nameof(CanaryEntity.Secret), nameof(CanaryEntity.Owner), nameof(CanaryEntity.Tenant), nameof(CanaryEntity.Published))));

        if (!access.TypeVisible && !response.IsDenied)
            report.Status(response, "401, 403 or 404");

        report.Assert();
    }

    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void AllLites(string type, string userName) =>
        Lites(Routes.AllLites, $"api/query/allLites?types={type}", type, userName);

    [Theory, MemberData(nameof(Cases.TypeAndUser), MemberType = typeof(Cases))]
    public void FindLiteLike(string type, string userName) =>
        Lites(Routes.FindLiteLike, $"api/query/findLiteLike?types={type}&subString={CanaryMarker.Prefix}&count=100", type, userName);

    static void Lites(string route, string url, string type, string userName)
    {
        var t = Cases.Type(type);
        var user = Cases.User(userName);
        var access = Expectations.For(user, t.Type);
        var toStringField = Expectations.ToStringField(t.Type);
        var report = new Report();

        var response = report.Scan(Host.Send(route, user, url));

        if (access.TypeVisible)
        {
            if (!response.IsSuccess)
                report.Status(response, "200");
            else if (access.SeesField(toStringField))
                report.Missing(response, Expectations.VisibleRows(user, t.Type).Select(row => row.Marker(toStringField)));
        }
        else
        {
            //These endpoints accept several types at once, so an empty list is a valid way to refuse one of them
            if (!response.IsDenied && !response.IsEmptyList)
                report.Status(response, "401, 403, 404 or an empty list");
        }

        report.Assert();
    }
}

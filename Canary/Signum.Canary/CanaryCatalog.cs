namespace Signum.Canary;

// The catalog is plain data: who exists and which rows every type has.
// It must NOT call any authorization code, the tests build their expectations on it.

public static class CanaryRoles
{
    /// <summary>No rules at all.</summary>
    public const string Nobody = "Nobody";
    /// <summary>The role the rule grids are written for.</summary>
    public const string Reader = "Reader";
    /// <summary>Write on every canary type: the positive control.</summary>
    public const string Writer = "Writer";
    /// <summary>The role the operation grid (Grid C) is written for. No type rules yet.</summary>
    public const string Operator = "Operator";
    /// <summary>Everything allowed.</summary>
    public const string Admin = "Admin";

    public static readonly string[] All = [Nobody, Reader, Writer, Operator, Admin];
}

public record CanaryUser(string UserName, string Role, int? Tenant)
{
    public override string ToString() => UserName;
}

public static class CanaryUsers
{
    public const string SystemUserName = "System";

    public static readonly CanaryUser Alice = new("alice", CanaryRoles.Reader, 1);
    public static readonly CanaryUser Bob = new("bob", CanaryRoles.Reader, 1);
    public static readonly CanaryUser Carol = new("carol", CanaryRoles.Reader, 2);
    public static readonly CanaryUser Wendy = new("wendy", CanaryRoles.Writer, null);
    public static readonly CanaryUser Oscar = new("oscar", CanaryRoles.Operator, null);
    public static readonly CanaryUser Nick = new("nick", CanaryRoles.Nobody, null);
    public static readonly CanaryUser Adam = new("adam", CanaryRoles.Admin, null);

    public static readonly CanaryUser[] All = [Alice, Bob, Carol, Wendy, Oscar, Nick, Adam];

    public static readonly int[] Tenants = [1, 2];

    public static CanaryUser Get(string userName) => All.SingleEx(a => a.UserName == userName);
}

public record CanaryRow(Type Type, int Id, CanaryUser Owner, bool Published)
{
    public int Tenant => Owner.Tenant!.Value;

    public string Marker(string field) => CanaryMarker.Format(Type, Id, field);

    public override string ToString() => $"{CanaryMarker.CleanName(Type)} {Id} (owner {Owner}, tenant {Tenant}, {(Published ? "published" : "unpublished")})";
}

public static class CanaryCatalog
{
    /// <summary>
    /// Six rows per type: owner alice, bob and carol, each published and unpublished.
    /// The database is generated from scratch, so the ids are known in advance (the loader checks it).
    /// </summary>
    public static List<CanaryRow> Rows(Type type)
    {
        var owners = new[] { CanaryUsers.Alice, CanaryUsers.Bob, CanaryUsers.Carol };

        return owners
            .SelectMany(o => new[] { true, false }.Select(published => (o, published)))
            .Select((p, i) => new CanaryRow(type, i + 1, p.o, p.published))
            .ToList();
    }
}

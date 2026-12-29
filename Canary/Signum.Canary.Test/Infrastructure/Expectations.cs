using Signum.Canary.GridA;
using Signum.Canary.GridB;

namespace Signum.Canary.Test.Infrastructure;

public enum Rows
{
    /// <summary>The type does not exist for the user.</summary>
    None,
    /// <summary>Only the rows the user owns.</summary>
    Mine,
    /// <summary>Only the rows of a tenant the user is member of.</summary>
    MyTenant,
    All,
}

/// <param name="HiddenFields">Fields that the user must never see, even in the rows that are visible.</param>
public record Access(Rows Rows, params string[] HiddenFields)
{
    public static readonly Access Nothing = new(Rows.None);
    public static readonly Access Everything = new(Rows.All);

    public bool TypeVisible => Rows != Rows.None;

    public bool Sees(CanaryUser? user, CanaryRow row) => Rows switch
    {
        Rows.None => false,
        Rows.All => true,
        Rows.Mine => row.Owner == user,
        Rows.MyTenant => user!.Tenant != null && row.Tenant == user.Tenant,
        _ => throw new InvalidOperationException(),
    };

    public bool SeesField(string field) => !HiddenFields.Contains(field);
}

/// <summary>
/// What every user is entitled to see in the USER INTERFACE (any HTTP request), written by hand from the rule grids.
/// IMPORTANT: this file must never call the authorization code of the Framework (TypeAuthLogic, IsAllowedFor, InCondition...),
/// otherwise a bug there would be copied into the expectation and the tests would agree with it.
/// </summary>
public static class Expectations
{
    /// <summary>The Reader column of the grids. Every canary type must have a line here.</summary>
    static readonly Dictionary<Type, Access> Reader = new()
    {
        // Grid A
        [typeof(ReadEntity)] = new(Rows.All),                                   // 2  Read
        [typeof(ReadCachedEntity)] = new(Rows.All),
        [typeof(DBReadUINoneEntity)] = new(Rows.None),                          // 4  DBReadUINone
        [typeof(DBReadUINoneCachedEntity)] = new(Rows.None),
        [typeof(NoneMineReadEntity)] = new(Rows.Mine),                          // 6  None + Mine -> Read
        [typeof(NoneMineReadCachedEntity)] = new(Rows.Mine),
        [typeof(NoneMyTenantReadEntity)] = new(Rows.MyTenant),                  // 7  None + MyTenant -> Read
        [typeof(NoneMyTenantReadCachedEntity)] = new(Rows.MyTenant),

        // Grid B
        [typeof(BigTextEntity)] = new(Rows.None),                               // DBWriteUINone
        [typeof(SecretToStringEntity)] = new(Rows.All, nameof(CanaryEntity.Secret)), // Read, property Secret None
    };

    public static Access For(CanaryUser? user, Type type)
    {
        if (user == null) //no session
            return Access.Nothing;

        switch (user.Role)
        {
            case CanaryRoles.Admin:
            case CanaryRoles.Writer:
                return Access.Everything;
            case CanaryRoles.Nobody:
            case CanaryRoles.Operator:
                return Access.Nothing;
            case CanaryRoles.Reader:
                return Reader.TryGetValue(type, out var access) ? access :
                    throw new InvalidOperationException($"No expectation written for {type.Name}. Add it to {nameof(Expectations)}.{nameof(Reader)}.");
            default:
                throw new InvalidOperationException("Unexpected role " + user.Role);
        }
    }

    /// <summary>The field that ToString returns, so the text of every lite.</summary>
    public static string ToStringField(Type type) =>
        type == typeof(SecretToStringEntity) ? nameof(CanaryEntity.Secret) :
        nameof(CanaryEntity.Name);

    public static bool Sees(CanaryUser? user, CanaryRow row) => For(user, row.Type).Sees(user, row);

    public static List<CanaryRow> VisibleRows(CanaryUser? user, Type type) =>
        CanaryCatalog.Rows(type).Where(r => Sees(user, r)).ToList();

    /// <summary>Every marker in the whole database that the user may receive.</summary>
    public static HashSet<string> AllowedMarkers(CanaryUser? user)
    {
        return (from t in CanaryLogic.Types
                let access = For(user, t.Type)
                from row in CanaryCatalog.Rows(t.Type)
                where access.Sees(user, row)
                from field in t.Fields
                where access.SeesField(field)
                select row.Marker(field)).ToHashSet();
    }
}

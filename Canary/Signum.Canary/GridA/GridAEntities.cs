namespace Signum.Canary.GridA;

// Grid A: one type per rule shape (for the Reader role), each as cached and as not cached.
// The type name IS the rule, the rules themselves are in CanaryRules.
// All types are EntityData.Master because api/fetchAll and api/query/allLites refuse Transactional types.

// Row 2: Read
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class ReadEntity : CanaryEntity { }

[EntityKind(EntityKind.Shared, EntityData.Master)]
public class ReadCachedEntity : CanaryEntity { }

// Row 4: DBReadUINone
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class DBReadUINoneEntity : CanaryEntity { }

[EntityKind(EntityKind.Shared, EntityData.Master)]
public class DBReadUINoneCachedEntity : CanaryEntity { }

// Row 6: None + Mine -> Read
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class NoneMineReadEntity : CanaryEntity { }

[EntityKind(EntityKind.Shared, EntityData.Master)]
public class NoneMineReadCachedEntity : CanaryEntity { }

// Row 7: None + MyTenant -> Read
[EntityKind(EntityKind.Shared, EntityData.Master)]
public class NoneMyTenantReadEntity : CanaryEntity { }

[EntityKind(EntityKind.Shared, EntityData.Master)]
public class NoneMyTenantReadCachedEntity : CanaryEntity { }

[AutoInit]
public static class GridAOperation
{
    public static ExecuteSymbol<ReadEntity> SaveRead;
    public static ExecuteSymbol<ReadCachedEntity> SaveReadCached;
    public static ExecuteSymbol<DBReadUINoneEntity> SaveDBReadUINone;
    public static ExecuteSymbol<DBReadUINoneCachedEntity> SaveDBReadUINoneCached;
    public static ExecuteSymbol<NoneMineReadEntity> SaveNoneMineRead;
    public static ExecuteSymbol<NoneMineReadCachedEntity> SaveNoneMineReadCached;
    public static ExecuteSymbol<NoneMyTenantReadEntity> SaveNoneMyTenantRead;
    public static ExecuteSymbol<NoneMyTenantReadCachedEntity> SaveNoneMyTenantReadCached;
}

namespace Signum.Canary.GridA;

public static class GridALogic
{
    public static void Start(SchemaBuilder sb)
    {
        if (sb.AlreadyDefined(MethodBase.GetCurrentMethod()))
            return;

        CanaryLogic.Register(sb, GridAOperation.SaveRead, cached: false);
        CanaryLogic.Register(sb, GridAOperation.SaveReadCached, cached: true);

        CanaryLogic.Register(sb, GridAOperation.SaveDBReadUINone, cached: false);
        CanaryLogic.Register(sb, GridAOperation.SaveDBReadUINoneCached, cached: true);

        CanaryLogic.Register(sb, GridAOperation.SaveNoneMineRead, cached: false);
        CanaryLogic.Register(sb, GridAOperation.SaveNoneMineReadCached, cached: true);

        CanaryLogic.Register(sb, GridAOperation.SaveNoneMyTenantRead, cached: false);
        CanaryLogic.Register(sb, GridAOperation.SaveNoneMyTenantReadCached, cached: true);
    }
}

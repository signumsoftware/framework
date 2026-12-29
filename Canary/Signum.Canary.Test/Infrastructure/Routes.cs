namespace Signum.Canary.Test.Infrastructure;

/// <summary>
/// The routes that have test cases. <see cref="CanaryHost.Send"/> takes one of these constants,
/// and RouteCoverageTests fails for every route of the host that is neither here nor in the exemption list.
/// </summary>
public static class Routes
{
    public const string Entity = "GET api/entity/{type}/{id}";
    public const string EntityPack = "GET api/entityPack/{type}/{id}";
    public const string FetchAll = "GET api/fetchAll/{typeName}";
    public const string Exists = "GET api/exists/{type}/{id}";
    public const string LiteModels = "POST api/liteModels";

    public const string ExecuteQuery = "POST api/query/executeQuery/{queryKey}";
    public const string AllLites = "GET api/query/allLites";
    public const string FindLiteLike = "GET api/query/findLiteLike";

    public const string ExecuteLite = "POST api/operation/executeLite/{operationKey}";
    public const string ExecuteEntity = "POST api/operation/executeEntity/{operationKey}";
    public const string ExecuteMultiple = "POST api/operation/executeMultiple/{operationKey}";
    public const string DeleteLite = "POST api/operation/deleteLite/{operationKey}";
    public const string DeleteMultiple = "POST api/operation/deleteMultiple/{operationKey}";

    public const string DownloadEmbeddedFilePath = "GET api/files/downloadEmbeddedFilePath/{rootType}/{id}";

    public static readonly string[] Covered =
    [
        Entity,
        EntityPack,
        FetchAll,
        Exists,
        LiteModels,
        ExecuteQuery,
        AllLites,
        FindLiteLike,
        ExecuteLite,
        ExecuteEntity,
        ExecuteMultiple,
        DeleteLite,
        DeleteMultiple,
        DownloadEmbeddedFilePath,
    ];
}

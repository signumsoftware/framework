namespace Signum.Canary.Test.AccessPaths;

/// <summary>
/// Routes of the host that have no test cases yet, each with the reason. The list is meant to shrink:
/// when a phase adds test cases for a route, the route moves to <see cref="Routes.Covered"/>.
/// </summary>
public static class RouteExemptions
{
    const string EntityPaths = "Next phase (entity paths): same expectations as api/entity, not written yet";
    const string QueryPaths = "Next phase (query paths): same expectations as api/query/executeQuery, not written yet";
    const string Operations = "Phase Grid C: needs the operation grid and the Operator role";
    const string FileEntities = "Phase Grid B: needs FileEntity / FilePathEntity in the schema (the module is not started yet)";
    const string Uploads = "Phase Grid B: writes a file, returns nothing stored. Needs a test for writing into a file type of a hidden type";
    const string Login = "Authentication itself, not authorization of data. Needs its own tests (lockout, token, cookie)";
    const string AuthAdmin = "Phase permissions: must be refused to everybody but Admin, needs a permission expectation table";
    const string Cache = "Phase permissions: must be refused to everybody but Admin, needs a permission expectation table";
    const string Reflection = "Phase metadata: returns types, properties and operations, no rows. Needs a metadata expectation table (hidden types and properties must not be listed)";
    const string NoData = "Returns no entity data (culture, client errors, change log and visual tip state of the current user)";
    const string NotStarted = "Controller of a module that Canary does not start (it comes with a referenced assembly). Reachable anyway: needs a test that it is refused";

    public static readonly Dictionary<string, string> All = new()
    {
        // EntitiesController
        ["GET api/entityPackLight/{type}/{id}"] = EntityPaths,
        ["POST api/entityPackEntity"] = EntityPaths + " (the entity comes in the request: tests what is added to it)",
        ["POST api/validateEntity"] = EntityPaths + " (the entity comes in the request: validation messages could name hidden rows)",
        ["POST api/cascadeDelete/references"] = EntityPaths + " (lists what references an entity: a way to see hidden rows)",

        // QueryController
        ["GET api/query/description/{queryName}"] = Reflection,
        ["GET api/query/queryEntity/{queryName}"] = Reflection,
        ["POST api/query/parseTokens"] = Reflection,
        ["POST api/query/subTokens"] = Reflection,
        ["POST api/query/entities/{queryKey}"] = QueryPaths,
        ["POST api/query/lites/{queryKey}"] = QueryPaths,
        ["POST api/query/queryValue/{queryKey}"] = QueryPaths + " (count of hidden rows)",

        // OperationController
        ["ANY (conventional) Signum.API.Controllers.OperationController.ForeachNDJson (Signum)"] = "Public helper method of OperationController without route attribute: not reachable with MapControllers, should not be public",
        ["POST api/operation/construct/{operationKey}"] = Operations,
        ["POST api/operation/constructFromEntity/{operationKey}"] = Operations,
        ["POST api/operation/constructFromLite/{operationKey}"] = Operations,
        ["POST api/operation/constructFromMany/{operationKey}"] = Operations,
        ["POST api/operation/constructFromMultiple/{operationKey}"] = Operations,
        ["POST api/operation/deleteEntity/{operationKey}"] = Operations,
        ["POST api/operation/deleteLite/{operationKey}"] = Operations,
        ["POST api/operation/deleteMultiple/{operationKey}"] = Operations,
        ["POST api/operation/executeEntity/{operationKey}"] = Operations,
        ["POST api/operation/executeLite/{operationKey}"] = Operations,
        ["POST api/operation/executeLiteWithProgress/{operationKey}"] = Operations,
        ["POST api/operation/executeMultiple/{operationKey}"] = Operations,
        ["POST api/operation/stateCanExecutes"] = Operations,

        // ReflectionController
        ["GET api/reflection/types"] = Reflection,
        ["GET api/reflection/typeEntity/{typeName}"] = Reflection,
        ["GET api/reflection/enumEntities/{typeName}"] = Reflection,
        ["GET api/reflection/typeInDomains"] = Reflection,

        // FilesController
        ["GET api/files/downloadFile/{fileId}"] = FileEntities,
        ["GET api/files/downloadFilePath/{filePathId}"] = FileEntities,
        ["POST api/files/startUpload"] = Uploads,
        ["POST api/files/uploadChunk"] = Uploads,
        ["POST api/files/finishUpload"] = Uploads,
        ["POST api/files/abortUpload"] = Uploads,

        // AuthController
        ["POST api/auth/login"] = Login,
        ["POST api/auth/loginFromCookie"] = Login,
        ["GET api/auth/loginFromApiKey"] = Login,
        ["GET api/auth/relogin"] = Login,
        ["GET api/auth/currentUser"] = Login,
        ["POST api/auth/logout"] = Login,
        ["POST api/auth/ChangePassword"] = Login,

        // AuthAdminController
        ["GET api/authAdmin/downloadAuthRules"] = AuthAdmin,
        ["GET api/authAdmin/typeRules/{roleId}"] = AuthAdmin,
        ["POST api/authAdmin/typeRules"] = AuthAdmin,
        ["GET api/authAdmin/propertyRules/{typeName}/{roleId}"] = AuthAdmin,
        ["POST api/authAdmin/propertyRules"] = AuthAdmin,
        ["GET api/authAdmin/queryRules/{typeName}/{roleId}"] = AuthAdmin,
        ["POST api/authAdmin/queryRules"] = AuthAdmin,
        ["GET api/authAdmin/operationRules/{typeName}/{roleId}"] = AuthAdmin,
        ["POST api/authAdmin/operationRules"] = AuthAdmin,
        ["GET api/authAdmin/permissionRules/{roleId}"] = AuthAdmin,
        ["POST api/authAdmin/permissionRules"] = AuthAdmin,
        ["POST api/authAdmin/trivialMergeRole"] = AuthAdmin,

        // CacheController
        ["GET api/cache/view"] = Cache,
        ["POST api/cache/enable"] = Cache,
        ["POST api/cache/disable"] = Cache,
        ["POST api/cache/clear"] = Cache,
        ["POST api/cache/invalidateTable"] = Cache,
        ["POST api/cache/invalidateAll"] = Cache,

        // Culture, client errors, change log, visual tips
        ["GET api/culture/cultures"] = NoData,
        ["GET api/culture/currentCulture"] = NoData,
        ["POST api/culture/setCurrentCulture"] = NoData,
        ["POST api/registerClientError"] = NoData,
        ["GET api/changelog/getLastDate"] = NoData,
        ["POST api/changelog/updateLastDate"] = NoData,
        ["GET api/visualtip/getConsumed"] = NoData,
        ["POST api/visualtip/consume"] = NoData,

        // Modules that are not started: Authorization.BaseAD, Map, Omnibox, UserAssets
        ["GET api/findADUsers"] = NotStarted,
        ["POST api/createADUser"] = NotStarted,
        ["GET api/map/types"] = NotStarted,
        ["GET api/map/operations/{typeName}"] = NotStarted,
        ["POST api/omnibox"] = NotStarted,
        ["POST api/userAssets/export"] = NotStarted,
        ["POST api/userAssets/import"] = NotStarted,
        ["POST api/userAssets/importPreview"] = NotStarted,
        ["POST api/userAssets/parseDate"] = NotStarted,
        ["POST api/userAssets/parseFilters"] = NotStarted,
        ["POST api/userAssets/stringifyDate"] = NotStarted,
        ["POST api/userAssets/stringifyFilters"] = NotStarted,
    };
}

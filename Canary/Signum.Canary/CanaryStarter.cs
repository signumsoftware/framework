using Signum.API;
using Signum.Authorization.AuthToken;
using Signum.Cache;
using Signum.Canary.GridB;
using Signum.Files;

namespace Signum.Canary;

/// <summary>
/// Starts the engine for the Canary application: the minimum set of modules needed to attack authorization over HTTP.
/// New modules (Mailing, Processes, UserAssets...) are added here in later phases.
/// </summary>
public static class CanaryStarter
{
    public static AuthTokenConfigurationEmbedded AuthTokens = new AuthTokenConfigurationEmbedded();

    public static void Start(string connectionString, WebServerBuilder? wsb, string filesRoot)
    {
        SchemaBuilder sb = new SchemaBuilder { WebServerBuilder = wsb };

        if (connectionString.Contains("Data Source"))
        {
            var sqlVersion = SqlServerVersionDetector.Detect(connectionString, SqlServerVersion.SqlServer2017);
            Connector.Default = new SqlServerConnector(connectionString, sb.Schema, sqlVersion);
        }
        else
        {
            var postgreeVersion = PostgresVersionDetector.Detect(connectionString, null);
            Connector.Default = new PostgreSqlConnector(connectionString, sb.Schema, postgreeVersion);
        }

        sb.Schema.Version = typeof(CanaryStarter).Assembly.GetName().Version!;

        MixinDeclarations.Register<BigStringEmbedded, BigStringMixin>();

        sb.Schema.Settings.FieldAttributes((ExceptionEntity e) => e.User).Replace(new ImplementedByAttribute(typeof(UserEntity)));
        sb.Schema.Settings.FieldAttributes((OperationLogEntity e) => e.User).Replace(new ImplementedByAttribute(typeof(UserEntity)));

        BigStringLogic.RegisterAll<ExceptionEntity>(sb, new BigStringConfiguration(BigStringMode.Database, null));
        BigStringLogic.RegisterAll<OperationLogEntity>(sb, new BigStringConfiguration(BigStringMode.Database, null));
        GridBLogic.ConfigureBigStrings(sb, filesRoot);

        if (wsb != null)
            SignumServer.Start(wsb);

        CacheLogic.Start(sb, withSqlDependency: false, serverBroadcast: null);

        TypeLogic.Start(sb);
        OperationLogic.Start(sb);
        ExceptionLogic.Start(sb);
        QueryLogic.Start(sb);

        CultureInfoLogic.Start(sb);
        FilePathEmbeddedLogic.Start(sb);
        BigStringLogic.Start(sb);

        AuthLogic.Start(sb, CanaryUsers.SystemUserName, null);
        AuthLogic.StartAllModules(sb, () => AuthTokens);

        CanaryLogic.Start(sb);

        sb.Schema.OnSchemaCompleted();
    }
}

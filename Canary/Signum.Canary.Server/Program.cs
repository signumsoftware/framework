using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Signum.API;
using Signum.API.Filters;
using Signum.Authorization;
using Signum.Cache;
using Signum.Engine.Maps;
using Signum.Files;
using Signum.Utilities;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Signum.Canary.Server;

public class Program
{
    public static void Main(string[] args)
    {
        var app = CreateApp(args);

        if (args.Contains("load"))
        {
            CanaryEnvironment.GenerateAndLoad(app.Configuration.GetValue<string?>("CanaryUserPassword"));
            return;
        }

        if (args.Contains("exportRules"))
        {
            //Writes the rules of the database as AuthRules.xml in the current directory, to replace Signum.Canary/AuthRules.xml
            Schema.Current.Initialize();
            using (AuthLogic.Disable())
                AuthLogic.ExportRules().Save("AuthRules.xml");
            return;
        }

        app.Run();
    }

    /// <summary>
    /// Builds the host and starts the engine, without listening yet. Used by Main and, in process, by Signum.Canary.Test.
    /// </summary>
    public static WebApplication CreateApp(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            //The same application parts and appsettings.json whether the host is started by 'dotnet run' or by the tests
            ApplicationName = typeof(Program).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddUserSecrets<Program>(optional: true);

        builder.Services
            .AddMvc(options => options.AddSignumGlobalFilters())
            .AddApplicationPart(typeof(SignumServer).Assembly)
            .AddApplicationPart(typeof(AuthServer).Assembly)
            .AddApplicationPart(typeof(FilesServer).Assembly)
            .AddApplicationPart(typeof(CacheServer).Assembly)
            .AddJsonOptions(options => options.AddSignumJsonConverters());
        builder.Services.AddSignumValidation();

        var app = builder.Build();

        var connectionString = app.Configuration.GetConnectionString("Canary") ?? throw new InvalidOperationException("ConnectionStrings:Canary is not set");

        CanaryEnvironment.EnsureDatabase(connectionString);

        CanaryStarter.Start(
            connectionString,
            wsb: new WebServerBuilder
            {
                WebApplication = app,
                AuthTokenEncryptionKey = app.Configuration.GetValue<string?>("AuthTokenEncryptionKey") ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(32)),
                MachineName = app.Configuration.GetValue<string?>("ServerName"),
                DefaultCulture = CultureInfo.GetCultureInfo("en"),
            },
            filesRoot: app.Configuration.GetValue<string?>("FilesRoot") ?? Path.Combine(AppContext.BaseDirectory, "CanaryFiles"));

        Statics.SessionFactory = new ScopeSessionFactory(new VoidSessionFactory());

        app.UseRouting();
        app.MapControllers();

        SignumInitializeFilterAttribute.InitializeDatabase = () =>
        {
            Schema.Current.Initialize();
            using (AuthLogic.Disable())
                Schema.Current.Initialize();
        };

        return app;
    }
}

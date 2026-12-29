using Microsoft.Data.SqlClient;
using Signum.Engine;
using Signum.Engine.Maps;
using System;

namespace Signum.Canary.Server;

public static class CanaryEnvironment
{
    /// <summary>
    /// Creates the (empty) SQL Server database if it does not exist. Call it before <see cref="CanaryStarter.Start"/>.
    /// A Postgres database has to exist already.
    /// </summary>
    public static void EnsureDatabase(string connectionString)
    {
        if (!connectionString.Contains("Data Source"))
            return;

        var csb = new SqlConnectionStringBuilder(connectionString);
        var databaseName = csb.InitialCatalog;
        AssertCanaryDatabase(databaseName);
        csb.InitialCatalog = "master";

        using var con = new SqlConnection(csb.ConnectionString);
        con.Open();

        using var cmd = con.CreateCommand();
        cmd.CommandText = "IF DB_ID(@name) IS NULL BEGIN DECLARE @sql nvarchar(400) = N'CREATE DATABASE ' + QUOTENAME(@name); EXEC(@sql); END";
        cmd.Parameters.AddWithValue("@name", databaseName);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Drops and generates the whole schema and loads the canary data. Call it after <see cref="CanaryStarter.Start"/>.
    /// Everything in the database is lost, so it only accepts a database with "Canary" in its name.
    /// </summary>
    public static void GenerateAndLoad(string? userPassword)
    {
        AssertCanaryDatabase(Connector.Current.DatabaseName());

        Administrator.TotalGeneration(interactive: false);

        Schema.Current.Initialize();

        (Connector.Current as PostgreSqlConnector)?.ReloadTypes();

        CanaryLoader.Load(userPassword);
    }

    static void AssertCanaryDatabase(string databaseName)
    {
        if (!databaseName.Contains("Canary", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Canary drops and generates its database on every run. Refusing to use '{databaseName}': the database name has to contain 'Canary'.");
    }
}

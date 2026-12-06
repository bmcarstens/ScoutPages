using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Data;

public static class DatabaseSetup
{
    public static string MigrationsAssemblyFor(string provider) => Normalize(provider) switch
    {
        "sqlserver" => "ScoutPages.Migrations.SqlServer",
        "mysql" => "ScoutPages.Migrations.MySql",
        "postgres" => "ScoutPages.Migrations.PostgreSql",
        _ => "ScoutPages.Migrations.Sqlite"
    };

    public static string Normalize(string? provider) => (provider ?? "sqlite").Trim().ToLowerInvariant() switch
    {
        "mssql" or "sqlserver" or "sql server" or "azuresql" => "sqlserver",
        "mysql" or "mariadb" => "mysql",
        "postgres" or "postgresql" or "npgsql" => "postgres",
        _ => "sqlite"
    };

    public static DbContextOptionsBuilder UseConfiguredDatabase(this DbContextOptionsBuilder opt, DatabaseSettings db)
    {
        var provider = Normalize(db.Provider);
        var asm = MigrationsAssemblyFor(provider);
        switch (provider)
        {
            case "sqlserver":
                opt.UseSqlServer(db.ConnectionString, o => o.MigrationsAssembly(asm));
                break;
            case "mysql":
                opt.UseMySQL(db.ConnectionString, o => o.MigrationsAssembly(asm));
                break;
            case "postgres":
                opt.UseNpgsql(db.ConnectionString, o => o.MigrationsAssembly(asm));
                break;
            default:
                EnsureSqliteDirectory(db.ConnectionString);
                opt.UseSqlite(db.ConnectionString, o => o.MigrationsAssembly(asm));
                break;
        }
        return opt;
    }

    private static void EnsureSqliteDirectory(string cs)
    {
        try
        {
            var b = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cs);
            var dir = Path.GetDirectoryName(Path.GetFullPath(b.DataSource));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        }
        catch { /* in-memory or unusual connection strings */ }
    }
}

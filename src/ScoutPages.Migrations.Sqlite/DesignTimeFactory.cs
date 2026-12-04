using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Migrations.Sqlite;

/// <summary>Used only by "dotnet ef migrations add" to generate Sqlite migrations.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>();
        opts.UseConfiguredDatabase(new DatabaseSettings { Provider = "sqlite", ConnectionString = "Data Source=design.db" });
        return new AppDbContext(opts.Options);
    }
}

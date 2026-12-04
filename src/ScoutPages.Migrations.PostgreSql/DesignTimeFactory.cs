using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Migrations.PostgreSql;

/// <summary>Used only by "dotnet ef migrations add" to generate PostgreSql migrations.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>();
        opts.UseConfiguredDatabase(new DatabaseSettings { Provider = "postgres", ConnectionString = "Host=localhost;Database=scoutpages;Username=postgres;Password=x" });
        return new AppDbContext(opts.Options);
    }
}

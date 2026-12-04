using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Migrations.MySql;

/// <summary>Used only by "dotnet ef migrations add" to generate MySql migrations.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>();
        opts.UseConfiguredDatabase(new DatabaseSettings { Provider = "mysql", ConnectionString = "Server=localhost;Database=scoutpages;User=root;Password=x" });
        return new AppDbContext(opts.Options);
    }
}

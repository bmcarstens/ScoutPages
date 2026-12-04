using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Migrations.SqlServer;

/// <summary>Used only by "dotnet ef migrations add" to generate SqlServer migrations.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>();
        opts.UseConfiguredDatabase(new DatabaseSettings { Provider = "sqlserver", ConnectionString = "Server=localhost;Database=scoutpages;Trusted_Connection=True;TrustServerCertificate=True" });
        return new AppDbContext(opts.Options);
    }
}

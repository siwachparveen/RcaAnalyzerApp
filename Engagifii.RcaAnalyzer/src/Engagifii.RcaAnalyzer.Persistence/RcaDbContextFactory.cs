using Engagifii.RcaAnalyzer.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace Engagifii.RcaAnalyzer.Persistence;

/// <summary>Design-time factory for EF tools. Defaults to Sqlite; set Database__Provider=SqlServer for SQL Server generation.</summary>
public sealed class RcaDbContextFactory : IDesignTimeDbContextFactory<RcaDbContext>
{
    public RcaDbContext CreateDbContext(string[] args)
    {
        var provider = Environment.GetEnvironmentVariable("Database__Provider") ?? "Sqlite";
        var connection = Environment.GetEnvironmentVariable("Database__ConnectionString");
        var optionsBuilder = new DbContextOptionsBuilder<RcaDbContext>();

        if (string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            connection ??= "Server=(localdb)\\mssqllocaldb;Database=RcaAnalyzer_Design;Trusted_Connection=True;TrustServerCertificate=True";
            optionsBuilder.UseSqlServer(connection);
        }
        else
        {
            connection ??= "Data Source=rca-design.db";
            optionsBuilder.UseSqlite(connection);
        }

        return new RcaDbContext(optionsBuilder.Options);
    }
}

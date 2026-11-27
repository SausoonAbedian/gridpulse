using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GridPulse.Processing.Data;

/// <summary>Lets `dotnet ef` create migrations without starting the host (and the bus).</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<GridPulseDbContext>
{
    public GridPulseDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("GRIDPULSE_DESIGN_CONNECTION")
            ?? "Host=localhost;Port=5433;Database=gridpulse;Username=gridpulse;Password=gridpulse";

        var options = new DbContextOptionsBuilder<GridPulseDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new GridPulseDbContext(options);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace WagoCloudDeviceSimulator.Data;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<SimulatorDbContext>
{
    public SimulatorDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SimulatorDbContext>()
            .UseSqlite("Data Source=App_Data/simulator.db")
            .Options;
        return new SimulatorDbContext(options);
    }
}

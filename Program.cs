using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.WindowsServices;
using WagoCloudDeviceSimulator.Data;
using WagoCloudDeviceSimulator.Services;
using WagoCloudDeviceSimulator.Transports;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null
});
builder.Services.AddWindowsService(options =>
{
    var serviceName = builder.Configuration["WindowsService:ServiceName"];
    if (!string.IsNullOrWhiteSpace(serviceName))
        options.ServiceName = serviceName;
});

var connectionString = builder.Configuration.GetConnectionString("Simulator")
    ?? throw new InvalidOperationException("Connection string 'Simulator' is missing.");
var sqliteBuilder = new SqliteConnectionStringBuilder(connectionString);
if (!Path.IsPathRooted(sqliteBuilder.DataSource))
    sqliteBuilder.DataSource = Path.GetFullPath(
        Path.Combine(builder.Environment.ContentRootPath, sqliteBuilder.DataSource));
Directory.CreateDirectory(Path.GetDirectoryName(sqliteBuilder.DataSource)!);

builder.Services.AddDbContextFactory<SimulatorDbContext>(options =>
    options.UseSqlite(sqliteBuilder.ToString()));
builder.Services.AddControllersWithViews()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)));
builder.Services.AddSingleton<ISimulatorConfigurationStore, SqliteConfigurationStore>();
builder.Services.AddSingleton<TelemetryTransportFactory>();
builder.Services.AddSingleton<DeviceManager>();
builder.Services.AddHostedService<DeviceManagerHostedService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<ApiExceptionMiddleware>();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;

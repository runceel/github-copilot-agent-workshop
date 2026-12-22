using System.Text.Json.Serialization;
using Api.Inventory;
using Api.Parts;
using Api.Backup;
using Inventory.Application;
using Inventory.Infrastructure;
using Parts.Application;
using Parts.Infrastructure;

if (args.Length > 0 && args[0] == "--backup")
{
    Environment.ExitCode = await BackupCommand.RunAsync(args);
    return;
}
if (args.Length > 0 && args[0] == "--restore")
{
    Environment.ExitCode = await RestoreCommand.RunAsync(args);
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNameCaseInsensitive = false;
    options.SerializerOptions.AllowDuplicateProperties = false;
    options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
});

// DBは src\backend\data に保存する。ContentRootは dotnet run --project で起動したApiプロジェクトのフォルダー。
// テストでは構成 ConnectionStrings:Parts / ConnectionStrings:Inventory で接続先を差し替える。
var dataDirectory = Path.GetFullPath(Path.Combine(builder.Environment.ContentRootPath, "..", "data"));
var partsConnectionString = ResolveConnectionString("Parts", "parts.db");
var inventoryConnectionString = ResolveConnectionString("Inventory", "inventory.db");

builder.Services.AddPartsApplication().AddPartsInfrastructure(partsConnectionString);
builder.Services.AddInventoryApplication().AddInventoryInfrastructure(inventoryConnectionString);

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();

app.Logger.LogInformation("Parts DB: {ConnectionString}", partsConnectionString);
app.Logger.LogInformation("Inventory DB: {ConnectionString}", inventoryConnectionString);
await app.Services.InitializePartsDatabaseAsync();
await app.Services.InitializeInventoryDatabaseAsync();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapParts();
app.MapInventory();
app.MapLocations();
app.Run();

string ResolveConnectionString(string name, string fileName)
{
    var configured = builder.Configuration.GetConnectionString(name);
    if (!string.IsNullOrWhiteSpace(configured))
    {
        return configured;
    }

    Directory.CreateDirectory(dataDirectory);
    return $"Data Source={Path.Combine(dataDirectory, fileName)}";
}
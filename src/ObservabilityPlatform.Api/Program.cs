using ObservabilityPlatform.Api.Hosting;
using ObservabilityPlatform.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatformApi();

var app = builder.Build();
app.UsePlatformApi();

await app.Services.ApplyDatabaseMigrationsIfEnabledAsync();
await app.RunAsync();

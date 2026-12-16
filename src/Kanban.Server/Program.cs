var builder = WebApplication.CreateBuilder(args);
// Suppress request URL logging; future auth endpoints contain sensitive query values.
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
var app = builder.Build();
app.MapGet("/health/live", () => Results.Text("live"));
// No database/configuration/authentication has been initialized at Phase 0.
app.MapGet("/health/ready", () => Results.StatusCode(503));
app.UseDefaultFiles();
app.UseStaticFiles();
app.Run();

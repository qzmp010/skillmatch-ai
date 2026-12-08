using SkillMatch.Api.Endpoints;
using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Connection string comes from .NET user-secrets (D21); committed appsettings hold no credentials.
var connectionString = builder.Configuration.GetConnectionString("SkillMatch");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:SkillMatch is not configured. Set it with dotnet user-secrets (see README).");
}

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddSkillMatchPersistence(connectionString);
builder.Services.AddSkillMatchHealth(builder.Configuration);

var app = builder.Build();

// Kestrel listens HTTP-only on 127.0.0.1:5080 (appsettings "Kestrel"); no HTTPS redirection, loopback only.
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGroup("/api").MapHealthEndpoints();

app.Run();

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;

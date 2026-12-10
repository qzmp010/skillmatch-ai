using SkillMatch.Api.Endpoints;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.Infrastructure.Extraction;
using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Connection string comes from .NET user-secrets (D21); committed appsettings hold no credentials.
var connectionString = builder.Configuration.GetConnectionString("SkillMatch");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings:SkillMatch is not configured. Set it with dotnet user-secrets (see README).");
}

// The isolated evaluation database (SM-06, D87) is never the application's ordinary database.
EvaluationDatabaseGuard.RejectForOrdinaryUse(connectionString);

// Bounded request bodies (SECURITY): the largest valid payload is far below this.
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 1_000_000);
builder.Services.AddProblemDetails();
// Malformed request bodies are client errors (400 ProblemDetails) in every environment, never a 500.
builder.Services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddOpenApi();
builder.Services.AddSkillMatchPersistence(connectionString);
builder.Services.AddSkillMatchHealth(builder.Configuration);
builder.Services.AddSkillMatchMatching(builder.Configuration);
// Claude skill extraction (SM-05): suggestion-only; a missing API key never prevents startup.
builder.Services.AddSkillMatchExtraction();
// Read-only evaluation results (SM-06): artifacts/evaluation under the repository root. Evaluation:ResultsRoot (optional,
// trusted backend configuration; must be an existing absolute directory, D92) only relocates the folder that is read; the
// runner, freeze and held-out evaluation path are not registered here.
var resultsRoot = builder.Configuration["Evaluation:ResultsRoot"] is { Length: > 0 } configuredRoot ? configuredRoot : FindRepositoryRoot(builder.Environment.ContentRootPath);
builder.Services.AddSingleton(new EvaluationResultsReader(resultsRoot));

var app = builder.Build();

// Load the held-out guard at startup so an invalid split file is logged immediately (matching then fails closed).
_ = app.Services.GetRequiredService<HeldOutProjectGuard>();

// Kestrel listens HTTP-only on 127.0.0.1:5080 (appsettings "Kestrel"); no HTTPS redirection, loopback only.
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGroup("/api")
    .MapHealthEndpoints()
    .MapEmployeeEndpoints()
    .MapProjectEndpoints()
    .MapSkillEndpoints()
    .MapMatchEndpoints()
    .MapEmbeddingEndpoints()
    .MapExtractionEndpoints()
    .MapEvaluationEndpoints();

app.Run();

static string FindRepositoryRoot(string start)
{
    foreach (var origin in new[] { start, AppContext.BaseDirectory })
    {
        for (var dir = new DirectoryInfo(origin); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SkillMatch.slnx")))
            {
                return dir.FullName;
            }
        }
    }

    return start;
}

/// <summary>Entry point marker for WebApplicationFactory in integration tests.</summary>
public partial class Program;

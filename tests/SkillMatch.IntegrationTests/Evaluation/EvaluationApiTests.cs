using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using SkillMatch.Core.Evaluation;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.IntegrationTests.Health;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.Evaluation;

/// <summary>Read-only evaluations API over a TEST-ONLY artifacts folder (synthetic summary written by the test).</summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class EvaluationApiTests(TestDatabase database)
{
    private static EvaluationSummary Summary(string runId, string kind, string status) => new(
        EvaluationSummary.CurrentFormat, runId, kind, kind == EvaluationProtocol.KindDevelopment ? "dev" : "test", status,
        new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 10, 0, 1, 0, TimeSpan.Zero),
        new RunIdentity("h", "h", null, null, null, null),
        new RunConfiguration("eligibility-v1", "scoring-v1", "metrics-v1", "eval-runner-v1", 5, 2, 0.60m, 0.40m, "m", "d", "tmpl-v1", 768, 5, "skillmatch_test", []),
        new RunDataset("synthetic-v1", "x", 1, 1, "l", "s", "i"), [], null, null, null, ["fixture"], [], null,
        new FreezeEnvironment("rt", "os", "arch", 1, [], null));

    [Fact]
    public async Task Lists_and_serves_valid_runs_only_and_never_executes_anything()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Directory.CreateTempSubdirectory("skillmatch-eval-api-").FullName;
        try
        {
            const string devId = "20261210T000000Z-dev-development-aaaaaaaaaaaa";
            const string failedId = "20261210T000100Z-test-formal-bbbbbbbbbbbb";
            Write(root, Path.Combine("dev", devId), Summary(devId, EvaluationProtocol.KindDevelopment, EvaluationProtocol.StatusCompleted));
            Write(root, failedId, Summary(failedId, EvaluationProtocol.KindFormal, EvaluationProtocol.StatusFailed));
            Write(root, "20261210T000200Z-test-formal-cccccccccccc", Summary("20261210T000200Z-test-formal-dddddddddddd", EvaluationProtocol.KindFormal, EvaluationProtocol.StatusCompleted)); // ID mismatch
            Directory.CreateDirectory(Path.Combine(root, "artifacts", "evaluation", "not-a-run"));

            // A symbolic link with a valid run ID pointing at a valid run elsewhere is never followed.
            var outside = Directory.CreateTempSubdirectory("skillmatch-eval-outside-").FullName;
            const string linkedId = "20261210T000300Z-test-formal-eeeeeeeeeeee";
            File.WriteAllText(Path.Combine(outside, "summary.json"), EvaluationJson.Serialize(Summary(linkedId, EvaluationProtocol.KindFormal, EvaluationProtocol.StatusFailed)));
            Directory.CreateSymbolicLink(Path.Combine(root, "artifacts", "evaluation", linkedId), outside);

            await using var factory = DomainTestSupport.CreateFactory(database).WithWebHostBuilder(b => b.UseSetting("Evaluation:ResultsRoot", root));
            using var client = factory.CreateClient();
            using var list = await client.GetAsync("/api/evaluations", ct);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            var runs = (await DomainTestSupport.ReadJsonAsync(list, ct)).EnumerateArray().Select(e => e.GetProperty("runId").GetString()).ToList();
            Assert.Equal(new[] { devId, failedId }.Order(), runs.Order());

            using var detail = await client.GetAsync($"/api/evaluations/{failedId}", ct);
            Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
            Assert.Equal("failed", (await DomainTestSupport.ReadJsonAsync(detail, ct)).GetProperty("status").GetString());

            foreach (var bad in new[] { "not-a-run", "..%2F..%2Fetc", "20261210T000200Z-test-formal-cccccccccccc", "20261210T000300Z-test-formal-eeeeeeeeeeee" })
            {
                using var r = await client.GetAsync($"/api/evaluations/{bad}", ct);
                Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            }

            using var smoke = await client.GetAsync("/api/evaluations/extraction-smoke", ct);
            Assert.Equal(HttpStatusCode.NotFound, smoke.StatusCode);
            using var post = await client.PostAsync("/api/evaluations", null, ct);
            Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
            Directory.Delete(outside, recursive: true);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void Write(string root, string relative, EvaluationSummary summary)
    {
        var dir = Path.Combine(root, EvaluationArtifacts.RootRelative, relative);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "summary.json"), EvaluationJson.Serialize(summary));
    }
}

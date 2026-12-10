using System.Collections.Concurrent;
using SkillMatch.Infrastructure.Extraction;

namespace SkillMatch.IntegrationTests.Infrastructure;

/// <summary>
/// TEST-ONLY generative AI provider: returns a scripted outcome, counts calls and records the texts it receives.
/// It never contacts any network service and is never used outside tests.
/// </summary>
public sealed class FakeGenerativeAiProvider : IGenerativeAiProvider
{
    public const string Model = "claude-haiku-5-5";

    private int _calls;

    public string Name => "anthropic";

    /// <summary>Builds the outcome for a call (default: an empty suggestion list).</summary>
    public Func<string, string, ProviderOutcome> Script { get; set; } = (_, _) => Success("""{"suggestions":[]}""");

    /// <summary>When set, the call waits for this task (busy-gate and cancellation tests).</summary>
    public Task? Block { get; set; }

    public int Calls => Volatile.Read(ref _calls);

    public ConcurrentQueue<(string Mode, string Text)> Received { get; } = new();

    public static ProviderOutcome Success(string json, long inputTokens = 1500, long outputTokens = 400) =>
        new(json, null, new ProviderUsage(inputTokens, outputTokens, 0, 0), Model, "req_fake", "end_turn", 200, null, 12);

    public static ProviderOutcome Failure(string category, ProviderUsage? usage = null, string? model = null, int? retryAfter = null) =>
        new(null, category, usage, model, "req_fake", null, usage is null ? 503 : 200, retryAfter, 5);

    public async Task<ProviderOutcome> ExtractSkillsAsync(string mode, string sourceText, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        Received.Enqueue((mode, sourceText));
        if (Block is { } block)
        {
            await block.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Script(mode, sourceText);
    }
}

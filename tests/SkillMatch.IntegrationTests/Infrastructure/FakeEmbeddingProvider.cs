using System.Collections.Concurrent;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Embeddings;

namespace SkillMatch.IntegrationTests.Infrastructure;

/// <summary>
/// TEST-ONLY embedding provider. Vectors come from <see cref="VectorFor"/> (known directions so cosine values can be
/// hand-calculated); a null vector is reported as <see cref="FailureCategory"/>. It counts generation and identity
/// requests like the real provider (one identity check before and one after generating), records every text it
/// receives, and can run a hook while "generating" to simulate concurrent edits. Never used outside tests.
/// </summary>
public sealed class FakeEmbeddingProvider : IEmbeddingProvider
{
    public const string Digest = "sha256:85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1";

    private int _generationRequests;
    private int _identityRequests;

    public EmbeddingIdentity Identity { get; } = new("embeddinggemma:latest", Digest, EmbeddingTemplate.Version, 768);

    /// <summary>Maps the exact text sent to a vector; null means the item fails.</summary>
    public Func<string, float[]?> VectorFor { get; set; } = _ => Direction(1, 0);

    public string FailureCategory { get; set; } = EmbeddingFailures.InputTooLong;

    /// <summary>When set, identity checks and every item fail with this provider-wide category; no generation request is made.</summary>
    public string? ProviderWideFailure { get; set; }

    /// <summary>Runs once per call after "generation", before results are returned (simulates concurrent edits).</summary>
    public Func<Task>? DuringGeneration { get; set; }

    /// <summary>When set, the call waits for this task (used for cancellation and gate tests).</summary>
    public Task? Block { get; set; }

    /// <summary>When true, any call fails the test (baseline must never reach the provider).</summary>
    public bool ThrowIfCalled { get; set; }

    public int GenerationRequests => Volatile.Read(ref _generationRequests);

    public int IdentityRequests => Volatile.Read(ref _identityRequests);

    public ConcurrentQueue<string> ReceivedTexts { get; } = new();

    public static float[] Direction(float x, float y)
    {
        var v = new float[768];
        v[0] = x;
        v[1] = y;
        return v;
    }

    /// <summary>One identity lookup; fails with <see cref="ProviderWideFailure"/> when set (e.g. unavailable or digest mismatch).</summary>
    public Task<string?> VerifyIdentityAsync(CancellationToken cancellationToken)
    {
        if (ThrowIfCalled)
        {
            throw new InvalidOperationException("TEST FAILURE: the embedding provider must not be called.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _identityRequests);
        return Task.FromResult(ProviderWideFailure);
    }

    public async Task<EmbeddingBatchOutcome> EmbedAsync(IReadOnlyList<EmbeddingItem> items, CancellationToken cancellationToken)
    {
        if (ThrowIfCalled)
        {
            throw new InvalidOperationException("TEST FAILURE: the embedding provider must not be called.");
        }

        Interlocked.Increment(ref _identityRequests);
        if (ProviderWideFailure is { } wide)
        {
            return new EmbeddingBatchOutcome(items.Select(i => new EmbeddingItemResult(i.Key, null, wide, null)).ToList(), 0, 1, null, wide);
        }

        if (Block is { } block)
        {
            await block.WaitAsync(cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _generationRequests);
        var results = items.Select(i =>
        {
            ReceivedTexts.Enqueue(i.Text);
            var vector = VectorFor(i.Text);
            return new EmbeddingItemResult(i.Key, vector, vector is null ? FailureCategory : null, null);
        }).ToList();

        if (DuringGeneration is { } hook)
        {
            DuringGeneration = null;
            await hook();
        }

        Interlocked.Increment(ref _identityRequests);
        return new EmbeddingBatchOutcome(results, 1, 2, null, null);
    }
}

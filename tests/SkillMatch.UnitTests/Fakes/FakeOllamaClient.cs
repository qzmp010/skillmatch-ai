using SkillMatch.Infrastructure.Ollama;

namespace SkillMatch.UnitTests.Fakes;

/// <summary>
/// TEST-ONLY fake Ollama client. Returns configured canned data and counts calls.
/// It never produces vectors used outside tests.
/// </summary>
internal sealed class FakeOllamaClient : IOllamaClient
{
    public int ListModelsCalls { get; private set; }
    public int EmbedCalls { get; private set; }

    public Func<IReadOnlyList<OllamaModelInfo>> Models { get; set; } =
        () => [new OllamaModelInfo("embeddinggemma:latest", TestValues.DigestHex, 768)];

    public Func<float[]> Embedding { get; set; } = () => TestValues.UnitVector(768);

    public Task<IReadOnlyList<OllamaModelInfo>> ListModelsAsync(CancellationToken cancellationToken)
    {
        ListModelsCalls++;
        return Task.FromResult(Models());
    }

    public Task<float[]> EmbedOneAsync(string input, CancellationToken cancellationToken)
    {
        EmbedCalls++;
        return Task.FromResult(Embedding());
    }
}

internal static class TestValues
{
    public const string DigestHex = "85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1";
    public const string Digest = "sha256:" + DigestHex;

    public static float[] UnitVector(int dimensions)
    {
        var v = new float[dimensions];
        v[0] = 1f;
        return v;
    }
}

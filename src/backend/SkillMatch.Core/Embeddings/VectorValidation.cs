namespace SkillMatch.Core.Embeddings;

/// <summary>Reasons an embedding vector is rejected (AI_MATCHING_SPEC "Validation").</summary>
public enum VectorRejection
{
    None = 0,
    Empty,
    WrongDimensions,
    NonFinite,
    ZeroNorm,
}

/// <summary>
/// Validates embedding vectors before use. Vectors are never resized, truncated or repaired:
/// an invalid vector is rejected.
/// </summary>
public static class VectorValidation
{
    /// <summary>Norms at or below this value are treated as (near-)zero.</summary>
    public const double MinimumNorm = 1e-6;

    public static VectorRejection Validate(ReadOnlySpan<float> vector, int expectedDimensions)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedDimensions);

        if (vector.IsEmpty)
        {
            return VectorRejection.Empty;
        }

        if (vector.Length != expectedDimensions)
        {
            return VectorRejection.WrongDimensions;
        }

        double sumOfSquares = 0;
        foreach (var value in vector)
        {
            if (!float.IsFinite(value))
            {
                return VectorRejection.NonFinite;
            }

            sumOfSquares += (double)value * value;
        }

        return Math.Sqrt(sumOfSquares) <= MinimumNorm ? VectorRejection.ZeroNorm : VectorRejection.None;
    }
}

using SkillMatch.Core.Embeddings;

namespace SkillMatch.UnitTests.Embeddings;

public sealed class VectorValidationTests
{
    [Fact]
    public void Valid_vector_is_accepted() =>
        Assert.Equal(VectorRejection.None, VectorValidation.Validate([0.6f, 0.8f, 0f], 3));

    [Fact]
    public void Empty_vector_is_rejected() =>
        Assert.Equal(VectorRejection.Empty, VectorValidation.Validate([], 3));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void Wrong_dimension_is_rejected_not_resized(int length) =>
        Assert.Equal(VectorRejection.WrongDimensions, VectorValidation.Validate(Enumerable.Repeat(0.5f, length).ToArray(), 3));

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Non_finite_values_are_rejected(float bad) =>
        Assert.Equal(VectorRejection.NonFinite, VectorValidation.Validate([1f, bad, 0f], 3));

    [Fact]
    public void Zero_norm_vector_is_rejected() =>
        Assert.Equal(VectorRejection.ZeroNorm, VectorValidation.Validate([0f, 0f, 0f], 3));

    [Fact]
    public void Near_zero_norm_vector_is_rejected() =>
        Assert.Equal(VectorRejection.ZeroNorm, VectorValidation.Validate([1e-9f, 0f, 0f], 3));

    [Fact]
    public void Non_positive_expected_dimensions_throw() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => VectorValidation.Validate([1f], 0));
}

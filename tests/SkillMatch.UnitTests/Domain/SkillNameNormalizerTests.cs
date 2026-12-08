using SkillMatch.Core.Skills;

namespace SkillMatch.UnitTests.Domain;

public sealed class SkillNameNormalizerTests
{
    [Theory]
    [InlineData("  Java  ", "java")]
    [InlineData("Spring   Boot", "spring boot")]
    [InlineData("C#", "c#")]
    [InlineData("C++", "c++")]
    [InlineData(".NET", ".net")]
    [InlineData("Node.js", "node.js")]
    [InlineData("ASP.NET\tCore", "asp.net core")]
    public void Normalize_trims_collapses_whitespace_and_case_folds_but_keeps_punctuation(string input, string expected) =>
        Assert.Equal(expected, SkillNameNormalizer.Normalize(input));

    [Fact]
    public void Java_and_JavaScript_stay_distinct()
    {
        Assert.NotEqual(SkillNameNormalizer.Normalize("Java"), SkillNameNormalizer.Normalize("JavaScript"));
        Assert.NotEqual(SkillNameNormalizer.Normalize("Java"), SkillNameNormalizer.Normalize("JS"));
    }

    [Fact]
    public void Punctuation_variants_are_not_merged()
    {
        Assert.NotEqual(SkillNameNormalizer.Normalize("C#"), SkillNameNormalizer.Normalize("C"));
        Assert.NotEqual(SkillNameNormalizer.Normalize("C++"), SkillNameNormalizer.Normalize("C"));
        Assert.NotEqual(SkillNameNormalizer.Normalize(".NET"), SkillNameNormalizer.Normalize("NET"));
    }

    [Fact]
    public void Clean_keeps_case_and_handles_null()
    {
        Assert.Equal("Apache Kafka", SkillNameNormalizer.Clean("  Apache \n Kafka "));
        Assert.Null(SkillNameNormalizer.Clean(null));
    }
}

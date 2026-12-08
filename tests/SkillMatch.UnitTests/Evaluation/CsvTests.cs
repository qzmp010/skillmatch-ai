using SkillMatch.Core.Evaluation;

namespace SkillMatch.UnitTests.Evaluation;

public sealed class CsvTests
{
    [Fact]
    public void Round_trips_quotes_commas_newlines_and_empty_fields()
    {
        string[][] rows = [["a", "b,c", "say \"hi\""], ["line1\nline2", "", " padded "], ["", "", ""]];
        var text = Csv.Write(rows);
        var parsed = Csv.Read(text);
        Assert.Equal(rows.Length, parsed.Count);
        for (var i = 0; i < rows.Length; i++)
        {
            Assert.Equal(rows[i], parsed[i]);
        }
    }

    [Fact]
    public void Reader_strips_bom_and_accepts_lf_or_crlf()
    {
        Assert.Equal(["x", "y"], Csv.Read("﻿x,y\n")[0]);
        Assert.Equal(["x", "y"], Csv.Read("x,y\r\n")[0]);
        Assert.Single(Csv.Read("x,y"));
    }

    [Fact]
    public void Unterminated_quote_is_an_error() => Assert.Throws<FormatException>(() => Csv.Read("\"abc"));

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+1", "'+1")]
    [InlineData("-x", "'-x")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("plain", "plain")]
    [InlineData("'quoted", "'quoted")]
    public void Formula_guard_prefixes_dangerous_cells_and_is_reversible(string value, string guarded)
    {
        Assert.Equal(guarded, ReviewWorkflow.Guard(value));
        Assert.Equal(value, ReviewWorkflow.Unguard(ReviewWorkflow.Guard(value)));
    }
}

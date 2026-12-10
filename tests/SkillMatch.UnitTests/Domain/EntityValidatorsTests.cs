using SkillMatch.Core.Domain;
using SkillMatch.Core.Validation;

namespace SkillMatch.UnitTests.Domain;

public sealed class EntityValidatorsTests
{
    private const int Year = 2026;
    private static readonly Guid SkillA = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid SkillB = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    private static EmployeeInput Employee(
        string? summary = "Summary",
        string? experience = "Experience",
        decimal? totalYears = 5,
        string? availability = Availability.Available,
        IReadOnlyList<EmployeeSkillInput>? skills = null,
        IReadOnlyList<CertificationInput>? certs = null,
        string? displayName = "Test Person",
        string? title = "Engineer") =>
        new(displayName, title, null, summary, experience, totalYears, availability, skills ?? [], certs ?? []);

    private static ProjectInput Project(
        string? description = "Description",
        decimal? minimumYears = null,
        DateOnly? start = null,
        DateOnly? end = null,
        IReadOnlyList<ProjectSkillInput>? skills = null,
        string? status = ProjectStatus.Active) =>
        new("Project", description, minimumYears, false, status, start, end, skills ?? []);

    [Fact]
    public void Valid_employee_has_no_errors() => Assert.True(EntityValidators.ValidateEmployee(Employee(), Year).IsValid);

    [Fact]
    public void Summary_at_cap_is_valid_and_over_cap_is_rejected_with_explicit_message()
    {
        Assert.True(EntityValidators.ValidateEmployee(Employee(summary: new string('a', FieldLimits.Summary)), Year).IsValid);
        var errors = EntityValidators.ValidateEmployee(Employee(summary: new string('a', FieldLimits.Summary + 1)), Year).ToDictionary();
        Assert.Contains("1000", errors["summary"][0], StringComparison.Ordinal);
        Assert.Contains("1001", errors["summary"][0], StringComparison.Ordinal);
        Assert.Contains("never truncated", errors["summary"][0], StringComparison.Ordinal);
    }

    [Fact]
    public void Experience_text_cap_is_4000()
    {
        Assert.True(EntityValidators.ValidateEmployee(Employee(experience: new string('x', 4000)), Year).IsValid);
        Assert.True(EntityValidators.ValidateEmployee(Employee(experience: new string('x', 4001)), Year).Has("experienceText"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Display_name_and_title_are_required(string? value)
    {
        var errors = EntityValidators.ValidateEmployee(Employee(displayName: value, title: value), Year);
        Assert.True(errors.Has("displayName"));
        Assert.True(errors.Has("title"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(61)]
    [InlineData(2.25)]
    public void Invalid_total_years_are_rejected(double years) =>
        Assert.True(EntityValidators.ValidateEmployee(Employee(totalYears: (decimal)years), Year).Has("totalYears"));

    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(4.5)]
    public void Valid_total_years_are_accepted(double years) =>
        Assert.False(EntityValidators.ValidateEmployee(Employee(totalYears: (decimal)years), Year).Has("totalYears"));

    [Fact]
    public void Unknown_total_years_are_allowed() =>
        Assert.True(EntityValidators.ValidateEmployee(Employee(totalYears: null), Year).IsValid);

    [Theory]
    [InlineData(null)]
    [InlineData("available")]
    [InlineData("Busy")]
    public void Availability_must_be_an_exact_known_value(string? value) =>
        Assert.True(EntityValidators.ValidateEmployee(Employee(availability: value), Year).Has("availability"));

    [Fact]
    public void Skill_rules_proficiency_years_evidence_duplicates()
    {
        var skills = new[]
        {
            new EmployeeSkillInput(SkillA, Proficiency: 5, Years: -1, Evidence: new string('e', FieldLimits.Evidence + 1)),
            new EmployeeSkillInput(SkillA),
            new EmployeeSkillInput(Guid.Empty),
            new EmployeeSkillInput(SkillB, Proficiency: 0, Source: "guessed"),
        };
        var errors = EntityValidators.ValidateEmployee(Employee(skills: skills), Year);
        Assert.True(errors.Has("skills[0].proficiency"));
        Assert.True(errors.Has("skills[0].years"));
        Assert.True(errors.Has("skills[0].evidence"));
        Assert.True(errors.Has("skills[1].skillId"));
        Assert.True(errors.Has("skills[2].skillId"));
        Assert.True(errors.Has("skills[3].proficiency"));
        Assert.True(errors.Has("skills[3].source"));
    }

    [Fact]
    public void Certification_rules()
    {
        var certs = new[] { new CertificationInput(" "), new CertificationInput("Cert", Year: 1969), new CertificationInput("Cert", Year: Year + 2), new CertificationInput("Ok", "Issuer", Year) };
        var errors = EntityValidators.ValidateEmployee(Employee(certs: certs), Year);
        Assert.True(errors.Has("certifications[0].name"));
        Assert.True(errors.Has("certifications[1].year"));
        Assert.True(errors.Has("certifications[2].year"));
        Assert.False(errors.Has("certifications[3].year"));
    }

    [Fact]
    public void Valid_project_has_no_errors() =>
        Assert.True(EntityValidators.ValidateProject(Project(skills: [new(SkillA, SkillKind.Required), new(SkillB, SkillKind.Preferred)])).IsValid);

    [Fact]
    public void Required_and_preferred_are_mutually_exclusive()
    {
        var errors = EntityValidators.ValidateProject(Project(skills: [new(SkillA, SkillKind.Required), new(SkillA, SkillKind.Preferred)]));
        Assert.True(errors.Has("skills[1].skillId"));
    }

    [Fact]
    public void Project_kind_status_dates_and_minimum_years_are_validated()
    {
        var errors = EntityValidators.ValidateProject(Project(
            minimumYears: -2, start: new DateOnly(2027, 2, 1), end: new DateOnly(2027, 1, 31), skills: [new(SkillA, "Mandatory")], status: "Paused"));
        Assert.True(errors.Has("minimumYears"));
        Assert.True(errors.Has("endDate"));
        Assert.True(errors.Has("skills[0].kind"));
        Assert.True(errors.Has("status"));
    }

    [Fact]
    public void Same_start_and_end_date_is_valid() =>
        Assert.True(EntityValidators.ValidateProject(Project(start: new DateOnly(2027, 1, 1), end: new DateOnly(2027, 1, 1))).IsValid);

    [Fact]
    public void Project_description_is_required_and_capped()
    {
        Assert.True(EntityValidators.ValidateProject(Project(description: "")).Has("description"));
        Assert.True(EntityValidators.ValidateProject(Project(description: new string('d', 4000))).IsValid);
        Assert.True(EntityValidators.ValidateProject(Project(description: new string('d', 4001))).Has("description"));
    }

    [Fact]
    public void Skill_and_alias_names_are_required_and_capped()
    {
        Assert.True(EntityValidators.ValidateSkill(new SkillInput("  ", null)).Has("name"));
        Assert.True(EntityValidators.ValidateSkill(new SkillInput(new string('s', 101), null)).Has("name"));
        Assert.True(EntityValidators.ValidateAlias(new SkillAliasInput(null)).Has("alias"));
        Assert.True(EntityValidators.ValidateSkill(new SkillInput("Rust", "Programming language")).IsValid);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("  ", false)]
    [InlineData("Built Java services.", true)]
    [InlineData("built   Java\n services.", false)] // case-sensitive
    [InlineData("Built  Java\n services.", true)] // whitespace-normalized
    [InlineData("Built Java services for years.", false)] // not in the current text
    public void Ai_confirmed_evidence_must_be_present_in_the_current_experience_text(string? evidence, bool valid)
    {
        var skills = new[] { new EmployeeSkillInput(SkillA, null, null, evidence, SkillSource.AiConfirmed) };
        var errors = EntityValidators.ValidateEmployee(Employee(experience: "Fixture. Built Java services. Ran clusters.", skills: skills), Year);
        Assert.Equal(valid, errors.IsValid);
        Assert.Equal(!valid, errors.Has("skills[0].evidence"));
    }

    [Fact]
    public void Manual_evidence_is_free_text_and_not_checked_against_the_experience_text()
    {
        var skills = new[] { new EmployeeSkillInput(SkillA, null, null, "Any note.", SkillSource.Manual) };
        Assert.True(EntityValidators.ValidateEmployee(Employee(skills: skills), Year).IsValid);
    }
}

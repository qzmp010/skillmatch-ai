using Microsoft.EntityFrameworkCore;
using Npgsql;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.Domain;

/// <summary>DB constraints hold even when the application services are bypassed (defense in depth).</summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class DatabaseConstraintTests(TestDatabase database)
{
    private async Task<string> SqlStateAsync(string sql)
    {
        await using var db = database.CreateAppContext();
        var ex = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync(sql, TestContext.Current.CancellationToken));
        return ex.SqlState;
    }

    private const string Employee = "INSERT INTO employees (id, display_name, title, summary, experience_text, availability, created_at, updated_at) VALUES ";

    [Fact]
    public async Task Check_unique_and_foreign_key_constraints_are_enforced()
    {
        var ct = TestContext.Current.CancellationToken;
        await DomainTestSupport.ResetDomainTablesAsync(database, ct);
        await using (var db = database.CreateAppContext())
        {
            await db.Database.ExecuteSqlRawAsync("INSERT INTO skills (id, canonical_name, normalized_name, created_at, updated_at) VALUES ('00000000-0000-0000-0000-000000000001','Java','java',now(),now())", ct);
            await db.Database.ExecuteSqlRawAsync(Employee + "('00000000-0000-0000-0000-0000000000e1','A','T','','','Available',now(),now())", ct);
            await db.Database.ExecuteSqlRawAsync("INSERT INTO projects (id, name, description, status, created_at, updated_at) VALUES ('00000000-0000-0000-0000-0000000000f1','P','D','Active',now(),now())", ct);
        }

        Assert.Equal(PostgresErrorCodes.CheckViolation, await SqlStateAsync(Employee + "(gen_random_uuid(),'A','T','','','Busy',now(),now())"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await SqlStateAsync(Employee.Replace("availability,", "availability, total_years,", StringComparison.Ordinal) + "(gen_random_uuid(),'A','T','','','Available',-1,now(),now())"));
        Assert.Equal(PostgresErrorCodes.StringDataRightTruncation, await SqlStateAsync(Employee + $"(gen_random_uuid(),'A','T','{new string('s', 1001)}','','Available',now(),now())"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await SqlStateAsync("INSERT INTO projects (id, name, description, status, start_date, end_date, created_at, updated_at) VALUES (gen_random_uuid(),'P','D','Active','2027-02-01','2027-01-01',now(),now())"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await SqlStateAsync("INSERT INTO employee_skills (employee_id, skill_id, proficiency, source) VALUES ('00000000-0000-0000-0000-0000000000e1','00000000-0000-0000-0000-000000000001',5,'manual')"));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, await SqlStateAsync("INSERT INTO skills (id, canonical_name, normalized_name, created_at, updated_at) VALUES (gen_random_uuid(),'JAVA','java',now(),now())"));
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, await SqlStateAsync("INSERT INTO employee_skills (employee_id, skill_id, source) VALUES ('00000000-0000-0000-0000-0000000000e1', gen_random_uuid(), 'manual')"));

        await using (var db = database.CreateAppContext())
        {
            await db.Database.ExecuteSqlRawAsync("INSERT INTO project_skills (project_id, skill_id, kind) VALUES ('00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-000000000001','Required')", ct);
        }

        // One row per (project, skill): the same skill cannot be added again as Preferred.
        Assert.Equal(PostgresErrorCodes.UniqueViolation, await SqlStateAsync("INSERT INTO project_skills (project_id, skill_id, kind) VALUES ('00000000-0000-0000-0000-0000000000f1','00000000-0000-0000-0000-000000000001','Preferred')"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, await SqlStateAsync("UPDATE project_skills SET kind = 'Mandatory'"));

        // availability_required defaults to false.
        await using var check = database.CreateAppContext();
        Assert.False((await check.Projects.SingleAsync(ct)).AvailabilityRequired);
    }
}

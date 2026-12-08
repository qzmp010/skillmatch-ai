using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.UnitTests.Fakes;

/// <summary>TEST-ONLY fake database probe.</summary>
internal sealed class FakeDatabaseHealthProbe(DatabaseHealth result) : IDatabaseHealthProbe
{
    public Task<DatabaseHealth> CheckAsync(CancellationToken cancellationToken) => Task.FromResult(result);
}

namespace SkillMatch.IntegrationTests.Infrastructure;

/// <summary>Pure tests of the guard itself (no database connection is opened).</summary>
public sealed class TestDatabaseGuardTests
{
    [Theory]
    [InlineData("Host=127.0.0.1;Port=5433;Database=skillmatch_test;Username=u;Password=p")]
    [InlineData("Host=localhost;Port=5433;Database=skillmatch_test;Username=u;Password=p")]
    [InlineData("Host=::1;Port=5433;Database=skillmatch_test;Username=u;Password=p")]
    public void Accepts_loopback_5433_skillmatch_test(string connectionString) =>
        TestDatabaseGuard.Verify(connectionString);

    [Theory]
    [InlineData("Host=127.0.0.1;Port=5433;Database=skillmatch;Username=u;Password=p")]          // dev DB
    [InlineData("Host=127.0.0.1;Port=5433;Database=skillmatch_test2;Username=u;Password=p")]
    [InlineData("Host=127.0.0.1;Port=5433;Database=SKILLMATCH_TEST;Username=u;Password=p")]
    [InlineData("Host=127.0.0.1;Port=5432;Database=skillmatch_test;Username=u;Password=p")]     // wrong port
    [InlineData("Host=192.168.1.20;Port=5433;Database=skillmatch_test;Username=u;Password=p")]  // LAN host
    [InlineData("Host=db.example.com;Port=5433;Database=skillmatch_test;Username=u;Password=p")]
    [InlineData("")]
    [InlineData(null)]
    public void Refuses_anything_else(string? connectionString) =>
        Assert.Throws<InvalidOperationException>(() => TestDatabaseGuard.Verify(connectionString));
}

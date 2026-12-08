using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.VectorSpike;

/// <summary>
/// D19 spike: Pgvector.EntityFrameworkCore on EF Core 10 against real PostgreSQL 17 + pgvector
/// (<c>skillmatch_test</c> only). Covers migration DDL, insert/read and cosine-distance (<c>&lt;=&gt;</c>) ordering.
/// Known test vectors; no embeddings are fabricated for application data.
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class PgvectorEfCoreSpikeTests(TestDatabase database)
{
    internal static readonly (Guid Id, string Label, float[] Values)[] Probes =
    [
        (Guid.Parse("00000000-0000-0000-0000-00000000000d"), "opposite", [-1f, 0f, 0f]),
        (Guid.Parse("00000000-0000-0000-0000-00000000000b"), "close", [0.9f, 0.1f, 0f]),
        (Guid.Parse("00000000-0000-0000-0000-00000000000c"), "orthogonal", [0f, 1f, 0f]),
        (Guid.Parse("00000000-0000-0000-0000-00000000000a"), "identical", [1f, 0f, 0f]),
    ];

    internal static readonly float[] Query = [1f, 0f, 0f];

    internal static readonly string[] ExpectedOrder = ["identical", "close", "orthogonal", "opposite"];

    /// <summary>Cosine distance = 1 - cos(θ), computed by hand for each probe against <see cref="Query"/>.</summary>
    internal static readonly double[] ExpectedDistances = [0.0, 1.0 - (0.9 / Math.Sqrt(0.82)), 1.0, 2.0];

    [Fact]
    public async Task Ef_migration_insert_and_cosine_ordering_work_on_ef_core_10()
    {
        var ct = TestContext.Current.CancellationToken;

        // Reset only the spike schema in the guarded skillmatch_test database so the migration really runs.
        await using (var reset = database.DataSource.CreateCommand($"DROP SCHEMA IF EXISTS {VectorSpikeDbContext.Schema} CASCADE"))
        {
            await reset.ExecuteNonQueryAsync(ct);
        }

        await using (var db = new VectorSpikeDbContext(VectorSpikeDbContext.CreateOptions(database.DataSource)))
        {
            await db.Database.MigrateAsync(ct);
            Assert.Equal("skillmatch_test", db.Database.GetDbConnection().Database);

            var columnType = await db.Database.SqlQuery<string>($"""
                SELECT format_type(a.atttypid, a.atttypmod) AS "Value"
                FROM pg_attribute a
                JOIN pg_class c ON c.oid = a.attrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname = 'vector_spike' AND c.relname = 'vector_probes' AND a.attname = 'Embedding'
                """).SingleAsync(ct);
            Assert.Equal("vector(3)", columnType);

            db.Probes.AddRange(Probes.Select(p => new VectorProbe { Id = p.Id, Label = p.Label, Embedding = new Vector(p.Values) }));
            await db.SaveChangesAsync(ct);
        }

        await using (var db = new VectorSpikeDbContext(VectorSpikeDbContext.CreateOptions(database.DataSource)))
        {
            var query = new Vector(Query);
            var ordered = db.Probes
                .OrderBy(p => p.Embedding.CosineDistance(query))
                .ThenBy(p => p.Id)
                .Select(p => new { p.Label, Distance = p.Embedding.CosineDistance(query) });

            Assert.Contains("<=>", ordered.ToQueryString(), StringComparison.Ordinal);

            var results = await ordered.ToListAsync(ct);
            Assert.Equal(ExpectedOrder, results.Select(r => r.Label));
            for (var i = 0; i < ExpectedDistances.Length; i++)
            {
                Assert.Equal(ExpectedDistances[i], results[i].Distance, precision: 6);
            }

            var roundTrip = await db.Probes.AsNoTracking().SingleAsync(p => p.Label == "close", ct);
            Assert.Equal(new[] { 0.9f, 0.1f, 0f }, roundTrip.Embedding.ToArray());
        }
    }
}

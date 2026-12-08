using Npgsql;
using Pgvector;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.VectorSpike;

/// <summary>
/// D19 approved fallback path: parameterized Npgsql SQL with the Pgvector type handler.
/// Verified alongside the EF spike so the fallback is known to work if EF mapping ever regresses.
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class NpgsqlPgvectorFallbackTests(TestDatabase database)
{
    private const string Schema = "vector_spike_npgsql";

    [Fact]
    public async Task Parameterized_npgsql_insert_and_cosine_ordering_work()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = await database.DataSource.OpenConnectionAsync(ct);
        Assert.Equal("skillmatch_test", connection.Database);

        await using (var setup = new NpgsqlCommand($"""
            DROP SCHEMA IF EXISTS {Schema} CASCADE;
            CREATE SCHEMA {Schema};
            CREATE TABLE {Schema}.vector_probes (id uuid PRIMARY KEY, label text NOT NULL, embedding vector(3) NOT NULL);
            """, connection))
        {
            await setup.ExecuteNonQueryAsync(ct);
        }

        foreach (var (id, label, values) in PgvectorEfCoreSpikeTests.Probes)
        {
            await using var insert = new NpgsqlCommand(
                $"INSERT INTO {Schema}.vector_probes (id, label, embedding) VALUES ($1, $2, $3)", connection);
            insert.Parameters.Add(new NpgsqlParameter { Value = id });
            insert.Parameters.Add(new NpgsqlParameter { Value = label });
            insert.Parameters.Add(new NpgsqlParameter { Value = new Vector(values) });
            await insert.ExecuteNonQueryAsync(ct);
        }

        await using var select = new NpgsqlCommand(
            $"SELECT label, embedding <=> $1 AS distance FROM {Schema}.vector_probes ORDER BY embedding <=> $1, id", connection);
        select.Parameters.Add(new NpgsqlParameter { Value = new Vector(PgvectorEfCoreSpikeTests.Query) });

        var labels = new List<string>();
        var distances = new List<double>();
        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            while (await reader.ReadAsync(ct))
            {
                labels.Add(reader.GetString(0));
                distances.Add(reader.GetDouble(1));
            }
        }

        Assert.Equal(PgvectorEfCoreSpikeTests.ExpectedOrder, labels);
        for (var i = 0; i < distances.Count; i++)
        {
            Assert.Equal(PgvectorEfCoreSpikeTests.ExpectedDistances[i], distances[i], precision: 6);
        }
    }
}

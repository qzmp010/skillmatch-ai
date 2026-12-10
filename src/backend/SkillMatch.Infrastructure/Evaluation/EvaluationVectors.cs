using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Embeddings;
using SkillMatch.Core.Evaluation;
using SkillMatch.Core.Matching;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>A stored vector's provenance fields and deterministic fingerprint.</summary>
public sealed record StoredVectorInfo(string EntityType, Guid EntityId, string ModelId, string ModelDigest, string TemplateVersion, string Role, int Dimensions, string InputHash, bool Valid, string Fingerprint);

/// <summary>Embedding provenance helpers (D88). Fingerprint = SHA-256 of the float32 little-endian bytes of the stored vector.</summary>
public static class EvaluationVectors
{
    public static string Fingerprint(ReadOnlySpan<float> vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), vector[i]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Order-independent identity of a vector set: SHA-256 over sorted lines of id, identity fields, input hash and fingerprint.</summary>
    public static string SetSha256(IEnumerable<StoredVectorInfo> vectors)
    {
        ArgumentNullException.ThrowIfNull(vectors);
        var lines = vectors
            .OrderBy(v => v.EntityType, StringComparer.Ordinal)
            .ThenBy(v => v.EntityId, CanonicalUuidOrder.Instance)
            .Select(v => $"{v.EntityType}|{v.EntityId:D}|{v.ModelId}|{v.ModelDigest}|{v.TemplateVersion}|{v.Role}|{v.Dimensions}|{v.InputHash}|{v.Fingerprint}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    public static async Task<IReadOnlyList<StoredVectorInfo>> EmployeeVectorsAsync(SkillMatchDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var ids = await db.Employees.AsNoTracking().Select(e => e.Id).ToListAsync(cancellationToken);
        var stored = await EmbeddingSources.StoredEmployeesAsync(db, ids, cancellationToken);
        return stored.Select(kv => Info(EmbeddingEntityType.Employee, kv.Key, kv.Value)).ToList();
    }

    public static async Task<IReadOnlyList<StoredVectorInfo>> ProjectVectorsAsync(SkillMatchDbContext db, IReadOnlyCollection<Guid> projectIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var stored = await EmbeddingSources.StoredProjectsAsync(db, projectIds, cancellationToken);
        return stored.Select(kv => Info(EmbeddingEntityType.Project, kv.Key, kv.Value)).ToList();
    }

    public static VectorRecord ToRecord(StoredVectorInfo v, string origin) =>
        new(v.EntityType, v.EntityId, v.Role, v.InputHash, v.Dimensions, v.Valid, v.Fingerprint, origin);

    private static StoredVectorInfo Info(string type, Guid id, StoredEmbedding s) =>
        new(type, id, s.ModelId, s.ModelDigest, s.TemplateVersion, s.PromptRole, s.Dimensions, s.InputHash,
            VectorValidation.Validate(s.Vector, s.Dimensions) == VectorRejection.None, Fingerprint(s.Vector));
}

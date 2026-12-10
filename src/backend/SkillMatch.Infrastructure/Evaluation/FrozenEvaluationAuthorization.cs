namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>
/// Capability for the dedicated, freeze-gated held-out evaluation path (D71, D86). It has no public constructor: only
/// <see cref="EvaluationFreezeVerifier"/> creates one, after the freeze manifest, data, labels, working tree, build,
/// effective configuration, evaluation database and model identity have all been verified and the operator has
/// explicitly confirmed the formal run. It is bound to the manifest hash, both commits, the allowed held-out project IDs
/// and the exact evaluation database. It is never registered in the API and never created from configuration.
/// </summary>
public sealed class FrozenEvaluationAuthorization
{
    private readonly HashSet<Guid> _projectIds;

    internal FrozenEvaluationAuthorization(string manifestSha256, string implementationCommit, string freezeCommit, IEnumerable<Guid> projectIds, string database, string kind)
    {
        ManifestSha256 = manifestSha256;
        ImplementationCommit = implementationCommit;
        FreezeCommit = freezeCommit;
        _projectIds = [.. projectIds];
        Database = database;
        Kind = kind;
    }

    public string ManifestSha256 { get; }

    public string ImplementationCommit { get; }

    public string FreezeCommit { get; }

    public string Database { get; }

    /// <summary>formal (initial run) or reproduction.</summary>
    public string Kind { get; }

    public IReadOnlyCollection<Guid> ProjectIds => _projectIds;

    /// <summary>True only for an allowed held-out project on the exact bound database.</summary>
    internal bool Permits(Guid projectId, string connectedDatabase) =>
        _projectIds.Contains(projectId) && string.Equals(connectedDatabase, Database, StringComparison.Ordinal);
}

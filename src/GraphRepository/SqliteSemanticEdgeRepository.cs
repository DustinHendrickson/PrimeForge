using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace PrimeForge;

/// <summary>
/// The graph in one SQLite file: nothing to install or run beside PrimeForge, and memory survives a restart.
/// Nodes and edges are kept as JSON documents keyed by id, with the columns lookups need beside them (an edge's ends,
/// when it was last used, its confidence). Reasoning happens in C# for every store, so this one only has to find things.
/// Same semantics as InMemorySemanticEdgeRepository. Writes run in immediate transactions, so a second process on the
/// same file waits its turn instead of losing an update.
/// </summary>
public sealed class SqliteSemanticEdgeRepository : ILocalGraph, IDisposable
{
    private const int SchemaVersion = 1;

    private readonly IReinforcementEngine _engine;
    private readonly SqliteConnection _connection;
    private readonly object _lock = new();

    /// <param name="path">The database file (created with its folder when missing), or ":memory:" for a private in-memory database.</param>
    public SqliteSemanticEdgeRepository(IReinforcementEngine engine, string path)
    {
        _engine = engine;
        Path = path;
        if (path != ":memory:")
        {
            var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        }
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _connection.Open();
        try
        {
            Execute("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 10000;");
            CreateSchema();
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>Where the graph is kept.</summary>
    public string Path { get; }

    public Task EnsureSchemaAsync() => Task.CompletedTask;

    public Task<SemanticEdge> UpsertAndReinforceAsync(EdgeUpsertRequest request)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction(deferred: false);
            AddNode(request.From, transaction);
            AddNode(request.To, transaction);

            var id = SemanticEdge.BuildId(request.From.Id, request.Type, request.To.Id);
            var edge = LoadEdge(id, transaction) ?? new SemanticEdge
            {
                Id = id,
                FromNodeId = request.From.Id,
                ToNodeId = request.To.Id,
                Type = request.Type,
                Scope = request.Scope,
                Metadata = new Dictionary<string, string>(request.Metadata)
            };
            _engine.Apply(edge, request.Access, request.Source);
            var saved = SaveEdge(edge, transaction);
            transaction.Commit();
            return Task.FromResult(Read<SemanticEdge>(saved));
        }
    }

    public Task<SemanticEdge?> GetEdgeAsync(string fromNodeId, string type, string toNodeId) =>
        GetEdgeByIdAsync(SemanticEdge.BuildId(fromNodeId, type, toNodeId));

    public Task<SemanticNode?> GetNodeAsync(string nodeId)
    {
        lock (_lock)
        {
            var json = Scalar("SELECT json FROM nodes WHERE id = $id", null, ("$id", nodeId));
            return Task.FromResult(json == null ? null : Read<SemanticNode>(json));
        }
    }

    public Task<IReadOnlyList<SemanticNode>> FindNamedAsync(string name)
    {
        lock (_lock)
        {
            using var command = Command("SELECT json FROM nodes WHERE json_extract(json, '$.Name') = $name", null, ("$name", name));
            using var reader = command.ExecuteReader();
            var nodes = new List<SemanticNode>();
            while (reader.Read()) nodes.Add(Read<SemanticNode>(reader.GetString(0)));
            return Task.FromResult<IReadOnlyList<SemanticNode>>(nodes);
        }
    }

    public Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId)
    {
        lock (_lock)
        {
            IReadOnlyList<SemanticEdge> edges = Edges(
                    "SELECT json FROM edges WHERE from_id = $id UNION ALL SELECT json FROM edges WHERE to_id = $id AND from_id <> $id",
                    ("$id", nodeId))
                .OrderBy(e => e.Id, StringComparer.Ordinal)
                .ToList();
            return Task.FromResult(edges);
        }
    }

    public Task<IReadOnlyList<string>> GetTypicalsOfAsync(string instanceNodeId)
    {
        lock (_lock)
        {
            var typicals = new List<string>();
            using var command = Command("SELECT e.to_id, n.json FROM edges e JOIN nodes n ON n.id = e.to_id WHERE e.from_id = $id AND e.type = 'IS'", null,
                ("$id", instanceNodeId));
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                if (Read<SemanticNode>(reader.GetString(1)).Scope == EdgeScope.Typical) typicals.Add(reader.GetString(0));
            }
            IReadOnlyList<string> ordered = typicals.Distinct().OrderBy(id => id, StringComparer.Ordinal).ToList();
            return Task.FromResult(ordered);
        }
    }

    public async Task<IReadOnlyList<EdgeFact>> GetKnowledgeAboutAsync(string nodeId)
    {
        var edges = await GetEdgesForNodeAsync(nodeId);
        return edges
            .Select(e => ToFact(e, nodeId))
            .OrderByDescending(f => f.Edge.Confidence)
            .ThenByDescending(f => f.Activation)
            .ThenBy(f => f.Edge.Id, StringComparer.Ordinal)
            .ToList();
    }

    public async Task<IReadOnlyList<EdgeFact>> GetStrongestAssociationsAsync(string nodeId, int topN)
    {
        var edges = await GetEdgesForNodeAsync(nodeId);
        return edges
            .Select(e => ToFact(e, nodeId))
            .OrderByDescending(f => f.Activation)
            .ThenBy(f => f.Edge.Id, StringComparer.Ordinal)
            .Take(topN)
            .ToList();
    }

    public Task<IReadOnlyList<EdgeFact>> GetHighStrengthLowConfidenceAsync(double minRetrievalProbability, double maxConfidence, int limit)
    {
        List<SemanticEdge> edges;
        lock (_lock)
        {
            edges = Edges("SELECT json FROM edges WHERE sources > 0 AND confidence <= $max", ("$max", maxConfidence));
        }

        IReadOnlyList<EdgeFact> facts = edges
            .Select(e => ToFact(e, e.FromNodeId))
            .Where(f => f.RetrievalProbability >= minRetrievalProbability)
            .OrderByDescending(f => f.RetrievalProbability - f.Edge.Confidence)
            .ThenBy(f => f.Edge.Id, StringComparer.Ordinal)
            .Take(limit)
            .ToList();
        return Task.FromResult(facts);
    }

    public Task<IReadOnlyList<EdgeFact>> GetRecentFactsAsync(int limit)
    {
        lock (_lock)
        {
            IReadOnlyList<EdgeFact> facts = Edges("SELECT json FROM edges ORDER BY last_accessed DESC, id LIMIT $limit", ("$limit", limit))
                .OrderByDescending(e => e.LastAccessedAt)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .Select(e => ToFact(e, e.FromNodeId))
                .ToList();
            return Task.FromResult(facts);
        }
    }

    public Task<SemanticEdge?> GetEdgeByIdAsync(string edgeId)
    {
        lock (_lock)
        {
            var json = Scalar("SELECT json FROM edges WHERE id = $id", null, ("$id", edgeId));
            return Task.FromResult(json == null ? null : Read<SemanticEdge>(json));
        }
    }

    public Task<SemanticEdge?> ReviseAsync(string edgeId, IReadOnlyList<EdgeSource> sources, IReadOnlyDictionary<string, string> metadata)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction(deferred: false);
            var edge = LoadEdge(edgeId, transaction);
            if (edge == null) return Task.FromResult<SemanticEdge?>(null);
            edge.Sources = sources.Select(Copy).ToList();
            edge.Metadata = new Dictionary<string, string>(metadata);
            edge.Confidence = _engine.ComputeConfidence(edge.Sources);
            var saved = SaveEdge(edge, transaction);
            transaction.Commit();
            return Task.FromResult<SemanticEdge?>(Read<SemanticEdge>(saved));
        }
    }

    public Task<bool> DeleteEdgeAsync(string edgeId)
    {
        lock (_lock)
        {
            using var command = Command("DELETE FROM edges WHERE id = $id", null, ("$id", edgeId));
            return Task.FromResult(command.ExecuteNonQuery() > 0);
        }
    }

    public Task<int> SetSourceReliabilityAsync(string sourceId, double reliability)
    {
        lock (_lock)
        {
            using var transaction = _connection.BeginTransaction(deferred: false);
            // The JSON text narrows the search; the parsed sources decide
            var needle = $"\"SourceId\":{JsonSerializer.Serialize(sourceId)}";
            var changed = 0;
            foreach (var edge in Edges("SELECT json FROM edges WHERE instr(json, $needle) > 0", transaction, ("$needle", needle)))
            {
                if (!edge.Sources.Any(s => s.SourceId == sourceId)) continue;
                foreach (var source in edge.Sources.Where(s => s.SourceId == sourceId)) source.Reliability = reliability;
                edge.Confidence = _engine.ComputeConfidence(edge.Sources);
                SaveEdge(edge, transaction);
                changed++;
            }
            transaction.Commit();
            return Task.FromResult(changed);
        }
    }

    /// <summary>Forgets everything (the demo's Start over).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            Execute("DELETE FROM edges; DELETE FROM nodes;");
        }
    }

    /// <summary>Every edge, ordered by id (for inspection and tests).</summary>
    public IReadOnlyList<SemanticEdge> AllEdges()
    {
        lock (_lock)
        {
            return Edges("SELECT json FROM edges").OrderBy(e => e.Id, StringComparer.Ordinal).ToList();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _connection.Dispose();
        }
    }

    // ------------------------------------------------------------------ storage

    private void CreateSchema()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version", null) ?? "0");
        if (version > SchemaVersion)
            throw new InvalidOperationException($"{Path} was written by a newer PrimeForge (graph schema {version}; this one reads {SchemaVersion}).");
        Execute("""
            CREATE TABLE IF NOT EXISTS nodes (id TEXT PRIMARY KEY, json TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS edges (
                id TEXT PRIMARY KEY,
                from_id TEXT NOT NULL,
                to_id TEXT NOT NULL,
                type TEXT NOT NULL,
                last_accessed INTEGER NOT NULL,
                confidence REAL NOT NULL,
                sources INTEGER NOT NULL,
                json TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS nodes_name ON nodes (json_extract(json, '$.Name'));
            CREATE INDEX IF NOT EXISTS edges_from ON edges (from_id);
            CREATE INDEX IF NOT EXISTS edges_to ON edges (to_id);
            CREATE INDEX IF NOT EXISTS edges_recent ON edges (last_accessed DESC, id);
            """);
        Execute($"PRAGMA user_version = {SchemaVersion};");
    }

    private void AddNode(SemanticNode node, SqliteTransaction transaction)
    {
        using var command = Command("INSERT OR IGNORE INTO nodes (id, json) VALUES ($id, $json)", transaction,
            ("$id", node.Id), ("$json", JsonSerializer.Serialize(node)));
        command.ExecuteNonQuery();
    }

    private SemanticEdge? LoadEdge(string id, SqliteTransaction transaction)
    {
        var json = Scalar("SELECT json FROM edges WHERE id = $id", transaction, ("$id", id));
        return json == null ? null : Read<SemanticEdge>(json);
    }

    /// <summary>Writes the edge and returns the JSON stored.</summary>
    private string SaveEdge(SemanticEdge edge, SqliteTransaction transaction)
    {
        var json = JsonSerializer.Serialize(edge);
        using var command = Command("""
            INSERT INTO edges (id, from_id, to_id, type, last_accessed, confidence, sources, json)
            VALUES ($id, $from, $to, $type, $last, $confidence, $sources, $json)
            ON CONFLICT (id) DO UPDATE SET last_accessed = excluded.last_accessed, confidence = excluded.confidence,
                sources = excluded.sources, json = excluded.json
            """, transaction,
            ("$id", edge.Id), ("$from", edge.FromNodeId), ("$to", edge.ToNodeId), ("$type", edge.Type),
            ("$last", edge.LastAccessedAt.Ticks), ("$confidence", edge.Confidence), ("$sources", edge.Sources.Count), ("$json", json));
        command.ExecuteNonQuery();
        return json;
    }

    private List<SemanticEdge> Edges(string sql, params (string Name, object Value)[] parameters) => Edges(sql, null, parameters);

    private List<SemanticEdge> Edges(string sql, SqliteTransaction? transaction, params (string Name, object Value)[] parameters)
    {
        var edges = new List<SemanticEdge>();
        using var command = Command(sql, transaction, parameters);
        using var reader = command.ExecuteReader();
        while (reader.Read()) edges.Add(Read<SemanticEdge>(reader.GetString(0)));
        return edges;
    }

    private string? Scalar(string sql, SqliteTransaction? transaction, params (string Name, object Value)[] parameters)
    {
        using var command = Command(sql, transaction, parameters);
        return command.ExecuteScalar() switch { null or DBNull => null, var value => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) };
    }

    private void Execute(string sql)
    {
        using var command = Command(sql, null);
        command.ExecuteNonQuery();
    }

    private SqliteCommand Command(string sql, SqliteTransaction? transaction, params (string Name, object Value)[] parameters)
    {
        var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private EdgeFact ToFact(SemanticEdge edge, string fromPerspectiveOf)
    {
        var strength = _engine.GetStrength(edge);
        var outgoing = edge.FromNodeId == fromPerspectiveOf;
        return new EdgeFact
        {
            Edge = edge,
            Outgoing = outgoing,
            OtherNodeId = outgoing ? edge.ToNodeId : edge.FromNodeId,
            Activation = strength.Activation,
            RetrievalProbability = strength.RetrievalProbability
        };
    }

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json)!;

    private static T Copy<T>(T value) => Read<T>(JsonSerializer.Serialize(value));
}

using System.Text.Json;
using Neo4j.Driver;

namespace PrimeForge;

public class Neo4jSemanticEdgeRepository : ISemanticEdgeRepository
{
    private readonly IDriver _driver;
    private readonly IReinforcementEngine _engine;
    private readonly ReinforcementConfig _config;
    private readonly IClock _clock;

    public Neo4jSemanticEdgeRepository(IDriver driver, IReinforcementEngine engine, ReinforcementConfig config, IClock clock)
    {
        _driver = driver;
        _engine = engine;
        _config = config;
        _clock = clock;
    }

    public async Task EnsureSchemaAsync()
    {
        await using var session = _driver.AsyncSession();
        foreach (var statement in SemanticEdgeCypher.SchemaStatements())
        {
            await session.ExecuteWriteAsync(async tx => await (await tx.RunAsync(statement)).ConsumeAsync());
        }
    }

    public async Task<SemanticEdge> UpsertAndReinforceAsync(EdgeUpsertRequest request)
    {
        var access = request.Access;
        var source = access.Signal == ReinforcementSignal.Assertion ? request.Source : null;
        var parameters = new Dictionary<string, object>
        {
            ["fromId"] = request.From.Id,
            ["fromName"] = request.From.Name,
            ["fromScope"] = request.From.Scope.ToString(),
            ["toId"] = request.To.Id,
            ["toName"] = request.To.Name,
            ["toScope"] = request.To.Scope.ToString(),
            ["primeType"] = request.Type,
            ["edgeId"] = SemanticEdge.BuildId(request.From.Id, request.Type, request.To.Id),
            ["scope"] = request.Scope.ToString(),
            ["metadataJson"] = JsonSerializer.Serialize(request.Metadata),
            ["accessMs"] = ToMs(access.Timestamp),
            ["signal"] = access.Signal.ToString(),
            ["weight"] = access.Weight,
            // Neo4j arrays cannot hold nulls, so "" stands for "none"
            ["accessSourceId"] = access.SourceId ?? string.Empty,
            ["originEdgeId"] = access.OriginEdgeId ?? string.Empty,
            ["maxHistory"] = _config.MaxAccessHistory,
            ["hasSource"] = source != null,
            ["sourceId"] = source?.SourceId ?? string.Empty,
            ["sourceText"] = source?.RawText ?? string.Empty,
            ["sourceMs"] = source == null ? 0L : ToMs(source.Timestamp),
            ["sourceReliability"] = Math.Clamp(source?.Reliability ?? _config.DefaultSourceReliability, 0.0, 1.0),
            ["sourceProvenanceJson"] = source?.Provenance == null ? string.Empty : JsonSerializer.Serialize(source.Provenance)
        };

        var query = SemanticEdgeCypher.UpsertAndReinforce(SemanticEdgeCypher.ToRelationshipType(request.Type));
        await using var session = _driver.AsyncSession();
        var record = await session.ExecuteWriteAsync(async tx => await (await tx.RunAsync(query, parameters)).SingleAsync());
        return ToEdge(record);
    }

    public async Task<SemanticEdge?> GetEdgeAsync(string fromNodeId, string type, string toNodeId)
    {
        var records = await ReadAsync(SemanticEdgeCypher.EdgeByKey,
            new Dictionary<string, object> { ["fromId"] = fromNodeId, ["primeType"] = type, ["toId"] = toNodeId });
        return records.Count == 0 ? null : ToEdge(records[0]);
    }

    public async Task<SemanticNode?> GetNodeAsync(string nodeId)
    {
        var records = await ReadAsync(SemanticEdgeCypher.NodeById, new Dictionary<string, object> { ["nodeId"] = nodeId });
        return records.Count == 0 ? null : ToNode(records[0]);
    }

    public async Task<IReadOnlyList<SemanticNode>> FindNamedAsync(string name)
    {
        var records = await ReadAsync(SemanticEdgeCypher.NodesByName, new Dictionary<string, object> { ["name"] = name });
        return records.Select(ToNode).ToList();
    }

    private static SemanticNode ToNode(IRecord record) => new()
    {
        Id = record["id"].As<string>(),
        Name = record["name"].As<string>() ?? string.Empty,
        Scope = Enum.Parse<EdgeScope>(record["scope"].As<string>() ?? nameof(EdgeScope.Typical))
    };

    public async Task<IReadOnlyList<SemanticEdge>> GetEdgesForNodeAsync(string nodeId)
    {
        var records = await ReadAsync(SemanticEdgeCypher.EdgesForNode, new Dictionary<string, object> { ["nodeId"] = nodeId });
        return records.Select(ToEdge).ToList();
    }

    public async Task<IReadOnlyList<string>> GetTypicalsOfAsync(string instanceNodeId)
    {
        var records = await ReadAsync(SemanticEdgeCypher.TypicalsOf, new Dictionary<string, object> { ["nodeId"] = instanceNodeId });
        return records.Select(r => r["id"].As<string>()).ToList();
    }

    public async Task<IReadOnlyList<EdgeFact>> GetKnowledgeAboutAsync(string nodeId)
    {
        var parameters = StrengthParameters();
        parameters["nodeId"] = nodeId;
        return (await ReadAsync(SemanticEdgeCypher.KnowledgeAbout, parameters)).Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<EdgeFact>> GetStrongestAssociationsAsync(string nodeId, int topN)
    {
        var parameters = StrengthParameters();
        parameters["nodeId"] = nodeId;
        parameters["topN"] = topN;
        return (await ReadAsync(SemanticEdgeCypher.StrongestAssociations, parameters)).Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<EdgeFact>> GetHighStrengthLowConfidenceAsync(double minRetrievalProbability, double maxConfidence, int limit)
    {
        // Invert P = 1 / (1 + e^(-(A - tau) / s)) so the filter runs on activation inside Cypher
        var p = Math.Clamp(minRetrievalProbability, 1e-9, 1 - 1e-9);
        var minActivation = _config.RetrievalThreshold + _config.RetrievalNoise * Math.Log(p / (1 - p));

        var parameters = StrengthParameters();
        parameters["maxConfidence"] = maxConfidence;
        parameters["minActivation"] = minActivation;
        parameters["limit"] = limit;
        return (await ReadAsync(SemanticEdgeCypher.HighStrengthLowConfidence, parameters)).Select(ToFact).ToList();
    }

    public async Task<IReadOnlyList<EdgeFact>> GetRecentFactsAsync(int limit)
    {
        var parameters = StrengthParameters();
        parameters["limit"] = limit;
        return (await ReadAsync(SemanticEdgeCypher.RecentFacts, parameters)).Select(ToFact).ToList();
    }

    public async Task<SemanticEdge?> GetEdgeByIdAsync(string edgeId)
    {
        var records = await ReadAsync(SemanticEdgeCypher.EdgeById, new Dictionary<string, object> { ["edgeId"] = edgeId });
        return records.Count == 0 ? null : ToEdge(records[0]);
    }

    public async Task<SemanticEdge?> ReviseAsync(string edgeId, IReadOnlyList<EdgeSource> sources, IReadOnlyDictionary<string, string> metadata)
    {
        var parameters = new Dictionary<string, object>
        {
            ["edgeId"] = edgeId,
            ["sourceIds"] = sources.Select(s => s.SourceId).ToList(),
            ["sourceTexts"] = sources.Select(s => s.RawText).ToList(),
            ["sourceTimesMs"] = sources.Select(s => ToMs(s.Timestamp)).ToList(),
            ["sourceReliabilities"] = sources.Select(s => s.Reliability ?? _config.DefaultSourceReliability).ToList(),
            ["sourceProvenanceJson"] = sources.Select(s => s.Provenance == null ? string.Empty : JsonSerializer.Serialize(s.Provenance)).ToList(),
            ["metadataJson"] = JsonSerializer.Serialize(metadata),
            ["confidence"] = _engine.ComputeConfidence(sources)
        };
        await using var session = _driver.AsyncSession();
        var records = await session.ExecuteWriteAsync(async tx => await (await tx.RunAsync(SemanticEdgeCypher.ReviseEdge, parameters)).ToListAsync());
        return records.Count == 0 ? null : ToEdge(records[0]);
    }

    public async Task<bool> DeleteEdgeAsync(string edgeId)
    {
        await using var session = _driver.AsyncSession();
        var record = await session.ExecuteWriteAsync(async tx =>
            await (await tx.RunAsync(SemanticEdgeCypher.DeleteEdge, new Dictionary<string, object> { ["edgeId"] = edgeId })).SingleAsync());
        return record["deleted"].As<long>() > 0;
    }

    public async Task<int> SetSourceReliabilityAsync(string sourceId, double reliability)
    {
        await using var session = _driver.AsyncSession();
        var record = await session.ExecuteWriteAsync(async tx => await (await tx.RunAsync(SemanticEdgeCypher.SetSourceReliability,
            new Dictionary<string, object> { ["sourceId"] = sourceId, ["reliability"] = reliability })).SingleAsync());
        return (int)record["changed"].As<long>();
    }

    private Dictionary<string, object> StrengthParameters() => new()
    {
        ["nowMs"] = ToMs(_clock.UtcNow),
        ["unitMs"] = _config.DecayTimeUnit.TotalMilliseconds,
        ["minAge"] = _config.MinAgeUnits,
        ["decay"] = _config.DecayRate
    };

    private async Task<List<IRecord>> ReadAsync(string query, Dictionary<string, object> parameters)
    {
        await using var session = _driver.AsyncSession();
        return await session.ExecuteReadAsync(async tx => await (await tx.RunAsync(query, parameters)).ToListAsync());
    }

    private EdgeFact ToFact(IRecord record)
    {
        var activation = record["activation"].As<double?>() ?? double.NegativeInfinity;
        return new EdgeFact
        {
            Edge = ToEdge(record),
            OtherNodeId = record["otherId"].As<string>(),
            Outgoing = record["outgoing"].As<bool>(),
            Activation = activation,
            RetrievalProbability = _engine.RetrievalProbability(activation)
        };
    }

    private static SemanticEdge ToEdge(IRecord record)
    {
        var r = record["r"].As<IRelationship>();
        var p = r.Properties;

        var times = List<long>(p, "accessTimesMs");
        var signals = List<string>(p, "accessSignals");
        var weights = List<double>(p, "accessWeights");
        var accessSources = List<string>(p, "accessSourceIds");
        var origins = List<string>(p, "accessOriginEdgeIds");

        var sourceIds = List<string>(p, "sourceIds");
        var sourceTexts = List<string>(p, "sourceTexts");
        var sourceTimes = List<long>(p, "sourceTimesMs");
        var reliabilities = List<double>(p, "sourceReliabilities");
        var provenance = List<string>(p, "sourceProvenanceJson");

        return new SemanticEdge
        {
            Id = p["id"].As<string>(),
            FromNodeId = record["fromId"].As<string>(),
            ToNodeId = record["toId"].As<string>(),
            Type = p["primeType"].As<string>(),
            Scope = Enum.Parse<EdgeScope>(p["scope"].As<string>()),
            Confidence = p["confidence"].As<double>(),
            ReinforcementCount = p["reinforcementCount"].As<int>(),
            CreatedAt = FromMs(p["createdAtMs"].As<long>()),
            LastAccessedAt = FromMs(p["lastAccessedAtMs"].As<long>()),
            EvictedAccessCount = p["evictedAccessCount"].As<int>(),
            EvictedAccessWeight = p["evictedAccessWeight"].As<double>(),
            Metadata = JsonSerializer.Deserialize<Dictionary<string, string>>(p["metadataJson"].As<string>()) ?? new(),
            AccessHistory = times.Select((t, i) => new EdgeAccess
            {
                Timestamp = FromMs(t),
                Signal = Enum.Parse<ReinforcementSignal>(signals[i]),
                Weight = weights[i],
                SourceId = NullIfEmpty(accessSources[i]),
                OriginEdgeId = NullIfEmpty(origins[i])
            }).ToList(),
            Sources = sourceIds.Select((id, i) => new EdgeSource
            {
                SourceId = id,
                RawText = sourceTexts[i],
                Timestamp = FromMs(sourceTimes[i]),
                Reliability = reliabilities[i],
                Provenance = provenance[i].Length == 0 ? null : JsonSerializer.Deserialize<ProvenanceInfo>(provenance[i])
            }).ToList()
        };
    }

    private static List<T> List<T>(IReadOnlyDictionary<string, object> properties, string key) =>
        properties.TryGetValue(key, out var value) && value != null ? value.As<List<T>>() : new List<T>();

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static long ToMs(DateTime utc) => (long)(DateTime.SpecifyKind(utc, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalMilliseconds;

    private static DateTime FromMs(long ms) => DateTime.UnixEpoch.AddMilliseconds(ms);
}

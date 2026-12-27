using System.Text.RegularExpressions;

namespace PrimeForge;

/// <summary>
/// Cypher for reinforced semantic edges.
///
/// Storage layout:
///   (:Concept {id, name, scope})-[:REL_TYPE {primeType, id, scope, confidence, reinforcementCount, ...}]->(:Concept)
/// REL_TYPE is the prime relation sanitized to a Neo4j relationship type (on(thing, surface) -> ON_THING_SURFACE);
/// the original is kept in primeType and is part of the MERGE key. Access history and sources are stored as
/// parallel primitive arrays (index i of accessTimesMs / accessSignals / accessWeights ... describes one event)
/// because Neo4j properties cannot hold lists of maps.
///
/// Strength is never stored: queries compute it at read time with StrengthSumExpression, which mirrors
/// ReinforcementEngine.GetStrength (including the Petrov tail for evicted accesses).
/// </summary>
public static class SemanticEdgeCypher
{
    public static readonly string[] CoreRelationshipTypes = { "IS", "HAS", "DESCRIPTOR", "POSSESSION_OF", "PARTICIPANT" };

    private static readonly Regex ValidRelationshipType = new("^[A-Z][A-Z0-9_]*$", RegexOptions.Compiled);

    /// <summary>Maps a prime relation to a safe relationship type. Only output matching ^[A-Z][A-Z0-9_]*$ is ever interpolated into Cypher.</summary>
    public static string ToRelationshipType(string primeType)
    {
        var upper = Regex.Replace(primeType.ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_');
        if (upper.Length > 0 && char.IsDigit(upper[0])) upper = "R_" + upper;
        if (!ValidRelationshipType.IsMatch(upper))
            throw new ArgumentException($"Cannot map prime type '{primeType}' to a relationship type.", nameof(primeType));
        return upper;
    }

    public static IEnumerable<string> SchemaStatements()
    {
        yield return "CREATE CONSTRAINT concept_id IF NOT EXISTS FOR (c:Concept) REQUIRE c.id IS UNIQUE";
        yield return "CREATE INDEX concept_name IF NOT EXISTS FOR (c:Concept) ON (c.name)";
        yield return "CREATE INDEX concept_scope IF NOT EXISTS FOR (c:Concept) ON (c.scope)";
        foreach (var type in CoreRelationshipTypes)
        {
            var lower = type.ToLowerInvariant();
            yield return $"CREATE INDEX rel_{lower}_id IF NOT EXISTS FOR ()-[r:{type}]-() ON (r.id)";
            yield return $"CREATE INDEX rel_{lower}_confidence IF NOT EXISTS FOR ()-[r:{type}]-() ON (r.confidence)";
        }
    }

    /// <summary>
    /// MERGE nodes and edge, append the access event (evicting beyond $maxHistory into the aggregate),
    /// append the source for assertions, and recompute confidence as noisy-OR over distinct source ids. One round trip.
    /// </summary>
    public static string UpsertAndReinforce(string relationshipType) => $@"
MERGE (a:Concept {{id: $fromId}})
  ON CREATE SET a.name = $fromName, a.scope = $fromScope
MERGE (b:Concept {{id: $toId}})
  ON CREATE SET b.name = $toName, b.scope = $toScope
MERGE (a)-[r:{relationshipType} {{primeType: $primeType}}]->(b)
  ON CREATE SET r.id = $edgeId, r.scope = $scope, r.metadataJson = $metadataJson,
                r.createdAtMs = $accessMs, r.reinforcementCount = 0, r.confidence = 0.0,
                r.accessTimesMs = [], r.accessSignals = [], r.accessWeights = [],
                r.accessSourceIds = [], r.accessOriginEdgeIds = [],
                r.evictedAccessCount = 0, r.evictedAccessWeight = 0.0,
                r.sourceIds = [], r.sourceTexts = [], r.sourceTimesMs = [],
                r.sourceReliabilities = [], r.sourceProvenanceJson = []
WITH r,
     r.accessTimesMs + $accessMs AS times,
     r.accessSignals + $signal AS signals,
     r.accessWeights + $weight AS weights,
     r.accessSourceIds + $accessSourceId AS accessSources,
     r.accessOriginEdgeIds + $originEdgeId AS origins
WITH r, times, signals, weights, accessSources, origins,
     CASE WHEN size(times) > $maxHistory THEN size(times) - $maxHistory ELSE 0 END AS evict
SET r.reinforcementCount = r.reinforcementCount + 1,
    r.lastAccessedAtMs = $accessMs,
    r.evictedAccessCount = r.evictedAccessCount + evict,
    r.evictedAccessWeight = r.evictedAccessWeight + reduce(w = 0.0, x IN weights[0..evict] | w + x),
    r.accessTimesMs = times[evict..],
    r.accessSignals = signals[evict..],
    r.accessWeights = weights[evict..],
    r.accessSourceIds = accessSources[evict..],
    r.accessOriginEdgeIds = origins[evict..]
FOREACH (_ IN CASE WHEN $hasSource THEN [1] ELSE [] END |
  SET r.sourceIds = r.sourceIds + $sourceId,
      r.sourceTexts = r.sourceTexts + $sourceText,
      r.sourceTimesMs = r.sourceTimesMs + $sourceMs,
      r.sourceReliabilities = r.sourceReliabilities + $sourceReliability,
      r.sourceProvenanceJson = r.sourceProvenanceJson + $sourceProvenanceJson)
WITH r, reduce(acc = [], s IN r.sourceIds | CASE WHEN s IN acc THEN acc ELSE acc + s END) AS distinctIds
SET r.confidence = 1.0 - reduce(p = 1.0, sid IN distinctIds |
      p * (1.0 - reduce(m = 0.0, i IN range(0, size(r.sourceIds) - 1) |
        CASE WHEN r.sourceIds[i] = sid AND r.sourceReliabilities[i] > m THEN r.sourceReliabilities[i] ELSE m END)))
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId";

    /// <summary>
    /// Cypher expression for sum_j w_j * t_j^-d (+ Petrov tail). Activation = log(sum).
    /// Needs $nowMs, $unitMs, $minAge, $decay.
    /// </summary>
    public static string StrengthSumExpression(string r)
    {
        string Age(string ms) =>
            $"(CASE WHEN toFloat($nowMs - {ms}) / $unitMs < $minAge THEN $minAge ELSE toFloat($nowMs - {ms}) / $unitMs END)";

        var tn = Age($"{r}.createdAtMs");
        var tk = $"(CASE WHEN size({r}.accessTimesMs) > 0 THEN {Age($"{r}.accessTimesMs[0]")} ELSE {tn} END)";

        var recent = $"reduce(s = 0.0, i IN range(0, size({r}.accessTimesMs) - 1) | s + {r}.accessWeights[i] * {Age($"{r}.accessTimesMs[i]")} ^ (-$decay))";
        var evicted = $@"(CASE
      WHEN {r}.evictedAccessCount = 0 OR {r}.evictedAccessWeight <= 0 THEN 0.0
      WHEN {tn} - {tk} < 1e-9 THEN {r}.evictedAccessWeight * {tn} ^ (-$decay)
      ELSE {r}.evictedAccessWeight * ({tn} ^ (1 - $decay) - {tk} ^ (1 - $decay)) / ((1 - $decay) * ({tn} - {tk}))
    END)";
        return $"({recent} + {evicted})";
    }

    private static string WithActivation(string carried) => $@"
WITH {carried}, {StrengthSumExpression("r")} AS strengthSum
WITH {carried}, CASE WHEN strengthSum > 0 THEN log(strengthSum) ELSE null END AS activation";

    /// <summary>Everything we know about X, with sources: most-confident first.</summary>
    public static readonly string KnowledgeAbout = $@"
MATCH (c:Concept {{id: $nodeId}})-[r]-(o:Concept)
WITH r, o, startNode(r) = c AS outgoing
{WithActivation("r, o, outgoing")}
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId, o.id AS otherId, outgoing, activation
ORDER BY r.confidence DESC, activation DESC, r.id";

    /// <summary>Top-N strongest associations of X by lazily computed activation.</summary>
    public static readonly string StrongestAssociations = $@"
MATCH (c:Concept {{id: $nodeId}})-[r]-(o:Concept)
WITH r, o, startNode(r) = c AS outgoing
{WithActivation("r, o, outgoing")}
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId, o.id AS otherId, outgoing, activation
ORDER BY activation DESC, r.id
LIMIT $topN";

    /// <summary>
    /// High strength, low confidence: repeated a lot but poorly sourced (possible misinformation).
    /// Edges with no sources at all (pure generalizations) are inferred, not asserted, and are excluded.
    /// </summary>
    public static readonly string HighStrengthLowConfidence = $@"
MATCH (a:Concept)-[r]->(b:Concept)
WHERE size(r.sourceIds) > 0 AND r.confidence <= $maxConfidence
{WithActivation("r, a, b")}
WHERE activation >= $minActivation
RETURN r, a.id AS fromId, b.id AS toId, b.id AS otherId, true AS outgoing, activation
ORDER BY activation - r.confidence DESC, r.id
LIMIT $limit";

    /// <summary>Every edge, most recently used first (browsing memory).</summary>
    public static readonly string RecentFacts = $@"
MATCH (a:Concept)-[r]->(b:Concept)
WITH r, a, b ORDER BY r.lastAccessedAtMs DESC, r.id LIMIT $limit
{WithActivation("r, a, b")}
RETURN r, a.id AS fromId, b.id AS toId, b.id AS otherId, true AS outgoing, activation
ORDER BY r.lastAccessedAtMs DESC, r.id";

    public static readonly string EdgesForNode = @"
MATCH (c:Concept {id: $nodeId})-[r]-(:Concept)
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId
ORDER BY r.id";

    public static readonly string EdgeByKey = @"
MATCH (:Concept {id: $fromId})-[r {primeType: $primeType}]->(:Concept {id: $toId})
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId";

    public static readonly string EdgeById = @"
MATCH ()-[r]->() WHERE r.id = $edgeId
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId";

    /// <summary>Replaces an edge's sources and metadata (a reviewer's correction); confidence is computed by the caller.</summary>
    public static readonly string ReviseEdge = @"
MATCH ()-[r]->() WHERE r.id = $edgeId
SET r.sourceIds = $sourceIds, r.sourceTexts = $sourceTexts, r.sourceTimesMs = $sourceTimesMs,
    r.sourceReliabilities = $sourceReliabilities, r.sourceProvenanceJson = $sourceProvenanceJson,
    r.metadataJson = $metadataJson, r.confidence = $confidence
RETURN r, startNode(r).id AS fromId, endNode(r).id AS toId";

    public static readonly string DeleteEdge = @"
MATCH ()-[r]->() WHERE r.id = $edgeId
DELETE r
RETURN count(*) AS deleted";

    /// <summary>Every claim from one source takes a new reliability; confidence is recomputed as noisy-OR over distinct sources.</summary>
    public static readonly string SetSourceReliability = @"
MATCH ()-[r]->() WHERE $sourceId IN r.sourceIds
SET r.sourceReliabilities = [i IN range(0, size(r.sourceIds) - 1) |
      CASE WHEN r.sourceIds[i] = $sourceId THEN $reliability ELSE r.sourceReliabilities[i] END]
WITH r, reduce(acc = [], s IN r.sourceIds | CASE WHEN s IN acc THEN acc ELSE acc + s END) AS distinctIds
SET r.confidence = 1.0 - reduce(p = 1.0, sid IN distinctIds |
      p * (1.0 - reduce(m = 0.0, i IN range(0, size(r.sourceIds) - 1) |
        CASE WHEN r.sourceIds[i] = sid AND r.sourceReliabilities[i] > m THEN r.sourceReliabilities[i] ELSE m END)))
RETURN count(r) AS changed";

    public static readonly string NodeById = "MATCH (c:Concept {id: $nodeId}) RETURN c.id AS id, c.name AS name, c.scope AS scope";

    public static readonly string NodesByName = "MATCH (c:Concept {name: $name}) RETURN c.id AS id, c.name AS name, c.scope AS scope";

    public static readonly string TypicalsOf = @"
MATCH (:Concept {id: $nodeId})-[r:IS {primeType: 'IS'}]->(t:Concept {scope: 'Typical'})
RETURN DISTINCT t.id AS id
ORDER BY id";
}

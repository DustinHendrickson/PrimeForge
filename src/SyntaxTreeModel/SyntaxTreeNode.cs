namespace PrimeForge;

/// <summary>
/// One node of the dependency-style syntax tree. Clause heads are verbs (DepRole root / advcl / ccomp / xcomp /
/// conj / relcl); their children carry Universal-Dependencies-style roles (nsubj, dobj, attr, acomp, prep, pobj,
/// det, amod, poss, neg, aux, mark, advmod, npadvmod, expl, agent, cc).
/// </summary>
public class SyntaxTreeNode
{
    public string NodeId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Lemma { get; set; } = string.Empty;
    public int TokenStart { get; set; }
    public int TokenEnd { get; set; }
    public string PosTag { get; set; } = string.Empty;
    public string DepRole { get; set; } = string.Empty;
    public Dictionary<string, string> Features { get; set; } = new();
    public List<SyntaxTreeNode> Children { get; set; } = new();

    public IEnumerable<SyntaxTreeNode> ChildrenWith(params string[] roles) => Children.Where(c => roles.Contains(c.DepRole));

    public SyntaxTreeNode? ChildWith(string role) => Children.FirstOrDefault(c => c.DepRole == role);

    public string Feature(string key) => Features.GetValueOrDefault(key, string.Empty);

    /// <summary>Compact bracketed rendering for debugging and tests: (is/VBZ nsubj:(Dustin/NNP) attr:(human/NN)).</summary>
    public override string ToString() =>
        Children.Count == 0
            ? $"({Label}/{PosTag})"
            : $"({Label}/{PosTag} {string.Join(" ", Children.Select(c => $"{c.DepRole}:{c}"))})";
}

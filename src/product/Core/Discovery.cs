namespace Architecture.Policy;

public sealed record EntitySignals(bool Identity, bool EntityMarker, bool Transition, bool Mapping,
    bool ValueMarker, bool Declared, bool Convention, bool Contract, bool Save, bool Owns,
    int Owners, bool UnresolvedOwnership);
public sealed record EntityReview(int Score, string Classification, string RootStatus);

public static partial class Engine
{
    // A signal counts once, even for partial classes or multiple saves and declarations.
    // This is evidence for a human reviewer. No purity decision consumes the ranking.
    public static EntityReview RankEntity(EntitySignals s)
    {
        var marked = s.Declared || s.Convention;
        var owned = s.Owners > 0;
        var conflict = s.Owners > 1 || owned && (marked || s.Contract || s.Save);
        var score = (s.Identity ? 2 : 0) + (s.EntityMarker ? 3 : 0) + (s.Transition ? 1 : 0)
            + (s.Mapping ? 3 : 0) + (marked ? 3 : 0) + (s.Owns || owned ? 1 : 0) + (s.Contract ? 1 : 0);
        var root = conflict ? "Conflict" : s.Declared ? "Declared" : s.Convention ? "Candidate"
            : !owned && !s.UnresolvedOwnership && s.Contract && s.Transition && s.Identity ? "Inferred" : "Uncertain";
        var classification = conflict || s.UnresolvedOwnership || s.ValueMarker && score >= 3 ? "Review"
            : s.ValueMarker ? "ValueObject" : score >= 3 ? "EntityCandidate" : "Uncertain";
        return new EntityReview(score, classification, root);
    }
}

using System.Collections.Immutable;

namespace Architecture.Policy;

public sealed record EntitySignals(bool Identity, bool EntityMarker, bool Transition, bool Mapping,
    bool ValueMarker, bool Declared, bool Convention, bool Contract, bool Repository, bool Save, bool Owns,
    int Owners, bool UnresolvedOwnership, bool UnresolvedOwner = false);
public sealed record EntityReview(int Score, string Classification, string RootStatus);

public static partial class Engine
{
    public static bool OwnershipConflict(EntitySignals s) => s.Owners > 1 ||
        s.Owners > 0 && (s.Declared || s.Convention || s.Contract || s.Repository || s.Save);

    // A signal counts once, even for partial classes or multiple saves and declarations.
    // This is evidence for a human reviewer. No purity decision consumes the ranking.
    public static EntityReview RankEntity(EntitySignals s)
    {
        var marked = s.Declared || s.Convention;
        var owned = s.Owners > 0;
        var conflict = OwnershipConflict(s);
        var score = (s.Identity ? 2 : 0) + (s.EntityMarker ? 3 : 0) + (s.Transition ? 1 : 0)
            + (s.Mapping ? 3 : 0) + (marked ? 3 : 0) + (s.Owns || owned ? 1 : 0) + (s.Contract || s.Repository ? 1 : 0);
        var root = conflict ? "Conflict" : s.Declared ? "Declared" : s.Convention ? "Candidate"
            : !owned && !s.UnresolvedOwnership && (s.Contract || s.Repository) && s.Transition && s.Identity ? "Inferred" : "Uncertain";
        var classification = conflict || s.UnresolvedOwnership || s.ValueMarker && score >= 3 ? "Review"
            : s.ValueMarker ? "ValueObject" : score >= 3 ? "EntityCandidate" : "Uncertain";
        return new EntityReview(score, classification, root);
    }

    // A high score still leaves a decision to the reviewer. Say which one, without implying that points are proof.
    public static string? ExplainReview(EntitySignals s) =>
        RankEntity(s) is not { Score: >= 3 } r ? null
        : s.Owners > 1 && !(s.Declared || s.Convention || s.Contract || s.Repository || s.Save)
            ? "More than one type holds it. Decide which one owns it, or whether they share it."
        : OwnershipConflict(s) ? "The evidence conflicts. Decide whether this is a root or a child."
        : s.UnresolvedOwner ? "The score does not settle who owns it. Check the unresolved ownership."
        : s.UnresolvedOwnership ? "The score does not show whether it owns the elements of its list. Check the unresolved ownership."
        : s.ValueMarker ? "It has entity evidence and a value object marker. Decide which one is right."
        : r.RootStatus == "Uncertain" && (s.Contract || s.Repository || s.Save)
            ? "It is saved on its own, but the other evidence for a root is incomplete."
        : r.RootStatus == "Uncertain" ? "The score counts signals, and none of them shows that this is a root."
        : "The score counts signals. It does not show whether other code shares an instance or whether each change keeps its rules.";

    // Say what supports a root status and what is absent. Keep each kind of evidence separate,
    // so that a marker alone never reads like an observed lifecycle.
    public static ImmutableArray<string> ExplainRoot(EntitySignals s, ImmutableArray<string> unresolved)
    {
        var marked = s.Declared || s.Convention;
        var stored = s.Contract || s.Repository;
        const string held = "Another type holds it in a collection";
        ImmutableArray<(bool Applies, string Text)> reasons =
        [
            (s.Owners > 1, "More than one type holds it in a collection."),
            (s.Owners == 1 && !marked && !stored && !s.Save, held + "."),
            (s.Owners > 0 && marked, held + ", but it has its own root marker."),
            (s.Owners > 0 && (stored || s.Save), held + ", but it is saved on its own."),
            (!unresolved.IsEmpty, "Unresolved ownership of " + string.Join(", ", unresolved) + "."),
            (s.ValueMarker, "A value object marker competes with any entity evidence."),
            (s.Declared, "A marker configured in the policy identifies it."),
            (s.Convention && !s.Declared, "A conventional marker identifies it."),
            (s.Identity || s.Transition || stored, "Observed " + Listed(s.Identity, s.Transition, stored) + "."),
            (s.Save && !stored, "A call saves it, but no contract names it."),
            (!s.Identity || !s.Transition || !stored, "Not observed: " + Listed(!s.Identity, !s.Transition, !stored) + ".")
        ];
        return [.. reasons.Where(r => r.Applies).Select(r => r.Text)];
    }

    // Say what stops a list from proving ownership. The kinds come from the discovery evidence.
    public static ImmutableArray<string> ExplainOwnership(ImmutableHashSet<string> kinds, bool external, bool ranked, bool shared)
    {
        ImmutableArray<(bool Applies, string Text)> reasons =
        [
            (external, "The element type is outside the analyzed project."),
            (!external && !ranked, "Discovery does not review this kind of element type."),
            (shared, "More than one list holds this type."),
            (kinds.Contains("ownership-cycle"), "The relationship leads back to its owner."),
            (kinds.Contains("ownership-conflict"), "The element has its own root evidence or another owner."),
            (kinds.Contains("unknown-list"), "The list does not start as a new empty list that only this owner holds."),
            (kinds.Contains("unresolved-use"), "The list is replaced, aliased or handed to other code."),
            (kinds.Contains("caller-supplied"), "A caller supplies the element."),
            (kinds.Contains("retained-child"), "Another reference may keep the new element."),
            (kinds.Contains("reused-child"), "One element can be added more than once."),
            (kinds.Contains("unknown-child"), "The origin of an added element is unknown."),
            (!kinds.Contains("insert") && !kinds.Contains("populate") && !kinds.Contains("caller-supplied") &&
                !kinds.Contains("retained-child") && !kinds.Contains("reused-child") && !kinds.Contains("unknown-child"),
                "No insertion was observed.")
        ];
        return [.. reasons.Where(r => r.Applies).Select(r => r.Text)];
    }

    private static string Listed(bool identity, bool transition, bool contract)
    {
        ImmutableArray<(bool Applies, string Text)> kinds =
            [(identity, "identity"), (transition, "own state transition"), (contract, "save or repository contract")];
        return string.Join(", ", kinds.Where(k => k.Applies).Select(k => k.Text));
    }
}

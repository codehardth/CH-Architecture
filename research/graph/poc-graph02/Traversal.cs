using System.Collections.Immutable;

namespace ArchitectureGraph;

public sealed record Arc(int Edge, int Target, Relation Relation, Confidence Status);
public sealed record Index(ImmutableArray<ImmutableArray<Arc>> Outgoing, ImmutableArray<ImmutableArray<Arc>> Incoming);
public sealed record Step(Relation Relation, bool Reverse, bool Repeat);
public sealed record Match(int End, bool Review, ImmutableArray<int> Edges);
public sealed record Search(bool Truncated, ImmutableArray<Match> Matches);

public static class Traversal
{
    private sealed record State(int Node, int Position, bool Review, ImmutableArray<int> Path);

    // BFS over (vertex, pattern position, evidence class). A '+' consumes at least one
    // edge and branches to both the next token and another occurrence of this token.
    public static Search Find(Index graph, int start, ImmutableArray<Step> pattern, int maxDepth)
    {
        var pending = ImmutableQueue<State>.Empty.Enqueue(new(start, 0, false, []));
        var seen = ImmutableHashSet<long>.Empty;
        var matches = ImmutableList<Match>.Empty;
        var cut = false;
        while (!pending.IsEmpty)
        {
            var state = pending.Peek();
            pending = pending.Dequeue();
            long key = ((long)state.Node * (pattern.Length + 1) + state.Position) * 2 + (state.Review ? 1 : 0);
            if (seen.Contains(key)) continue;
            seen = seen.Add(key);
            if (state.Path.Length > maxDepth)
            {
                cut = true;
                continue;
            }
            if (state.Position == pattern.Length)
            {
                matches = matches.Add(new(state.Node, state.Review, state.Path));
                continue;
            }
            var step = pattern[state.Position];
            var edges = step.Reverse ? graph.Incoming[state.Node] : graph.Outgoing[state.Node];
            foreach (var arc in edges)
            {
                if (arc.Relation != step.Relation) continue;
                var review = state.Review || arc.Status is Confidence.Inferred or Confidence.Unresolved;
                var next = new State(arc.Target, state.Position + 1, review, state.Path.Add(arc.Edge));
                pending = pending.Enqueue(next);
                if (step.Repeat) pending = pending.Enqueue(next with { Position = state.Position });
            }
        }
        return new(cut, matches.ToImmutableArray());
    }
}

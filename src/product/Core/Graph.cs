using System.Collections.Immutable;

namespace Architecture.Policy;

public static partial class Engine
{
    // Vertices are indexed by repository path in ordinal order. Follow actual direct edges,
    // including permitted ones. An iterative DFS keeps long dependency chains off the call stack.
    public static ImmutableArray<int> FindCycle(ImmutableArray<ImmutableArray<int>> edges)
    {
        var done = ImmutableHashSet<int>.Empty;
        for (var start = 0; start < edges.Length; start++)
        {
            if (done.Contains(start)) continue;
            var path = ImmutableArray.Create(start);
            var next = ImmutableStack.Create(0);
            while (!next.IsEmpty)
            {
                var vertex = path[path.Length - 1];
                var position = next.Peek();
                next = next.Pop();
                if (position == edges[vertex].Length)
                {
                    done = done.Add(vertex);
                    path = path.RemoveAt(path.Length - 1);
                    continue;
                }
                next = next.Push(position + 1);
                var target = edges[vertex][position];
                if (done.Contains(target)) continue;
                var first = path.IndexOf(target);
                if (first >= 0) return path.RemoveRange(0, first).Add(target);
                path = path.Add(target);
                next = next.Push(0);
            }
        }
        return [];
    }

    // Projects that can reach each other form one group. Groups and their members are in vertex order.
    public static ImmutableArray<ImmutableArray<int>> FindCycleGroups(ImmutableArray<ImmutableArray<int>> edges)
    {
        var reachable = ImmutableArray<ImmutableHashSet<int>>.Empty;
        for (var vertex = 0; vertex < edges.Length; vertex++) reachable = reachable.Add(Reach(edges, vertex));
        var groups = ImmutableArray<ImmutableArray<int>>.Empty;
        var placed = ImmutableHashSet<int>.Empty;
        for (var vertex = 0; vertex < edges.Length; vertex++)
        {
            if (placed.Contains(vertex) || !reachable[vertex].Contains(vertex)) continue;
            var group = ImmutableArray<int>.Empty;
            for (var other = vertex; other < edges.Length; other++)
                if (reachable[vertex].Contains(other) && reachable[other].Contains(vertex))
                {
                    group = group.Add(other);
                    placed = placed.Add(other);
                }
            groups = groups.Add(group);
        }
        return groups;
    }

    // Drop every edge that leaves the group, keeping vertex numbers.
    public static ImmutableArray<ImmutableArray<int>> Within(ImmutableArray<ImmutableArray<int>> edges, ImmutableArray<int> group)
    {
        var result = ImmutableArray<ImmutableArray<int>>.Empty;
        for (var vertex = 0; vertex < edges.Length; vertex++)
        {
            var kept = ImmutableArray<int>.Empty;
            if (group.Contains(vertex))
                foreach (var target in edges[vertex])
                    if (group.Contains(target)) kept = kept.Add(target);
            result = result.Add(kept);
        }
        return result;
    }

    // Vertices at the end of at least one edge from start. Contains start only when it lies on a cycle.
    private static ImmutableHashSet<int> Reach(ImmutableArray<ImmutableArray<int>> edges, int start)
    {
        var seen = ImmutableHashSet<int>.Empty;
        var pending = ImmutableStack.Create(start);
        while (!pending.IsEmpty)
        {
            var vertex = pending.Peek();
            pending = pending.Pop();
            foreach (var target in edges[vertex])
            {
                if (seen.Contains(target)) continue;
                seen = seen.Add(target);
                pending = pending.Push(target);
            }
        }
        return seen;
    }
}

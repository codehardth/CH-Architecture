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
}

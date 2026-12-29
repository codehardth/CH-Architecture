namespace Discovery;

public sealed record Write(string Receiver, string DeclaringType, string Member, string Storage,
    bool Inherited, string File, int Line, int Column);
public sealed record Mutation(Write Write, string Strict, string Proposed, bool Approved);

public static class Preview
{
    // A projection of this write only. Keep separate diagnostics on the same line.
    public static Mutation[] Compare(Write[] writes, string[] approved) =>
        writes.Select(w => Decide(w, approved.Any(name => name == w.Receiver))).ToArray();

    static Mutation Decide(Write write, bool approved)
    {
        var direct = write.Storage is "field" or "auto-property";
        return new(write, "FC012", approved && direct ? "FC012M" : "FC012", approved);
    }
}

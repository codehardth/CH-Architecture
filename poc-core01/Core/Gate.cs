namespace Architecture.Core;

public enum Verdict { Pass = 0, Block = 1, Failed = 2, Review = 3 }
public readonly record struct Check(string Name, string Status, int Exit);

public static class Gate
{
    private static string Slot(int i) => i switch
    {
        0 => "backend", 1 => "frontend", 2 => "database", 3 => "rest",
        4 => "grpc", 5 => "sse", 6 => "ws", _ => ""
    };

    public static Verdict Decide(Check[] rows)
    {
        var i = 0;
        var result = Verdict.Pass;
        foreach (var row in rows)
        {
            if (i >= 7 || row.Name != Slot(i++)) return Verdict.Failed;
            switch (row.Status, row.Exit)
            {
                case ("pass", 0): break;
                case ("block", 1): result = Verdict.Block; break;
                case ("review", 3):
                    if (result == Verdict.Pass) result = Verdict.Review;
                    break;
                default: return Verdict.Failed;
            }
        }
        return i == 7 ? result : Verdict.Failed;
    }
}

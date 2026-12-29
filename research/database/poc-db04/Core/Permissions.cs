namespace KeySpace;

public enum Access { Read, Write, ReadWrite }

public static class Permissions
{
    private static bool Applies(string rule, string command, Category[] categories) => rule.Substring(1) switch
    {
        "@all" => true,
        var name => name == command ||
            categories.Any(c => "@" + c.Name == name && c.Commands.Any(x => x == command))
    };

    // Rules apply in order, so the last one that names the command decides.
    public static bool Runs(Selector selector, string command, Category[] categories) =>
        selector.Commands.LastOrDefault(rule => Applies(rule, command, categories))?[0] == '+';

    public static bool Matches(string pattern, string key)
    {
        if (pattern.Length == 0) return key.Length == 0;
        if (pattern[0] == '*')
            return Enumerable.Range(0, key.Length + 1).Any(i => Matches(pattern.Substring(1), key.Substring(i)));
        return key.Length > 0 && (pattern[0] == '?' || pattern[0] == key[0]) && Matches(pattern.Substring(1), key.Substring(1));
    }

    // Classes and escapes need their own parser. A rule that uses one is reported for review.
    public static bool Supported(string pattern) => !pattern.Any(c => c is '[' or ']' or '\\');

    public static bool Reaches(Selector selector, string key, Access access) =>
        (access == Access.Write || selector.Keys.Any(k => k.Read && Matches(k.Pattern, key))) &&
        (access == Access.Read || selector.Keys.Any(k => k.Write && Matches(k.Pattern, key)));

    public static bool Allows(Account account, string command, string? key, Access access, Category[] categories) =>
        account.Enabled && account.Selectors.Any(s => Runs(s, command, categories) &&
            (key == null || Reaches(s, key, access)));

    // Every key a pattern can match starts with the text before its first special character.
    public static string Literal(string pattern)
    {
        var length = Enumerable.Range(0, pattern.Length + 1)
            .First(i => i == pattern.Length || pattern[i] is '*' or '?' or '[' or '\\');
        return pattern.Substring(0, length);
    }
}

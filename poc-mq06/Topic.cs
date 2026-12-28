// The policy and the coverage check share this matcher. Coverage compares it with real broker deliveries.
public static class Topic
{
    // Topic words are case-sensitive. A star consumes one word and a hash consumes zero or more.
    public static bool Matches(string pattern, string key)
    {
        var words = key.Split('.');
        var match = new bool[words.Length + 1];
        match[0] = true;
        foreach (var token in pattern.Split('.'))
        {
            if (token == "#")
            {
                for (var i = 1; i <= words.Length; i++) match[i] |= match[i - 1];
            }
            else
            {
                for (var i = words.Length; i > 0; i--)
                    match[i] = match[i - 1] && (token == "*" || token == words[i - 1]);
                match[0] = false;
            }
        }
        return match[^1];
    }
}

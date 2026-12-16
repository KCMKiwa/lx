namespace Lx.Core;

/// <summary>Case-insensitive subsequence matching, scored so prefixes, word starts and runs win.</summary>
public static class Fuzzy
{
    /// <summary>
    /// Returns null when <paramref name="query"/> is not a subsequence of <paramref name="candidate"/>.
    /// An empty query scores 0. Finds the best-scoring alignment, so "vsc" hits the word starts of
    /// "Visual Studio Code".
    /// </summary>
    public static int? Score(string query, string candidate) => Match(query, candidate)?.Score;

    /// <summary>
    /// The character offsets (grapheme clusters, as Swift counts) in <paramref name="candidate"/>
    /// that the best alignment matches, for highlighting; empty when nothing matches or the
    /// candidate is too long to align.
    /// </summary>
    public static int[] Positions(string query, string candidate) =>
        Match(query, candidate)?.Positions ?? [];

    private static (int Score, int[] Positions)? Match(string query, string candidate)
    {
        var q = SwiftText.Characters(SwiftText.Lower(query));
        var c = SwiftText.Characters(candidate);
        var lower = SwiftText.Characters(SwiftText.Lower(candidate));
        if (q.Length == 0) return (0, []);
        if (lower.Length != c.Length || c.Length > 256)
        {
            return SwiftText.Lower(candidate).Contains(SwiftText.Lower(query), StringComparison.Ordinal)
                ? (1, []) : null;
        }

        // best[j] = best score with the current query char matched at candidate position j;
        // from[qi][j] = where the previous query char matched on that path.
        var best = new int?[c.Length];
        var from = new int[q.Length][];
        for (int i = 0; i < q.Length; i++)
        {
            from[i] = new int[c.Length];
            Array.Fill(from[i], -1);
        }
        for (int qi = 0; qi < q.Length; qi++)
        {
            var qc = q[qi];
            var next = new int?[c.Length];
            for (int j = 0; j < c.Length; j++)
            {
                if (lower[j] != qc) continue;
                int here = 1 + (IsWordStart(c, j) ? 8 : 0);
                if (qi == 0)
                {
                    next[j] = here;
                    continue;
                }
                int? top = null;
                for (int k = 0; k < j; k++)
                {
                    if (best[k] is not { } prev) continue;
                    int link = k == j - 1 ? 6 : -Math.Min(j - k - 1, 3);
                    if (prev + link > (top ?? int.MinValue))
                    {
                        top = prev + link;
                        from[qi][j] = k;
                    }
                }
                if (top is { } t) next[j] = t + here;
            }
            best = next;
        }
        // The last maximum, as Swift's max(by:) returns it.
        int end = -1, score = int.MinValue;
        for (int i = 0; i < best.Length; i++)
        {
            if (best[i] is { } s && (end < 0 || s >= score))
            {
                end = i;
                score = s;
            }
        }
        if (end < 0) return null;
        if (lower.Length >= q.Length && lower.Take(q.Length).SequenceEqual(q)) score += 50;
        if (lower.Length == q.Length) score += 20;
        var positions = new List<int> { end };
        for (int qi = q.Length - 1; qi > 0; qi--)
        {
            positions.Add(from[qi][positions[^1]]);
        }
        positions.Reverse();
        return (score, positions.ToArray());
    }

    private static bool IsWordStart(string[] c, int i)
    {
        if (i == 0) return true;
        var prev = c[i - 1];
        if (prev is " " or "-" or "_" or ".") return true;
        return SwiftText.IsLowercase(prev) && SwiftText.IsUppercase(c[i]);
    }
}

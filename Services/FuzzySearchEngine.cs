using AppSpot.Models;

namespace AppSpot.Services;

public static class FuzzySearchEngine
{
    public const int MinimumScoreThreshold = 380;

    public static List<AppEntry> Search(IReadOnlyList<AppEntry> apps, string? rawQuery, int maxResults = 12)
    {
        var visible = apps.Where(a => !a.IsHidden).ToList();
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            var top = visible
                .OrderByDescending(a => a.IsPinned)
                .ThenByDescending(a => a.LaunchCount)
                .ThenByDescending(a => a.LastLaunchedUtc ?? DateTime.MinValue)
                .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                .Take(maxResults)
                .ToList();

            foreach (var item in top)
            {
                item.Score = item.IsPinned ? 1000 : item.LaunchCount > 0 ? 500 + item.LaunchCount : 100;
                item.MatchBadge = item.IsPinned ? "置顶" : (item.LaunchCount > 0 ? "常用" : string.Empty);
            }
            return top;
        }

        var queryTrimmed = rawQuery.Trim();
        var tokens = queryTrimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var scored = new List<(AppEntry Entry, int Score, string Badge)>(visible.Count);

        foreach (var app in visible)
        {
            int bestScore;
            string badge;

            if (tokens.Length <= 1)
            {
                (bestScore, badge) = ScoreSingleQuery(app, queryTrimmed);
            }
            else
            {
                // First check combined compact query (e.g. "vs code" vs "vscode")
                (bestScore, badge) = ScoreSingleQuery(app, queryTrimmed);

                // Also evaluate multi-token AND scoring
                int sum = 0;
                int minTokenScore = int.MaxValue;
                bool allMatched = true;
                string tokenBadge = string.Empty;

                foreach (var token in tokens)
                {
                    var (ts, tb) = ScoreSingleQuery(app, token);
                    if (ts < MinimumScoreThreshold)
                    {
                        allMatched = false;
                        break;
                    }
                    sum += ts;
                    if (ts < minTokenScore)
                        minTokenScore = ts;
                    if (string.IsNullOrEmpty(tokenBadge))
                        tokenBadge = tb;
                }

                if (allMatched)
                {
                    int multiScore = Math.Min(960, (sum / tokens.Length) + 35);
                    if (multiScore > bestScore)
                    {
                        bestScore = multiScore;
                        badge = tokenBadge;
                    }
                }
            }

            if (bestScore < MinimumScoreThreshold)
                continue;

            // Tie-breaker boosts (capped so usage never overrides an exact match of another app)
            int pinBoost = app.IsPinned ? 25 : 0;
            int usageBoost = app.LaunchCount > 0 ? Math.Min(30, (int)(Math.Log2(app.LaunchCount + 1) * 8)) : 0;
            int recencyBoost = 0;
            if (app.LastLaunchedUtc.HasValue)
            {
                var days = (DateTime.UtcNow - app.LastLaunchedUtc.Value).TotalDays;
                if (days <= 1) recencyBoost = 12;
                else if (days <= 7) recencyBoost = 6;
            }

            int finalScore = bestScore + pinBoost + usageBoost + recencyBoost;
            if (app.IsPinned && string.IsNullOrEmpty(badge))
                badge = "置顶";

            scored.Add((app, finalScore, badge));
        }

        var ordered = scored
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Entry.IsPinned)
            .ThenByDescending(x => x.Entry.LaunchCount)
            .ThenBy(x => x.Entry.Name.Length)
            .Take(maxResults)
            .ToList();

        var results = new List<AppEntry>(ordered.Count);
        foreach (var (entry, score, badge) in ordered)
        {
            entry.Score = score;
            entry.MatchBadge = badge;
            results.Add(entry);
        }

        return results;
    }

    private static (int Score, string Badge) ScoreSingleQuery(AppEntry app, string rawQuery)
    {
        var qLower = rawQuery.ToLowerInvariant();
        var qCompact = PinyinHelper.NormalizeCompact(qLower);
        var qHasChinese = PinyinHelper.ContainsChinese(rawQuery);
        var qPinyinFull = qHasChinese ? PinyinHelper.GetPinyinFull(rawQuery) : qCompact;
        var qPinyinInit = qHasChinese ? PinyinHelper.GetPinyinInitials(rawQuery) : string.Empty;

        int bestScore = 0;
        string bestBadge = string.Empty;

        for (int i = 0; i < app.SearchTerms.Count; i++)
        {
            var term = app.SearchTerms[i];
            bool isPrimary = i == 0;
            int penalty = isPrimary ? 0 : 12;

            var (score, badge) = ScoreAgainstTerm(
                qLower, qCompact, qHasChinese, qPinyinFull, qPinyinInit, term);

            if (score > 0)
            {
                score = Math.Max(0, score - penalty);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestBadge = badge;
                }
            }
        }

        return (bestScore, bestBadge);
    }

    private static (int Score, string Badge) ScoreAgainstTerm(
        string qLower,
        string qCompact,
        bool qHasChinese,
        string qPinyinFull,
        string qPinyinInit,
        SearchTermKey term)
    {
        if (string.IsNullOrEmpty(qCompact))
            return (0, string.Empty);

        // 1. Direct text / compact exact match
        if (term.Text.Equals(qLower, StringComparison.Ordinal) ||
            term.Compact.Equals(qCompact, StringComparison.Ordinal))
        {
            return (1000, "精确");
        }

        // 2. Direct prefix match
        if (term.Text.StartsWith(qLower, StringComparison.Ordinal) ||
            term.Compact.StartsWith(qCompact, StringComparison.Ordinal))
        {
            return (920, "精确");
        }

        // 3. Pinyin full exact / prefix match
        if (!string.IsNullOrEmpty(term.PinyinFull))
        {
            if (term.PinyinFull.Equals(qCompact, StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(qPinyinFull) && term.PinyinFull.Equals(qPinyinFull, StringComparison.Ordinal)))
            {
                return (910, "拼音");
            }

            if (term.PinyinFull.StartsWith(qCompact, StringComparison.Ordinal) ||
                (!string.IsNullOrEmpty(qPinyinFull) && term.PinyinFull.StartsWith(qPinyinFull, StringComparison.Ordinal)))
            {
                return (865, "拼音");
            }
        }

        // 4. Pinyin initials / Word initials match (e.g. "wx", "bdwp", "vsc", "jy")
        if (!qHasChinese && qCompact.Length >= 2)
        {
            if (!string.IsNullOrEmpty(term.PinyinInitials))
            {
                if (term.PinyinInitials.Equals(qCompact, StringComparison.Ordinal))
                    return (860, "首字母");
                if (term.PinyinInitials.StartsWith(qCompact, StringComparison.Ordinal))
                    return (825, "首字母");
            }

            if (!string.IsNullOrEmpty(term.WordInitials))
            {
                if (term.WordInitials.Equals(qCompact, StringComparison.Ordinal))
                    return (855, "首字母");
                if (term.WordInitials.StartsWith(qCompact, StringComparison.Ordinal))
                    return (815, "首字母");
            }
        }

        // 5. Word boundary / substring match on text or compact
        int wordIdx = FindWordBoundaryIndex(term.Text, qLower);
        if (wordIdx >= 0)
            return (780 - Math.Min(40, wordIdx * 2), "匹配");

        int subIdx = term.Compact.IndexOf(qCompact, StringComparison.Ordinal);
        if (subIdx >= 0)
            return (720 - Math.Min(50, subIdx * 3), "匹配");

        // 6. Substring match on PinyinFull or Initials
        if (!string.IsNullOrEmpty(term.PinyinFull))
        {
            int pyIdx = term.PinyinFull.IndexOf(qCompact, StringComparison.Ordinal);
            if (pyIdx >= 0 && qCompact.Length >= 2)
                return (685 - Math.Min(45, pyIdx * 2), "拼音");

            if (!string.IsNullOrEmpty(qPinyinFull) && qPinyinFull.Length >= 3)
            {
                int pyHomIdx = term.PinyinFull.IndexOf(qPinyinFull, StringComparison.Ordinal);
                if (pyHomIdx >= 0)
                    return (680 - Math.Min(45, pyHomIdx * 2), "拼音");
            }
        }

        if (!qHasChinese && qCompact.Length >= 2 && !string.IsNullOrEmpty(term.PinyinInitials))
        {
            int initIdx = term.PinyinInitials.IndexOf(qCompact, StringComparison.Ordinal);
            if (initIdx >= 0)
                return (650 - Math.Min(30, initIdx * 3), "首字母");
        }

        // 7. Ordered subsequence match (handles missing letters like "chrme" -> "chrome", "wcht" -> "wechat")
        if (qCompact.Length >= 2)
        {
            int subseq = ScoreSubsequence(qCompact, term.Compact);
            if (subseq > 0)
                return (subseq, "模糊");

            if (!string.IsNullOrEmpty(term.PinyinFull) && !term.PinyinFull.Equals(term.Compact, StringComparison.Ordinal))
            {
                int pySubseq = ScoreSubsequence(qCompact, term.PinyinFull);
                if (pySubseq > 0)
                    return (pySubseq - 15, "模糊");
            }
        }

        // 8. Typo-tolerant Damerau-Levenshtein match (transpositions like "chorme", substitutions like "wecaht", homophones like "微兴")
        int bestTypo = 0;
        if (qCompact.Length >= 3)
        {
            bestTypo = Math.Max(bestTypo, ScoreDamerauFuzzy(qCompact, term.Compact));

            if (!string.IsNullOrEmpty(term.PinyinFull))
                bestTypo = Math.Max(bestTypo, ScoreDamerauFuzzy(qCompact, term.PinyinFull));
        }

        if (qHasChinese && qPinyinFull.Length >= 3 && !string.IsNullOrEmpty(term.PinyinFull))
        {
            int pyTypo = ScoreDamerauFuzzy(qPinyinFull, term.PinyinFull);
            if (pyTypo > bestTypo)
                bestTypo = pyTypo;
        }

        if (bestTypo > 0)
            return (bestTypo, "容错");

        return (0, string.Empty);
    }

    private static int FindWordBoundaryIndex(string text, string query)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(query))
            return -1;

        int idx = 0;
        while (idx <= text.Length - query.Length)
        {
            int found = text.IndexOf(query, idx, StringComparison.Ordinal);
            if (found < 0)
                return -1;

            if (found == 0 || !char.IsLetterOrDigit(text[found - 1]))
                return found;

            idx = found + 1;
        }
        return -1;
    }

    private static int ScoreSubsequence(string query, string target)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(target) || query.Length > target.Length)
            return 0;

        // Require first character match or high density for short queries to prevent noise
        int qi = 0;
        int firstMatch = -1;
        int prevMatch = -1;
        int maxGap = 0;
        int consecutive = 0;

        for (int ti = 0; ti < target.Length && qi < query.Length; ti++)
        {
            if (target[ti] == query[qi])
            {
                if (firstMatch < 0) firstMatch = ti;
                if (prevMatch >= 0)
                {
                    int gap = ti - prevMatch - 1;
                    if (gap > maxGap) maxGap = gap;
                    if (gap == 0) consecutive++;
                }
                prevMatch = ti;
                qi++;
            }
        }

        if (qi < query.Length)
            return 0;

        int span = prevMatch - firstMatch + 1;
        double density = (double)query.Length / span;

        // Guard against wildly scattered matches across long strings
        if (query.Length == 2 && maxGap > 2)
            return 0;
        if (query.Length <= 4 && density < 0.45)
            return 0;
        if (density < 0.35)
            return 0;

        int score = 480 + (int)(density * 110) + Math.Min(40, consecutive * 12) - Math.Min(30, firstMatch * 3);
        return Math.Clamp(score, 400, 625);
    }

    private static int ScoreDamerauFuzzy(string query, string target)
    {
        if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(target))
            return 0;

        int qLen = query.Length;
        int maxEdits = qLen switch
        {
            <= 2 => 0,
            <= 4 => 1,
            <= 8 => 2,
            _ => Math.Min(3, (int)Math.Floor(qLen * 0.30))
        };

        if (maxEdits == 0)
            return 0;

        int bestDist = int.MaxValue;

        // Compare against full target if lengths are compatible
        if (Math.Abs(target.Length - qLen) <= maxEdits)
            bestDist = DamerauLevenshtein(query, target);

        // Also compare against prefix / sliding windows of target (e.g. "chorme" against "chrome123" or "googlechrome")
        if (target.Length > qLen)
        {
            int minWin = Math.Max(1, qLen - maxEdits);
            int maxWin = Math.Min(target.Length, qLen + maxEdits);

            // Fast check: prefix of length qLen
            int prefixDist = DamerauLevenshtein(query, target[..qLen]);
            if (prefixDist < bestDist)
                bestDist = prefixDist;

            // Window scan up to reasonable length
            if (target.Length <= 40)
            {
                for (int start = 0; start < target.Length; start++)
                {
                    for (int winLen = minWin; winLen <= maxWin && start + winLen <= target.Length; winLen++)
                    {
                        var slice = target.Substring(start, winLen);
                        int dist = DamerauLevenshtein(query, slice);
                        if (dist < bestDist)
                            bestDist = dist;
                        if (bestDist == 1 && start == 0)
                            break;
                    }
                }
            }
        }

        if (bestDist > maxEdits)
            return 0;

        double similarity = 1.0 - ((double)bestDist / Math.Max(qLen, 1));
        int score = 430 + (int)(similarity * 145) - (bestDist * 18);
        return Math.Clamp(score, 400, 585);
    }

    public static int DamerauLevenshtein(string a, string b)
    {
        int n = a.Length;
        int m = b.Length;
        if (n == 0) return m;
        if (m == 0) return n;

        var d = new int[n + 1, m + 1];
        for (int i = 0; i <= n; i++) d[i, 0] = i;
        for (int j = 0; j <= m; j++) d[0, j] = j;

        for (int i = 1; i <= n; i++)
        {
            for (int j = 1; j <= m; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int del = d[i - 1, j] + 1;
                int ins = d[i, j - 1] + 1;
                int sub = d[i - 1, j - 1] + cost;
                int min = Math.Min(del, Math.Min(ins, sub));

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    min = Math.Min(min, d[i - 2, j - 2] + cost);

                d[i, j] = min;
            }
        }

        return d[n, m];
    }
}

using System.Globalization;
using System.Text;

namespace CoffeePeek.Shops.Persistance.Discovery;

/// <summary>
/// Matches a query typed in one alphabet with a name written in the other: «Варка» finds "Varka", "zerno" finds «Зерно».
/// Both sides are reduced to a rough sound key, so the spelling has to be close, not equal.
/// Words of the same alphabet are left to the exact and trigram searches.
/// </summary>
internal static class CrossScriptNameMatcher
{
    private const int MinimumLetters = 3;

    // Applied in this order to the Latin letters of both alphabets, so «соул» and "Soul" meet in one key.
    private static readonly (string Spelling, string Sound)[] Sounds =
    [
        ("sch", "6"), ("sh", "6"), ("ch", "4"), ("dzh", "j"), ("zh", "j"), ("kh", "h"), ("ph", "f"), ("th", "t"), ("ts", "s"),
        ("ce", "se"), ("ci", "si"), ("cy", "si"), ("c", "k"), ("qu", "kv"), ("q", "k"), ("x", "ks"), ("oo", "u"), ("ou", "au"),
        ("w", "v"), ("y", "i"), ("z", "s")
    ];

    private static readonly Dictionary<char, string> CyrillicLetters = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['ґ'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e", ['ж'] = "zh",
        ['з'] = "z", ['и'] = "i", ['і'] = "i", ['й'] = "i", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o",
        ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ў'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sh", ['ы'] = "i", ['э'] = "e", ['ю'] = "iu", ['я'] = "ia", ['ъ'] = "", ['ь'] = ""
    };

    /// <summary>Whether the query has enough letters to be compared at all.</summary>
    public static bool CanMatch(string query) => query.Count(char.IsLetter) >= MinimumLetters;

    /// <summary>Whether every word of the query starts a word of the name and at least one of them crosses the alphabets.</summary>
    public static bool Matches(string query, string name)
    {
        if (!CanMatch(query)) return false;
        var queryWords = Words(query);
        var nameWords = Words(name);
        var crossed = false;
        foreach (var word in queryWords)
        {
            if (nameWords.Any(n => n.Cyrillic == word.Cyrillic && n.Text.StartsWith(word.Text, StringComparison.Ordinal))) continue;
            if (!nameWords.Any(n => n.Cyrillic != word.Cyrillic && SoundsLike(word.Sound, n.Sound))) return false;
            crossed = true;
        }
        return crossed;
    }

    private static bool SoundsLike(string query, string name)
    {
        if (query.Length < MinimumLetters) return query == name;
        var tolerance = query.Length switch { < 5 => 0, < 9 => 1, _ => 2 };
        return PrefixDistance(query, name) <= tolerance;
    }

    /// <summary>The fewest edits that turn the query into any beginning of the name.</summary>
    private static int PrefixDistance(string query, string name)
    {
        var row = Enumerable.Range(0, name.Length + 1).ToArray();
        for (var i = 1; i <= query.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= name.Length; j++)
            {
                var substitution = diagonal + (query[i - 1] == name[j - 1] ? 0 : 1);
                diagonal = row[j];
                row[j] = Math.Min(substitution, Math.Min(row[j], row[j - 1]) + 1);
            }
        }
        return row.Min();
    }

    private static Word[] Words(string text)
    {
        // Composed letters such as й keep their own sound; accents of Latin letters are dropped.
        var letters = new StringBuilder();
        foreach (var c in text.ToLowerInvariant().Normalize(NormalizationForm.FormC))
        {
            if (CyrillicLetters.ContainsKey(c)) { letters.Append(c); continue; }
            // Half of an emoji cannot be normalized on its own.
            if (char.IsSurrogate(c)) { letters.Append(' '); continue; }
            foreach (var part in c.ToString().Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)
                    letters.Append(char.IsLetterOrDigit(part) ? part : ' ');
        }
        return letters.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new Word(w, w.Any(CyrillicLetters.ContainsKey), Sound(w))).ToArray();
    }

    private static string Sound(string word)
    {
        var latin = string.Concat(word.Select(c => CyrillicLetters.GetValueOrDefault(c) ?? c.ToString()));
        foreach (var (spelling, sound) in Sounds) latin = latin.Replace(spelling, sound);
        // Doubled letters are one sound: "coffee", «лавацца».
        return string.Concat(latin.Where((c, i) => i == 0 || latin[i - 1] != c));
    }

    private sealed record Word(string Text, bool Cyrillic, string Sound);
}

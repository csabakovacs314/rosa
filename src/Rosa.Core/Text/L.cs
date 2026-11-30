using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rosa.Core.Text;

/// <summary>
/// 0.16.0: the languages of ROSA. English is the source: every text in the code and the views is written in English
/// and is its own key. A translation (Spanish, Text/spanish.json) maps an English text to its translation;
/// texts made at run time ("Plant {0} named {1}.") are keys with numbered places, matched against the finished
/// text, so the code that builds a message does not change. Two languages: the interface (<see cref="T"/>) and
/// what ROSA writes for others to read (<see cref="X"/>: figures, captions, the methods paragraph, Excel, PDFs).
/// Darwin Core stays English, as the standard asks. English needs no table, so an English interface is never touched.
/// </summary>
public static class L
{
    public const string English = "en";
    public const string Spanish = "es";

    /// <summary>The languages offered, with their own names.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Languages = new[]
    {
        (English, "English"),
        (Spanish, "Español"),
    };

    private static Table? _ui;
    private static Table? _export;

    /// <summary>The language of the interface ("en" or "es").</summary>
    public static string Ui { get; private set; } = English;

    /// <summary>The language of figures, captions, tables and reports.</summary>
    public static string Export { get; private set; } = English;

    /// <summary>Dates in the interface ("sáb 21 nov 2026" in Spanish).</summary>
    public static CultureInfo UiCulture { get; private set; } = CultureInfo.InvariantCulture;

    /// <summary>Dates in figures, captions, tables and reports.</summary>
    public static CultureInfo ExportCulture { get; private set; } = CultureInfo.InvariantCulture;

    public static bool IsEnglishUi => _ui == null;

    /// <summary>"en" or "es" from a stored or chosen value ("es-419", "spanish", "Español" all give "es").</summary>
    public static string Normalize(string? code)
    {
        var c = (code ?? "").Trim().ToLowerInvariant();
        return c.StartsWith("es", StringComparison.Ordinal) || c.StartsWith("sp", StringComparison.Ordinal) ? Spanish : English;
    }

    public static void SetUi(string? code)
    {
        Ui = Normalize(code);
        _ui = Ui == English ? null : Table.For(Ui);
        UiCulture = CultureOf(Ui);
    }

    public static void SetExport(string? code)
    {
        Export = Normalize(code);
        _export = Export == English ? null : Table.For(Export);
        ExportCulture = CultureOf(Export);
    }

    private static CultureInfo CultureOf(string code)
    {
        if (code == English)
        {
            return CultureInfo.InvariantCulture;
        }

        try
        {
            // Latin American Spanish; numbers keep the dot (coordinates are written with a dot everywhere in ROSA)
            var c = (CultureInfo)CultureInfo.GetCultureInfo("es-419").Clone();
            c.NumberFormat = CultureInfo.InvariantCulture.NumberFormat;
            return c;
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    /// <summary>A text for the interface, in the interface language.</summary>
    public static string T(string? english) => english == null ? "" : _ui == null ? english : _ui.Translate(english);

    /// <summary>A text for a figure, caption, table or report, in the export language.</summary>
    public static string X(string? english) => english == null ? "" : _export == null ? english : _export.Translate(english);

    /// <summary>The text a key gives in a language, for tests and the language check.</summary>
    public static string In(string code, string english) => Normalize(code) == English ? english : Table.For(Normalize(code)).Translate(english);

    /// <summary>
    /// The English text of a shown one (a column header, a choice in a list) for code that keeps settings by name.
    /// An English interface gives the text back as it is.
    /// </summary>
    public static string Key(string? shown)
    {
        if (shown == null || _ui == null)
        {
            return shown ?? "";
        }

        return _ui.Reverse.TryGetValue(shown, out var k) ? k : shown;
    }

    /// <summary>The keys of a language's table, for tests.</summary>
    public static IReadOnlyDictionary<string, string> Entries(string code) => Table.For(Normalize(code)).Raw;

    /// <summary>Texts asked for in the interface that had no translation (the language check in the tests).</summary>
    public static IReadOnlyCollection<string> Missing => _ui?.Missed.Keys.ToList() ?? new List<string>();

    public static void ClearMissing() => _ui?.Missed.Clear();

    /// <summary>One language's table: exact texts and texts with places.</summary>
    private sealed class Table
    {
        private static readonly ConcurrentDictionary<string, Table> Loaded = new();
        private static readonly Regex Place = new(@"\{(\d+)\}", RegexOptions.Compiled);
        // "cf. Rosa canina", "e.g. Impatiens", "et al. 2022" are not the end of a sentence
        private const string Abbreviations = @"(?:cf|sp|spp|ssp|subsp|var|al|e\.g|i\.e|approx|ca|No|p\. ej)";
        private const string NotAnEnd = @"(?<!\b" + Abbreviations + ")";
        private static readonly Regex Sentences = new(@"(?<=[.!?])(?<!\b" + Abbreviations + @"\.)\s+(?=\S)", RegexOptions.Compiled);
        private static readonly Regex Boundary = new(NotAnEnd + @"[.!?]\s+\p{Lu}|\n| · ", RegexOptions.Compiled);

        private readonly Dictionary<string, string> _exact = new(StringComparer.Ordinal);
        private readonly List<Pattern> _patterns = new();

        /// <summary>Keys with one or two fixed letters ("{0} of {1}"): used only when every place is a number.</summary>
        private readonly List<Pattern> _weak = new();
        private static readonly Regex Numeric = new(@"^[\d\s.,:%×/+\-]+$", RegexOptions.Compiled);
        private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.Ordinal);

        public Dictionary<string, string> Raw { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Reverse { get; } = new(StringComparer.Ordinal);
        public ConcurrentDictionary<string, byte> Missed { get; } = new(StringComparer.Ordinal);

        private sealed record Pattern(Regex Match, string Longest, string Target, int Literal, int Fixed);

        public static Table For(string code) => Loaded.GetOrAdd(code, c => new Table(c));

        private Table(string code)
        {
            var name = code == Spanish ? "spanish" : code;
            using var s = typeof(L).Assembly.GetManifestResourceStream($"Rosa.Core.Text.{name}.json");
            if (s == null)
            {
                return;
            }

            var doc = JsonSerializer.Deserialize<Dictionary<string, string>>(s) ?? new();
            foreach (var (k, v) in doc)
            {
                if (k.StartsWith("//", StringComparison.Ordinal) || string.IsNullOrEmpty(v))
                {
                    continue;
                }

                Raw[k] = v;
                Reverse.TryAdd(v, k);
                if (!Place.IsMatch(k))
                {
                    _exact[k] = v;
                    var t = k.Trim();
                    if (t != k)
                    {
                        _exact.TryAdd(t, v.Trim());
                    }

                    continue;
                }

                AddPattern(k, v);
                if (k.Trim() != k)
                {
                    // a piece of a longer text ("  Positions rounded to {0} km.") is also found as a sentence of its own
                    AddPattern(k.Trim(), v.Trim());
                }
            }

            // the most specific first: more fixed letters win ("Add 1 plant to the study" over "Add {0} plants...")
            _patterns.Sort((a, b) => b.Literal != a.Literal ? b.Literal.CompareTo(a.Literal) : b.Fixed.CompareTo(a.Fixed));
        }

        private void AddPattern(string k, string v)
        {
            // a text with places: the places match anything; at least a few letters must stay fixed,
            // so "{0} {1}" never matches every text
            var parts = Place.Split(k);
            var literal = 0;
            var longest = "";
            var rx = new StringBuilder("^");
            for (var i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 0)
                {
                    literal += parts[i].Count(char.IsLetter);
                    if (parts[i].Length > longest.Length)
                    {
                        longest = parts[i];
                    }

                    rx.Append(Regex.Escape(parts[i]));
                }
                else
                {
                    rx.Append("(?<p").Append(parts[i]).Append(">.*?)");
                }
            }

            rx.Append('$');
            if (literal < 3)
            {
                if (literal > 0)
                {
                    try
                    {
                        _weak.Add(new Pattern(new Regex(rx.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant), longest, v, literal,
                            parts.Where((_, i) => i % 2 == 0).Sum(x => x.Length)));
                    }
                    catch (ArgumentException)
                    {
                    }
                }

                return;
            }

            // a place used twice in the key ("{0} of {0}") cannot be a second group of the same name: skip those keys
            try
            {
                _patterns.Add(new Pattern(new Regex(rx.ToString(), RegexOptions.Singleline | RegexOptions.CultureInvariant), longest, v, literal,
                    parts.Where((_, i) => i % 2 == 0).Sum(x => x.Length)));
            }
            catch (ArgumentException)
            {
            }
        }

        public string Translate(string text)
        {
            if (text.Length == 0 || !text.Any(char.IsLetter))
            {
                return text;
            }

            if (_cache.TryGetValue(text, out var hit))
            {
                return hit;
            }

            if (Reverse.ContainsKey(text))
            {
                // already in this language (a translated text passed through again)
                return text;
            }

            var result = Whole(text, 0) ?? Pieces(text) ?? text;
            if (ReferenceEquals(result, text) || result == text)
            {
                Missed.TryAdd(text, 0);
            }

            if (_cache.Count < 20000)
            {
                _cache[text] = result;
            }

            return result;
        }

        /// <summary>The whole text: exact, or the best key with places, whose places are translated too.</summary>
        private string? Whole(string text, int depth)
        {
            if (Exact(text) is { } exact)
            {
                return exact;
            }

            // "Records of 3 species." where the key has no full stop of its own
            var dot = text.Length > 1 && text[^1] is '.' or ':' && text[^2] != '.' ? text[^1].ToString() : null;
            if (dot != null && Exact(text[..^1]) is { } exactDot)
            {
                return exactDot + dot;
            }

            if (depth > 2)
            {
                return null;
            }

            var best = Best(text);
            var bestDot = dot != null ? Best(text[..^1]) : null;
            if (bestDot != null && (best == null || bestDot.Value.P.Fixed > best.Value.P.Fixed))
            {
                return Fill(bestDot.Value.P, bestDot.Value.M, depth) + dot;
            }

            if (best is { } b)
            {
                return Fill(b.P, b.M, depth);
            }

            // "4 of 21": a short key, only for numbers
            foreach (var w in _weak)
            {
                if (w.Longest.Length > 0 && !text.Contains(w.Longest, StringComparison.Ordinal))
                {
                    continue;
                }

                var m = w.Match.Match(text);
                if (m.Success && m.Groups.Cast<Group>().Skip(1).All(g => Numeric.IsMatch(g.Value)))
                {
                    return Fill(w, m, depth);
                }
            }

            return null;
        }

        private string? Exact(string text)
        {
            if (_exact.TryGetValue(text, out var exact))
            {
                return exact;
            }

            var trimmed = text.Trim();
            if (trimmed.Length != text.Length && trimmed.Length > 0 && _exact.TryGetValue(trimmed, out exact))
            {
                return text[..(text.Length - text.TrimStart().Length)] + exact + text[text.TrimEnd().Length..];
            }

            return null;
        }

        /// <summary>The key with places that fits best: the most fixed letters, then the most fixed characters.</summary>
        private (Pattern P, Match M)? Best(string text)
        {
            (Pattern P, Match M)? best = null;
            foreach (var p in _patterns)
            {
                if (best is { } b && (p.Literal < b.P.Literal || p.Literal == b.P.Literal && p.Fixed <= b.P.Fixed))
                {
                    // sorted: nothing later can be better
                    if (p.Literal < b.P.Literal)
                    {
                        break;
                    }

                    continue;
                }

                if (p.Longest.Length > 0 && !text.Contains(p.Longest, StringComparison.Ordinal))
                {
                    continue;
                }

                var m = p.Match.Match(text);
                if (!m.Success)
                {
                    continue;
                }

                // a place holds a name, a number or a short phrase; when it would swallow whole sentences, the text
                // is several texts put together, and the pieces are translated one by one instead
                if (m.Groups.Cast<Group>().Skip(1).Any(g => Boundary.IsMatch(g.Value)))
                {
                    continue;
                }

                best = (p, m);
            }

            return best;
        }

        private string Fill(Pattern p, Match m, int depth) =>
            Place.Replace(p.Target, x =>
            {
                var g = m.Groups["p" + x.Groups[1].Value];
                if (!g.Success)
                {
                    return x.Value;
                }

                // what fills a place may be a text of its own ("cf. ", "not sure"); numbers and names stay
                return Whole(g.Value, depth + 1) ?? g.Value;
            });

        /// <summary>
        /// A text put together from pieces: lines, sentences, "a · b" labels, "Add more (Add photos)" and, for labels
        /// that are not sentences, "file.jpg, No edit signs, No location". Each piece on its own.
        /// </summary>
        private string? Pieces(string text) => Split(text, 0);

        /// <summary>Sentences: the longest run of sentences that is one known text wins ("No data." then "No AI marker in the file. That proves nothing either way.").</summary>
        private string? Runs(string[] sentences)
        {
            var output = new List<string>();
            var any = false;
            var i = 0;
            while (i < sentences.Length)
            {
                string? hit = null;
                var j = sentences.Length - 1;
                for (; j >= i; j--)
                {
                    hit = Whole(string.Join(' ', sentences[i..(j + 1)]), 0);
                    if (hit != null)
                    {
                        break;
                    }
                }

                if (hit != null)
                {
                    output.Add(hit);
                    any = true;
                    i = j + 1;
                }
                else
                {
                    output.Add(Split(sentences[i], 3) ?? sentences[i]);
                    any |= output[^1] != sentences[i];
                    i++;
                }
            }

            return any ? string.Join(' ', output) : null;
        }

        private static readonly Regex Parenthesis = new(@"^(.+?) \(([^()]+)\)([.:]?)$", RegexOptions.Compiled | RegexOptions.Singleline);

        private string? Split(string text, int level)
        {
            for (var l = level; l < 6; l++)
            {
                string[] parts;
                string glue;
                switch (l)
                {
                    case 0:
                        parts = text.Split('\n');
                        glue = "\n";
                        break;
                    case 1:
                    {
                        // "Editing software: Passed. Software named in the file: 18.1." : a short name, then the rest
                        var colon = text.IndexOf(": ", StringComparison.Ordinal);
                        if (colon <= 0 || colon > 60 || text[..colon].Contains('.'))
                        {
                            continue;
                        }

                        var head = Whole(text[..colon], 0);
                        var rest = Whole(text[(colon + 2)..], 0) ?? Split(text[(colon + 2)..], 2);
                        if (head == null && rest == null)
                        {
                            continue;
                        }

                        return (head ?? text[..colon]) + ": " + (rest ?? text[(colon + 2)..]);
                    }

                    case 2:
                        if (Sentences.Split(text) is { Length: > 1 } sentences && Runs(sentences) is { } joined)
                        {
                            return joined;
                        }

                        continue;
                    case 3:
                        parts = text.Split(" · ");
                        glue = " · ";
                        break;
                    case 4:
                        if (Parenthesis.Match(text) is not { Success: true } pm)
                        {
                            continue;
                        }

                        var a = Whole(pm.Groups[1].Value, 0) ?? Split(pm.Groups[1].Value, 5);
                        var b = Whole(pm.Groups[2].Value, 0) ?? Split(pm.Groups[2].Value, 5);
                        if (a == null && b == null)
                        {
                            continue;
                        }

                        return $"{a ?? pm.Groups[1].Value} ({b ?? pm.Groups[2].Value}){pm.Groups[3].Value}";
                    default:
                        if (text.EndsWith('.') || !text.Contains(", "))
                        {
                            continue;
                        }

                        parts = text.Split(", ");
                        glue = ", ";
                        break;
                }

                if (parts.Length < 2)
                {
                    continue;
                }

                var any = false;
                for (var i = 0; i < parts.Length; i++)
                {
                    var piece = parts[i].TrimEnd('\r');
                    var t = piece.Length == 0 ? null : Whole(piece, 0) ?? Split(piece, l + 1);
                    if (t != null)
                    {
                        parts[i] = t;
                        any = true;
                    }
                }

                if (any)
                {
                    return string.Join(glue, parts);
                }
            }

            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    // Pure rules: no Unity or save state, so matching and migration can be verified offline.
    internal sealed class Rule
    {
        internal bool Input, Output, AllText, Or, ExcludeAllText;
        internal int Priority;
        internal List<string> Types = new List<string>(), Keywords = new List<string>();
        internal List<string> ExcludedTypes = new List<string>(), ExcludedKeywords = new List<string>();

        internal bool Matches(IEnumerable<string> types, string name, string text)
        {
            if (Condition(ExcludedTypes, ExcludedKeywords, types, ExcludeAllText ? text : name, Or, false)) return false;
            return Condition(Types, Keywords, types, AllText ? text : name, Or, true);
        }

        internal static bool Condition(List<string> wanted, List<string> words, IEnumerable<string> have, string text, bool or, bool empty)
        {
            bool t = wanted.Count > 0, k = words.Count > 0;
            if (!t && !k) return empty;
            bool mt = t && have != null && wanted.Any(x => have.Contains(x));
            bool mk = k && words.Any(x => !string.IsNullOrEmpty(x) && (text ?? "").IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
            if (!t) return mk;
            if (!k) return mt;
            return or ? mt || mk : mt && mk;
        }

        internal string Serialize()
        {
            return string.Join("~", new[] { "v2", (Input ? "in" : "") + (Output ? ",out" : ""), AllText ? "1" : "0",
                Or ? "1" : "0", Priority.ToString(System.Globalization.CultureInfo.InvariantCulture), Encode(Types), Encode(Keywords),
                ExcludeAllText ? "1" : "0", Encode(ExcludedTypes), Encode(ExcludedKeywords) });
        }

        internal static Rule Parse(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string[] p = raw.Split('~');
            if (p.Length < 5) return null;
            Rule r = new Rule();
            bool modern = p[0] == "v2";
            if (modern && p.Length != 10) return null;
            string[] flags = p[modern ? 1 : 0].Split(',');
            r.Input = flags.Contains("in"); r.Output = flags.Contains("out");
            r.AllText = p[modern ? 2 : 1] == "1";
            int.TryParse(p[4], out r.Priority);
            try
            {
                r.Types = modern ? Decode(p[5]) : LegacySplit(p[2]);
                r.Keywords = modern ? Decode(p[6]) : LegacySplit(p[3]);
                if (modern)
                {
                    r.Or = p[3] == "1"; r.ExcludeAllText = p[7] == "1";
                    r.ExcludedTypes = Decode(p[8]); r.ExcludedKeywords = Decode(p[9]);
                }
            }
            catch (FormatException) { return null; }
            return r;
        }

        internal static Rule FromLegacy(string positive, string negative, string mode)
        {
            Rule r = Parse(positive) ?? new Rule();
            Rule x = Parse(negative);
            if (x != null)
            {
                // The deployed tri-state editor activates legacy exclusions with conditions.
                r.ExcludedTypes = x.Types; r.ExcludedKeywords = x.Keywords; r.ExcludeAllText = x.AllText;
                r.Types.RemoveAll(t => r.ExcludedTypes.Contains(t));
            }
            r.Or = string.Equals(mode, "or", StringComparison.OrdinalIgnoreCase);
            return r;
        }

        internal static List<string> Split(string raw)
        {
            return (raw ?? "").Split(new[] { ',', '，', ';', '；', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        private static List<string> LegacySplit(string raw)
        {
            return raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim())
                .Where(x => x.Length > 0).Distinct().ToList();
        }
        private static string Encode(List<string> list)
        {
            return string.Join(",", list.Select(x => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(x))).ToArray());
        }
        private static List<string> Decode(string raw)
        {
            return raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(x))).Distinct().ToList();
        }
    }

    internal sealed class StockCandidate
    {
        internal string Id;
        internal int Available, Existing, Cap;
        internal double BaseScore;
        internal object Source;
        internal double Next { get { return BaseScore * Math.Pow(0.5, Existing); } }
        internal bool Eligible { get { return Available > 0 && BaseScore > 0 && (Cap == 0 || Existing < Cap); } }
    }

    internal static class StockRules
    {
        internal static double Floor(List<StockCandidate> candidates, double minimum, double relative, out double top)
        {
            var live = candidates.Where(c => c.Eligible).ToList();
            top = live.Count == 0 ? 0 : live.Max(c => c.Next);
            return Math.Max(minimum, top * Math.Max(0, Math.Min(100, relative)) / 100.0);
        }
        internal static StockCandidate Select(List<StockCandidate> candidates, double floor)
        {
            return candidates.Where(c => c.Eligible && c.Next >= floor && c.Next > 0)
                .OrderByDescending(c => c.Next).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault();
        }
    }
}

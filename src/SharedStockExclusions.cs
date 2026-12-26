using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class SharedStockExclusions
    {
        internal const string ConfigKey = "counter_excluded_items";
        internal const string WineBottleId = "wine_bottle";
        private const string FinishedWineKey = "local.smart_stash:wine_bottle:finished";
        internal const string HypertechGroupKey = "local.smart_stash:hypertech";
        private const string YeastBioreactorId = "wine_yeast_infinite";
        private const string SuperYeastId = "wine_superyeast";
        private const string CurrentFormat = "v4|";
        private const string HypertechFormat = "v3|";
        private const string PerfumeFormat = "v2|";
        private const string InitialFormat = "v1|";
        private static readonly Dictionary<string, string> DefaultLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [WineBottleId] = "counter_default_wine_bottle",
            ["turbo_booster_adv"] = "counter_default_turbo_booster_adv"
        };
        private static readonly Dictionary<string, string> PerfumeLabels = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["neuroactive_perfume"] = "counter_default_neuroactive_perfume",
            ["pheromone_perfume"] = "counter_default_pheromone_perfume",
            ["self_refilling_neuroactive_perfume"] = "counter_default_self_refilling_perfume"
        };
        // The native Hypertech Smuggler also sells these items without "hypertech" in their IDs.
        private static readonly HashSet<string> HypertechSupplierItems = new HashSet<string>(StringComparer.Ordinal)
        {
            "energy_credit_hyp", "mind_reprogrammer", "system_uncapped_neural_core"
        };
        private static ConfigEntry<string> setting;

        internal static void Register(ModConfig config)
        {
            setting = config.Define(ConfigKey, "", "Smart Stash", null, null, null, false);
        }

        internal static Dictionary<string, string> Read()
        {
            return ReadConfigured(setting?.Value);
        }

        internal static Dictionary<string, string> ReadConfigured(string value)
        {
            if (value != null && value.StartsWith(CurrentFormat, StringComparison.Ordinal))
                return Decode(value.Substring(CurrentFormat.Length));

            bool hadHypertechDefaults = value != null && value.StartsWith(HypertechFormat, StringComparison.Ordinal);
            bool hadPerfumeDefaults = value != null && value.StartsWith(PerfumeFormat, StringComparison.Ordinal);
            bool hadInitialDefaults = value != null && value.StartsWith(InitialFormat, StringComparison.Ordinal);
            var entries = Decode(hadHypertechDefaults || hadPerfumeDefaults || hadInitialDefaults ? value.Substring(InitialFormat.Length) : value);

            // Defaults have an empty label; a picked item has its display name saved.
            if (entries.TryGetValue(SuperYeastId, out var label) && label.Length == 0)
                entries.Remove(SuperYeastId);

            IEnumerable<string> defaults = new[] { YeastBioreactorId };
            if (!hadHypertechDefaults) defaults = defaults.Append(HypertechGroupKey);
            if (!hadHypertechDefaults && !hadPerfumeDefaults) defaults = defaults.Concat(PerfumeLabels.Keys);
            if (!hadHypertechDefaults && !hadPerfumeDefaults && !hadInitialDefaults) defaults = defaults.Concat(DefaultLabels.Keys);
            foreach (string id in defaults)
                if (!entries.ContainsKey(id)) entries.Add(id, "");
            return entries;
        }

        internal static string DisplayName(string id, string name)
        {
            if (id == WineBottleId) return Loc.Get("counter_default_wine_bottle");
            if (id == FinishedWineKey) return Loc.Get("counter_finished_wine");
            if (id == HypertechGroupKey) return Loc.Get("counter_exclude_hypertech");
            if (!string.IsNullOrEmpty(name)) return name;
            return DefaultLabels.TryGetValue(id, out var key) ? Loc.Get(key) : TradeSupplyName(id) ?? id;
        }

        internal static IEnumerable<string> TradeSupplies
        {
            get { return PerfumeLabels.Keys.Prepend(YeastBioreactorId); }
        }

        internal static string TradeSupplyName(string id)
        {
            if (id == YeastBioreactorId) return Loc.Get("counter_default_yeast_bioreactor");
            return PerfumeLabels.TryGetValue(id, out var key) ? Loc.Get(key) : null;
        }

        internal static bool IsFinishedBottle(GameItem item)
        {
            return item.identifier == WineBottleId && WineHelper.IsFinishedWine(item);
        }

        internal static bool Excludes(ISet<string> excluded, FilterFacts facts, bool finishedWine)
        {
            return excluded != null && (excluded.Contains(ExclusionKey(facts.Id, finishedWine)) ||
                (excluded.Contains(HypertechGroupKey) && IsHypertech(facts.Id, facts.Types.Contains)));
        }

        internal static bool IsHypertech(string id, Func<string, bool> hasTag)
        {
            return id.StartsWith("hypertech_", StringComparison.Ordinal) ||
                id.EndsWith("_hypertech", StringComparison.Ordinal) ||
                HypertechSupplierItems.Contains(id) ||
                hasTag("HYPERTECH_BATTERY_TAG") || hasTag("TURBO_BOOST_HYPERTECH") ||
                hasTag("HYPERTECH_CHARGE_RATE_TAG");
        }

        internal static string ExclusionKey(GameItem item)
        {
            return ExclusionKey(item.identifier, IsFinishedBottle(item));
        }

        private static string ExclusionKey(string id, bool finishedWine)
        {
            return id == WineBottleId && finishedWine ? FinishedWineKey : id;
        }

        internal static string SerializeConfigured(IDictionary<string, string> entries)
        {
            return CurrentFormat + Encode(entries);
        }

        internal static void Add(GameItem item)
        {
            var entries = Read();
            string key = ExclusionKey(item);
            string name = item.identifier == WineBottleId ? "" : item.GetDisplayName(false) ?? item.identifier;
            if (entries.TryGetValue(key, out var saved) && saved == name) return;
            entries[key] = name;
            setting.Set(SerializeConfigured(entries));
        }

        internal static void AddHypertechGroup()
        {
            var entries = Read();
            if (entries.ContainsKey(HypertechGroupKey)) return;
            entries.Add(HypertechGroupKey, "");
            setting.Set(SerializeConfigured(entries));
        }

        internal static void Remove(string id)
        {
            var entries = Read();
            if (entries.Remove(id)) setting.Set(SerializeConfigured(entries));
        }

        internal static string Encode(IDictionary<string, string> entries)
        {
            return Codec.List(entries.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => Codec.Encode(pair.Key) + ":" + pair.Value));
        }

        internal static Dictionary<string, string> Decode(string value)
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                foreach (string row in Codec.ReadList(value))
                {
                    int separator = row.IndexOf(':');
                    if (separator <= 0) continue;
                    string id = Codec.Decode(row.Substring(0, separator));
                    if (id.Length > 0) entries[id] = row.Substring(separator + 1);
                }
            }
            catch (FormatException) { Core.Warn("Invalid shared counter exclusions."); }
            return entries;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal enum MarketDownPolicy
    {
        Allow = 0,
        Defer = 1,
        Skip = 2
    }

    internal sealed class MarketTagEffect
    {
        internal string Tag;
        internal int Value;
    }

    internal static class MarketEvents
    {
        internal static MarketDownPolicy ClampPolicy(int value)
        {
            if (value <= (int)MarketDownPolicy.Allow) return MarketDownPolicy.Allow;
            if (value >= (int)MarketDownPolicy.Skip) return MarketDownPolicy.Skip;
            return MarketDownPolicy.Defer;
        }

        internal static int ClampThreshold(int value)
        {
            if (value <= 0) return 0;
            if (value >= 100) return 100;
            return value;
        }

        internal static bool IsDiscounted(int eventMod, int thresholdPercent = 0)
        {
            int threshold = ClampThreshold(thresholdPercent);
            return threshold == 0 ? eventMod < 0 : eventMod <= -threshold;
        }

        internal static int ItemModifier(GameItem item)
        {
            if (item == null) return 0;
            var manager = StoreStation.Instance?.storeEventManager;
            if (manager == null) return 0;
            var active = manager.GetActiveEventsForPricing();
            if (active == null || active.Count == 0) return 0;
            int total = 0;
            for (int i = 0; i < active.Count; i++)
            {
                var ev = active[i];
                var datas = ev?.negociationDatas;
                if (datas == null) continue;
                for (int j = 0; j < datas.Count; j++)
                {
                    var data = datas[j];
                    if (data != null && !string.IsNullOrEmpty(data.itemType) && item.IsTag(data.itemType))
                        total += data.value;
                }
            }
            return total;
        }

        internal static int ItemModifier(IEnumerable<string> tags, IEnumerable<MarketTagEffect> effects)
        {
            if (tags == null || effects == null) return 0;
            var set = tags as ISet<string> ?? new HashSet<string>(tags, StringComparer.Ordinal);
            if (set.Count == 0) return 0;
            int total = 0;
            foreach (var effect in effects)
                if (effect != null && !string.IsNullOrEmpty(effect.Tag) && set.Contains(effect.Tag))
                    total += effect.Value;
            return total;
        }

        internal static List<MarketTagEffect> ActiveTagSummary()
        {
            var manager = StoreStation.Instance?.storeEventManager;
            if (manager == null) return new List<MarketTagEffect>();
            var active = manager.GetActiveEventsForPricing();
            if (active == null || active.Count == 0) return new List<MarketTagEffect>();
            var totals = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < active.Count; i++)
            {
                var ev = active[i];
                var datas = ev?.negociationDatas;
                if (datas == null) continue;
                for (int j = 0; j < datas.Count; j++)
                {
                    var data = datas[j];
                    if (data == null || string.IsNullOrEmpty(data.itemType) || data.value == 0) continue;
                    totals.TryGetValue(data.itemType, out int existing);
                    totals[data.itemType] = existing + data.value;
                }
            }
            return totals.Where(pair => pair.Value != 0)
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new MarketTagEffect { Tag = pair.Key, Value = pair.Value })
                .ToList();
        }

        internal static string FormatSummary(IEnumerable<MarketTagEffect> effects, Func<string, string> tagName, string emptyText)
        {
            if (effects == null) return emptyText;
            var parts = new List<string>();
            foreach (var effect in effects)
            {
                if (effect == null || effect.Value == 0 || string.IsNullOrEmpty(effect.Tag)) continue;
                string label = tagName != null ? tagName(effect.Tag) : effect.Tag;
                string sign = effect.Value > 0 ? "+" : "";
                parts.Add(label + " " + sign + effect.Value + "%");
            }
            return parts.Count == 0 ? emptyText : string.Join(" · ", parts.ToArray());
        }

        internal static bool ShouldSkipCounter(int eventMod, MarketDownPolicy downPolicy, int thresholdPercent = 0)
        {
            return downPolicy == MarketDownPolicy.Skip && IsDiscounted(eventMod, thresholdPercent);
        }

        internal static bool IsDeferredCounter(int eventMod, MarketDownPolicy downPolicy, int thresholdPercent = 0)
        {
            return downPolicy == MarketDownPolicy.Defer && IsDiscounted(eventMod, thresholdPercent);
        }

        internal static int CounterMarkupPriority(int eventMod, bool preferMarkup)
        {
            return preferMarkup && eventMod > 0 ? eventMod : 0;
        }

        internal static bool ShouldHoldFromVending(int eventMod, bool holdMarkupForCounter)
        {
            return holdMarkupForCounter && eventMod > 0;
        }

        internal static bool ShouldRecallFromVending(int eventMod, bool recallMarkupFromVending)
        {
            return recallMarkupFromVending && eventMod > 0;
        }
    }
}

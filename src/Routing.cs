using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class OrderRules
    {
        internal static List<string> AppendMissing(IEnumerable<string> saved, IEnumerable<KeyValuePair<string, int>> missing)
        {
            var result = saved.Distinct().ToList();
            foreach (var pair in missing.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
                if (!result.Contains(pair.Key)) result.Add(pair.Key);
            return result;
        }
        internal static List<string> Move(List<string> saved, List<string> active, string key, int direction, string fallback)
        {
            var result = saved.ToList(); int at = active.IndexOf(key), next = at + direction;
            if (at < 0 || next < 0 || next >= active.Count || key == fallback || active[next] == fallback) return result;
            int a = result.IndexOf(key), b = result.IndexOf(active[next]);
            if (a >= 0 && b >= 0) { string swap = result[b]; result[b] = key; result[a] = swap; }
            return result;
        }
    }
    internal sealed class RouteItem
    {
        internal string Token, SourceKey, HoldReason;
        internal FilterFacts Facts;
        internal int Units, Remaining, Price;
        internal int ChillBonus, FreezeBonus;
        internal double Multiplier;
        internal bool Sellable;
        internal object Native;
    }
    internal sealed class RouteTarget
    {
        internal string Key, Name;
        internal Rule Rule;
        internal bool Fallback, Vending;
        internal StockOptions Stock;
        internal ColdZone Cold;
        internal object Native;
    }
    internal sealed class Receipt
    {
        internal RouteItem Item;
        internal RouteTarget Target;
        internal int Moved;
        internal string Reason;
    }
    internal sealed class Placement
    {
        internal int Amount;
        internal string Reason;
    }
    internal interface IRouteSpace
    {
        Placement Put(RouteItem item, RouteTarget target, int requested);
        int Existing(RouteTarget target, string id);
    }
    internal sealed class StockOptions
    {
        internal bool Enabled;
        internal double Minimum, Relative;
        internal int LowCap, HighCap;
        internal bool Same(StockOptions other)
        { return other != null && Enabled == other.Enabled && Minimum == other.Minimum && Relative == other.Relative && LowCap == other.LowCap && HighCap == other.HighCap; }
        internal string Serialize()
        { return string.Join("~", new[] { "v1", Minimum.ToString(System.Globalization.CultureInfo.InvariantCulture), Relative.ToString(System.Globalization.CultureInfo.InvariantCulture), LowCap.ToString(), HighCap.ToString() }); }
        internal static StockOptions Parse(string raw, StockOptions defaults)
        {
            var result = new StockOptions { Enabled = defaults.Enabled, Minimum = defaults.Minimum, Relative = defaults.Relative, LowCap = defaults.LowCap, HighCap = defaults.HighCap };
            var parts = (raw ?? "").Split('~'); double minimum, relative; int low, high;
            if (parts.Length == 5 && parts[0] == "v1" && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out minimum) &&
                double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out relative) && int.TryParse(parts[3], out low) && int.TryParse(parts[4], out high) &&
                !double.IsNaN(minimum) && !double.IsInfinity(minimum) && !double.IsNaN(relative) && !double.IsInfinity(relative))
            { result.Minimum = Math.Max(0, Math.Min(500, minimum)); result.Relative = Math.Max(0, Math.Min(100, relative)); result.LowCap = Math.Max(0, Math.Min(9, low)); result.HighCap = Math.Max(0, Math.Min(9, high)); }
            return result;
        }
    }
    internal static class Routing
    {
        // Both preview and real execution use exactly this ordering, matching and policy engine.
        internal static IEnumerable<Receipt> Run(List<RouteItem> items, List<RouteTarget> targets, IRouteSpace space, StockOptions options, bool finalize = true)
        {
            foreach (RouteItem item in items)
                if (!string.IsNullOrEmpty(item.HoldReason)) yield return new Receipt { Item = item, Reason = item.HoldReason };
            foreach (RouteTarget target in targets.Where(t => !t.Fallback).Concat(targets.Where(t => t.Fallback)))
            {
                StockOptions stock = target.Stock ?? options;
                var candidates = new List<RouteItem>();
                foreach (RouteItem item in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)))
                {
                    string reason = item.SourceKey == target.Key ? "已在此位置" : target.Rule.Negative.Matches(item.Facts) ? "本位置排除" :
                        target.Cold != ColdZone.None && Fridge.Bonus(item, target.Cold) <= 0 ? "无法享受此分区加成" :
                        !target.Fallback && !target.Rule.Positive.Matches(item.Facts) ? "接收条件不符" : null;
                    if (reason != null)
                    {
                        if (item.SourceKey == target.Key) item.HoldReason = "已归位";
                        yield return new Receipt { Item = item, Target = target, Reason = reason }; continue;
                    }
                    if (target.Vending && stock.Enabled)
                    {
                        if (item.Sellable) candidates.Add(item);
                        else yield return new Receipt { Item = item, Target = target, Reason = "无法出售" };
                    }
                    else
                    {
                        while (item.Remaining > 0)
                        {
                            Placement p = space.Put(item, target, item.Remaining);
                            int moved = Math.Max(0, Math.Min(item.Remaining, p.Amount)); item.Remaining -= moved;
                            yield return new Receipt { Item = item, Target = target, Moved = moved, Reason = moved > 0 ? "接收" : p.Reason };
                            if (moved == 0) break;
                        }
                    }
                }
                if (!target.Vending || !stock.Enabled) continue;
                Func<RouteItem, StockCandidate> candidate = i => new StockCandidate { Id = i.Facts.Id, Available = i.Remaining,
                    Existing = space.Existing(target, i.Facts.Id), Cap = i.Multiplier <= .5 ? stock.LowCap : stock.HighCap,
                    BaseScore = i.Price * i.Multiplier, Source = i };
                double top;
                double floor = StockRules.Floor(candidates.Select(candidate).ToList(), stock.Minimum, stock.Relative, out top);
                var blocked = new HashSet<RouteItem>();
                while (true)
                {
                    StockCandidate best = StockRules.Select(candidates.Where(i => i.Remaining > 0 && !blocked.Contains(i)).Select(candidate).ToList(), floor);
                    if (best == null) break;
                    RouteItem item = (RouteItem)best.Source;
                    Placement p = space.Put(item, target, 1);
                    int moved = Math.Max(0, Math.Min(1, p.Amount)); item.Remaining -= moved;
                    yield return new Receipt { Item = item, Target = target, Moved = moved, Reason = moved > 0 ? "补货" : p.Reason };
                    if (moved == 0) blocked.Add(item);
                }
                foreach (RouteItem item in candidates.Where(i => i.Remaining > 0 && !blocked.Contains(i)))
                {
                    var c = candidate(item);
                    yield return new Receipt { Item = item, Target = target, Reason = c.Cap > 0 && c.Existing >= c.Cap ? "同类补货已达上限" : "低于补货收益下界" };
                }
            }
            if (finalize)
                foreach (RouteItem item in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)))
                    yield return new Receipt { Item = item, Reason = "剩余 " + item.Remaining + " 件留在原处" };
        }
    }
}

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
        internal bool ColdReady;
        internal ColdZone SourceCold;
        internal object OutputMachine;
        internal bool SourceMouseTrap;
        internal bool SourceVending;
        internal bool VendingRechillOnly;
        internal int MarketMod;
        internal double Multiplier;
        internal bool Sellable;
        internal string MaterialId = "";
        internal int MaterialUnits = 1;
        internal bool IsCompacted;
        internal int UsesRemaining;
        internal string IngotPurity = "";
        internal bool IngotDiscovered;
        internal object Native;
    }
    internal sealed class RouteTarget
    {
        internal string Key, Name;
        internal Rule Rule;
        internal bool Fallback, Vending;
        internal bool VendingPowered = true;
        internal ColdZone Cold;
        internal bool ProcessingInput;
        internal MachineFeed Feed;
        internal bool MouseTrap;
        internal bool Furnace;
        internal bool Printer;
        internal string PrinterRecipeKey = "";
        internal PrinterConfig PrinterSpec;
        internal List<PrinterIngredient> PrinterRecipe;
        internal Action<RouteItem> PrinterPrepareItem;
        internal Func<string, bool, int> PrinterExistingMaterial;
        internal Func<Dictionary<string, int>> PrinterExistingIngots;
        internal Func<IList<BatchPick>, bool> PrinterCanFitBatch;
        internal object InputMachine;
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
        internal bool HoldMarkupForCounter;
        internal bool RechillWarmFromVending;
        internal bool RecallMarkupFromVending;
        internal double Minimum, Relative;
        internal int LowCap, HighCap;
        internal bool Same(StockOptions other)
        {
            return other != null && Enabled == other.Enabled &&
                HoldMarkupForCounter == other.HoldMarkupForCounter &&
                RechillWarmFromVending == other.RechillWarmFromVending &&
                RecallMarkupFromVending == other.RecallMarkupFromVending &&
                Minimum == other.Minimum && Relative == other.Relative &&
                LowCap == other.LowCap && HighCap == other.HighCap;
        }
    }
    internal static class FurnaceFlux
    {
        internal const string SmallId = "flux_agent";
        internal const string LargeId = "advanced_flux_agent";
        internal const string Reason = "reason_furnace_flux";

        internal static bool IsFlux(string id) { return id == SmallId || id == LargeId; }
        internal static bool IsLarge(string id) { return id == LargeId; }

        internal static bool HasLarge(RouteTarget target, IRouteSpace space)
        { return target != null && target.Furnace && space != null && space.Existing(target, LargeId) > 0; }

        internal static string RejectReason(RouteItem item, RouteTarget target, IRouteSpace space)
        {
            if (item == null || target == null || !target.Furnace || item.Facts == null) return null;
            if (!IsFlux(item.Facts.Id)) return null;
            return HasLarge(target, space) ? Reason : null;
        }

        internal static int TransferLimit(RouteItem item, RouteTarget target)
        {
            if (item != null && target != null && target.Furnace && item.Facts != null && IsLarge(item.Facts.Id)) return 1;
            return int.MaxValue;
        }

        internal static IEnumerable<RouteItem> OrderForProcessing(IEnumerable<RouteItem> items, bool hasFurnace)
        {
            if (!hasFurnace)
            {
                foreach (RouteItem item in items) yield return item;
                yield break;
            }
            var deferred = new List<RouteItem>();
            foreach (RouteItem item in items)
            {
                if (item.Facts != null && IsLarge(item.Facts.Id)) yield return item;
                else deferred.Add(item);
            }
            foreach (RouteItem item in deferred) yield return item;
        }
    }
    internal static class MouseTrapBait
    {
        internal const string BaitId = "processed_cheese";

        internal static bool IsBait(FilterFacts facts)
        { return facts != null && IsBait(facts.Id); }

        internal static bool IsBait(string id)
        { return id == BaitId; }

        internal static FilterNode BaitFilter()
        { return new FilterNode { Kind = "item", Value = BaitId }; }

        internal static string RejectReason(RouteItem item, RouteTarget target, IRouteSpace space)
        {
            if (item == null || target == null || !target.MouseTrap) return null;
            if (!IsBait(item.Facts)) return "reason_mismatch";
            return space != null && space.Existing(target, BaitId) > 0 ? "reason_trap_full" : null;
        }

        internal static int TransferLimit(RouteTarget target)
        { return target != null && target.MouseTrap ? 1 : int.MaxValue; }
    }
    internal static class Routing
    {
        // Both preview and real execution use exactly this ordering, matching and policy engine.
        internal static IEnumerable<Receipt> Run(List<RouteItem> items, List<RouteTarget> targets, IRouteSpace space, StockOptions options, bool finalize = true)
        {
            foreach (RouteItem item in items)
                if (!string.IsNullOrEmpty(item.HoldReason)) yield return new Receipt { Item = item, Reason = item.HoldReason };
            IEnumerable<RouteTarget> ordered = targets;
            if (targets.Count > 1) ordered = targets.Where(t => !t.Fallback).Concat(targets.Where(t => t.Fallback));
            foreach (RouteTarget target in ordered)
            {
                var candidates = target.Vending && options.Enabled ? new List<RouteItem>() : null;
                foreach (RouteItem item in items)
                {
                    if (item.Remaining <= 0 || !string.IsNullOrEmpty(item.HoldReason)) continue;
                    string reason = !AreaPolicy.StateMatches(item, target) ? "reason_mismatch" : item.SourceKey == target.Key ? "reason_same_area" : target.Rule.Negative.Matches(item.Facts) ? "reason_excluded" :
                        target.Cold != ColdZone.None && Fridge.Bonus(item, target.Cold) <= 0 ? "reason_cold_ineligible" :
                        !target.Fallback && !target.Rule.Positive.Matches(item.Facts) ? "reason_mismatch" :
                        MouseTrapBait.RejectReason(item, target, space) ??
                        FurnaceFlux.RejectReason(item, target, space);
                    if (reason != null)
                    {
                        if (item.SourceKey == target.Key) item.HoldReason = "reason_sorted";
                        yield return new Receipt { Item = item, Target = target, Reason = reason }; continue;
                    }
                    if (target.Vending && options.Enabled)
                    {
                        if (!item.Sellable)
                            yield return new Receipt { Item = item, Target = target, Reason = "reason_not_sellable" };
                        else if (MarketEvents.ShouldHoldFromVending(item.MarketMod, options.HoldMarkupForCounter))
                            yield return new Receipt { Item = item, Target = target, Reason = "reason_market_markup" };
                        else
                            candidates.Add(item);
                    }
                    else
                    {
                        int limit = Math.Min(FurnaceFlux.TransferLimit(item, target), MouseTrapBait.TransferLimit(target));
                        int remaining = Math.Min(item.Remaining, limit);
                        while (remaining > 0)
                        {
                            Placement p = space.Put(item, target, remaining);
                            int moved = Math.Max(0, Math.Min(remaining, p.Amount)); item.Remaining -= moved; remaining -= moved;
                            yield return new Receipt { Item = item, Target = target, Moved = moved, Reason = moved > 0 ? "reason_placed" : p.Reason };
                            if (moved == 0) break;
                        }
                    }
                }
                if (!target.Vending || !options.Enabled) continue;
                Func<RouteItem, StockCandidate> candidate = i => new StockCandidate { Id = i.Facts.Id, Available = i.Remaining,
                    Existing = space.Existing(target, i.Facts.Id), Cap = i.Multiplier <= .5 ? options.LowCap : options.HighCap,
                    BaseScore = i.Price * i.Multiplier, Source = i };
                double top;
                var scores = candidates.Select(candidate).ToList();
                double floor = StockRules.Floor(scores, options.Minimum, options.Relative, out top);
                var blocked = new HashSet<RouteItem>();
                var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                while (true)
                {
                    // A placement may yield to the game. Re-read live counts each round,
                    // but only once per ID even when many sources offer the same item.
                    counts.Clear();
                    foreach (var score in scores)
                    {
                        var source = (RouteItem)score.Source;
                        score.Available = blocked.Contains(source) ? 0 : source.Remaining;
                        if (score.Available <= 0) continue;
                        int existing;
                        if (!counts.TryGetValue(score.Id, out existing))
                            counts[score.Id] = existing = space.Existing(target, score.Id);
                        score.Existing = existing;
                    }
                    StockCandidate best = StockRules.Select(scores, floor);
                    if (best == null) break;
                    RouteItem item = (RouteItem)best.Source;
                    Placement p = space.Put(item, target, 1);
                    int moved = Math.Max(0, Math.Min(1, p.Amount)); item.Remaining -= moved;
                    yield return new Receipt { Item = item, Target = target, Moved = moved, Reason = moved > 0 ? "reason_restocked" : p.Reason };
                    if (moved == 0) blocked.Add(item);
                }
                foreach (RouteItem item in candidates.Where(i => i.Remaining > 0 && !blocked.Contains(i)))
                {
                    var c = candidate(item);
                    yield return new Receipt { Item = item, Target = target, Reason = c.Cap > 0 && c.Existing >= c.Cap ? "reason_cap" : "reason_score" };
                }
            }
            if (finalize)
                foreach (RouteItem item in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)))
                    yield return new Receipt { Item = item, Reason = "reason_remaining" };
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal static class AreaPolicy
    {
        internal static bool SafeSource(bool allowRemove, bool machine, bool outputOnly, bool vending, bool fridge, bool mouseTrap = false)
        {
            return allowRemove && !vending && (!machine || outputOnly || fridge || mouseTrap);
        }
        internal static bool CanTarget(AreaAccess access, bool assigned, bool fridge, bool vending, bool stockEnabled, bool processing = false)
        { return access.Insert && (vending ? stockEnabled : assigned || fridge || processing); }
        internal static Rule EffectiveRule(Rule rule, bool automatic, bool mouseTrap = false)
        {
            var copy = Rule.Parse(rule.Serialize());
            if (!copy.Input && automatic) copy.Receive = mouseTrap ? MouseTrapBait.BaitFilter() : new FilterNode { Kind = "all" };
            return copy;
        }
        internal static bool Accepts(RouteItem item, RouteTarget area)
        { return !(area.ProcessingInput && item.OutputMachine != null && object.ReferenceEquals(item.OutputMachine, area.InputMachine)) &&
            (!area.MouseTrap || MouseTrapBait.IsBait(item.Facts)) &&
            (area.Cold == ColdZone.None || Fridge.Bonus(item, area.Cold) > 0) && !area.Rule.Negative.Matches(item.Facts) && (area.Fallback || area.Rule.Positive.Matches(item.Facts)); }
        internal static int Specificity(FilterNode node, FilterFacts facts)
        {
            if (!node.Matches(facts)) return -1;
            if (node.Not) return 1;
            if (node.Kind == "item") return 3;
            if (!node.Group) return 2;
            return node.Children.Count == 0 ? 0 : node.Children.Max(c => Specificity(c, facts));
        }
        internal static List<RouteTarget> Destinations(RouteItem item, List<RouteTarget> areas, IRouteSpace space)
        {
            var matches = areas.Where(a => Accepts(item, a)).ToList();
            // A full dedicated area never spills classified goods into a miscellaneous area.
            if (matches.Any(a => !a.Fallback)) matches = matches.Where(a => !a.Fallback).ToList();
            return matches.OrderBy(a => a.Fallback)
                .ThenByDescending(a => Fridge.Bonus(item, a.Cold))
                .ThenBy(a => a.Cold)
                .ThenByDescending(a => Specificity(a.Rule.Positive, item.Facts))
                .ThenByDescending(a => space.Existing(a, item.Facts.Id) > 0)
                .ThenBy(a => a.Key, StringComparer.Ordinal).ToList();
        }
        internal static bool AlreadyHome(RouteItem item, List<RouteTarget> areas)
        {
            var home = areas.FirstOrDefault(a => a.Key == item.SourceKey && !a.Fallback && Accepts(item, a));
            if (home == null) return false;
            int own = Specificity(home.Rule.Positive, item.Facts);
            return !areas.Any(a => !a.Fallback && Accepts(item, a) && (Fridge.Bonus(item, a.Cold) > Fridge.Bonus(item, home.Cold) || Specificity(a.Rule.Positive, item.Facts) > own));
        }
        internal static IEnumerable<Receipt> Sort(List<RouteItem> items, List<RouteTarget> areas, IRouteSpace space, StockOptions options)
        {
            var cold = areas.Where(a => a.Cold != ColdZone.None).ToList();
            // Export finished goods only when vending can actually accept them; retain the rest cold.
            if (options.Enabled)
                foreach (var receipt in Routing.Run(items.Where(i => i.ColdReady).ToList(), areas.Where(a => a.Vending && a.VendingPowered).ToList(), space, options, false)) yield return receipt;
            foreach (var item in items.Where(i => i.ColdReady && i.SourceCold != ColdZone.None && i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)))
            {
                item.HoldReason = "reason_keep_cold";
                yield return new Receipt { Item = item, Reason = item.HoldReason };
            }
            // Replenish only original source remainders. Newly received units are never gathered again.
            foreach (var item in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason))
                .OrderByDescending(i => Math.Max(i.ChillBonus, i.FreezeBonus))
                .ThenBy(i => cold.Count(a => Accepts(i, a))))
            {
                if (AlreadyHome(item, cold) || (item.SourceCold != ColdZone.None && Fridge.Bonus(item, item.SourceCold) > 0 &&
                    !cold.Any(a => Accepts(item, a) && Fridge.Bonus(item, a.Cold) > Fridge.Bonus(item, item.SourceCold))))
                {
                    item.HoldReason = "reason_in_fridge";
                    yield return new Receipt { Item = item, Reason = item.HoldReason }; continue;
                }
                foreach (var receipt in Routing.Run(new List<RouteItem> { item }, Destinations(item, cold, space), space, options, false)) yield return receipt;
            }
            // Keep unconsumed cheese bait inside active mousetraps even when Take Out is enabled for caught items.
            var traps = areas.Where(a => a.MouseTrap).ToList();
            foreach (var item in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason) &&
                i.SourceMouseTrap && MouseTrapBait.IsBait(i.Facts) && traps.Any(t => t.Key == i.SourceKey)))
            {
                item.HoldReason = "reason_in_trap";
                yield return new Receipt { Item = item, Reason = item.HoldReason };
            }
            // Native processing inputs have priority over vending and ordinary storage.
            var processing = areas.Where(a => a.ProcessingInput && !a.Vending && a.Cold == ColdZone.None).ToList();
            foreach (var receipt in PrinterPlanner.SortProcessing(items, processing, space, options)) yield return receipt;
            if (options.Enabled)
                foreach (var receipt in Routing.Run(items.Where(i => !i.ColdReady).ToList(), areas.Where(a => a.Vending).ToList(), space, options, false)) yield return receipt;
            var stores = areas.Where(a => !a.Vending && !a.ProcessingInput && a.Cold == ColdZone.None).ToList();
            foreach (var item in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)))
            {
                if (AlreadyHome(item, stores))
                {
                    item.HoldReason = "reason_in_storage";
                    yield return new Receipt { Item = item, Reason = item.HoldReason }; continue;
                }
                foreach (var receipt in Routing.Run(new List<RouteItem> { item }, Destinations(item, stores, space), space, options)) yield return receipt;
            }
        }
    }
    internal static class AreaFilters
    {
        internal static FilterNode Simple(FilterNode node)
        {
            if (!node.Not && !node.Group) return new FilterNode { Children = new List<FilterNode> { node } };
            if (!node.Not && node.Group && node.Children.Count == 0) return node;
            if (!node.Not && node.Kind == "any" && node.Children.All(c => !c.Not && !c.Group)) return node;
            if (!node.Not && node.Kind == "all" && node.Children.Count == 1) return Simple(node.Children[0]);
            return null;
        }
        internal static string Purpose(Rule rule, Func<string, string> typeName)
        {
            if (!rule.Input) return Loc.Get("purpose_unset");
            FilterNode node = Simple(rule.Positive);
            if (node == null) return Loc.Get("purpose_custom");
            if (rule.Positive.Kind == "all" && rule.Positive.Children.Count == 0) return Loc.Get("misc");
            if (node.Children.Count == 0) return Loc.Get("purpose_empty");
            var types = node.Children.Where(c => c.Kind == "type").Select(c => typeName(c.Value)).ToList();
            int items = node.Children.Count(c => c.Kind == "item" || c.Kind == "name");
            string text = string.Join("、", types.Take(3).ToArray());
            if (types.Count > 3) text = Loc.Get("purpose_many", text, types.Count);
            if (items > 0) text += (text.Length > 0 ? " · " : "") + Loc.Get("purpose_items", items);
            if (node.Children.Any(c => c.Kind == "text")) text += (text.Length > 0 ? " · " : "") + Loc.Get("purpose_description");
            return text;
        }
        internal static void SetPurpose(Rule rule, string type)
        {
            rule.Input = true; rule.Output = false;
            rule.Receive = type == "*" ? new FilterNode { Kind = "all" } :
                new FilterNode { Children = new List<FilterNode> { new FilterNode { Kind = "type", Value = type } } };
        }
        internal static void ToggleType(Rule rule, string type)
        {
            var root = (rule.Input ? Simple(rule.Positive) : null) ?? new FilterNode();
            root.Kind = "any";
            var child = root.Children.FirstOrDefault(c => c.Kind == "type" && c.Value == type);
            if (child == null) root.Children.Add(new FilterNode { Kind = "type", Value = type }); else root.Children.Remove(child);
            rule.Receive = root; rule.Input = true; rule.Output = false;
        }
    }
}

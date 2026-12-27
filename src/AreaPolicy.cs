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
        internal static bool StateMatches(RouteItem item, RouteTarget area)
        { return area.Feed == null || area.Feed.Matches((item.Native as NativeSource)?.Item); }
        internal static bool Accepts(RouteItem item, RouteTarget area)
        { return StateMatches(item, area) && !(area.ProcessingInput && item.OutputMachine != null && object.ReferenceEquals(item.OutputMachine, area.InputMachine)) &&
            (!area.MouseTrap || MouseTrapBait.IsBait(item.Facts)) &&
            (area.Cold == ColdZone.None || Fridge.Bonus(item, area.Cold) > 0) && !area.Rule.Negative.Matches(item.Facts) && (area.Fallback || area.Rule.Positive.Matches(item.Facts)); }
        private static readonly HashSet<string> BroadTags =
            new HashSet<string>(CategoryGroups.All.Select(g => g.Tags[0]), StringComparer.Ordinal);

        private static bool WholeGroup(FilterNode node, string tag)
        {
            foreach (var group in CategoryGroups.All)
            {
                if (group.Tags.Length > node.Children.Count || Array.IndexOf(group.Tags, tag) < 0) continue;
                foreach (string member in group.Tags)
                {
                    bool found = false;
                    foreach (var child in node.Children)
                        if (!child.Not && child.Kind == "type" && child.Value == member) { found = true; break; }
                    if (!found) return false;
                }
                return true;
            }
            return false;
        }

        internal static int Specificity(FilterNode node, FilterFacts facts)
        {
            if (!node.Matches(facts)) return -1;
            if (node.Not) return 1;
            if (node.Kind == "item" || node.Kind == "name") return 4;
            if (node.Kind == "type") return BroadTags.Contains(node.Value) ? 2 : 3;
            if (!node.Group) return 2;
            int best = 0;
            foreach (var child in node.Children)
            {
                int score = Specificity(child, facts);
                if (score == 4) return 4;
                // The UI saves a whole category as its individual sibling tags.
                if (score == 3 && node.Kind == "any" && child.Kind == "type" && WholeGroup(node, child.Value))
                    score = 2;
                best = Math.Max(best, score);
            }
            return best;
        }
        // R is a direct buyer request. Within the same risk tier, prefer specific
        // counter selections and draw from the least specialized source first.
        internal static int StockPreference(Rule counter, Rule source, FilterFacts facts)
        {
            int demand = counter.Input ? Math.Max(0, Specificity(counter.Positive, facts)) : 0;
            int home = source != null && source.Input && !source.Negative.Matches(facts)
                ? Math.Max(0, Specificity(source.Positive, facts)) : 0;
            return demand * 5 - home;
        }

        // Explicitly enabled machine intakes can draw even from an exact-item home.
        private const int FeedPriority = 5;
        internal static int Priority(RouteTarget target, RouteItem item)
        {
            if (!Accepts(item, target)) return -1;
            if (target.Fallback) return 0;
            if (target.Feed != null) return FeedPriority;
            if (target.MouseTrap || (target.Furnace && FurnaceFlux.IsFlux(item.Facts.Id))) return 4;
            int score = Specificity(target.Rule.Positive, item.Facts);
            return Math.Max(target.Cold != ColdZone.None ? 3 : 1, score);
        }
        internal static List<RouteTarget> Destinations(RouteItem item, List<RouteTarget> areas, IRouteSpace space)
        {
            return areas.Select(a => new { Target = a, Rank = Priority(a, item) })
                .Where(match => match.Rank >= 0)
                .OrderByDescending(match => match.Rank)
                .ThenByDescending(match => match.Target.Feed?.Kind == "pack")
                .ThenByDescending(match => Fridge.Bonus(item, match.Target.Cold))
                .ThenBy(match => match.Target.Cold)
                .ThenByDescending(match => space.Existing(match.Target, item.Facts.Id) > 0)
                .ThenByDescending(match => FreeArea(match.Target, space))
                .ThenBy(match => match.Target.Key, StringComparer.Ordinal)
                .Select(match => match.Target).ToList();
        }

        // Bounding boxes only break ties. The game's actual placement check still
        // decides whether a shape fits and can fall through to another grid.
        private static int FreeArea(RouteTarget target, IRouteSpace space)
        {
            var grid = target.Native as GameGridInventory;
            if (grid == null || grid.inventoryShape == null) return 0;
            int free = grid.inventoryShape.width * grid.inventoryShape.height;
            foreach (var item in grid.childItems)
                if (item != null && item.parentInventory == grid && item.modifiedShape != null)
                    free -= item.modifiedShape.globalWidth * item.modifiedShape.globalHeight;
            var preview = space as PreviewSpace;
            return Math.Max(0, free - (preview == null ? 0 : preview.ReservedArea(grid)));
        }
        private static bool Available(RouteItem item)
        { return item.Remaining > 0 && string.IsNullOrEmpty(item.HoldReason); }

        private static IEnumerable<Receipt> RouteLevels(List<RouteItem> items, List<RouteTarget> targets, IRouteSpace space, StockOptions options, bool cooperative)
        {
            // Score each pair once. A failed or partial placement leaves the remainder
            // eligible for the next level, but never below or equal to its own home.
            var index = new TargetIndex(targets);
            int scanned = 0;
            var levels = new Dictionary<RouteItem, List<RouteTarget>[]>(items.Count);
            var home = new Dictionary<RouteItem, int>();
            foreach (var item in items.Where(Available))
            {
                var matches = new List<RouteTarget>[FeedPriority + 1];
                levels[item] = matches;
                home[item] = -1;
                index.Mark(item.Facts);
                for (int i = 0; i < targets.Count; i++)
                {
                    if (!index.Possible(i)) continue;
                    var target = targets[i];
                    int rank = Priority(target, item);
                    if (rank < 0) continue;
                    if (target.Key == item.SourceKey) { home[item] = rank; continue; }
                    if (matches[rank] == null) matches[rank] = new List<RouteTarget>();
                    matches[rank].Add(target);
                }
                if (cooperative && ++scanned % 32 == 0) yield return null;
            }
            var printers = targets.Where(t => t.Printer).ToList();
            var vending = targets.Where(t => t.Vending).ToList();
            bool furnace = targets.Any(t => t.Furnace);
            for (int rank = FeedPriority; rank >= 0; rank--)
            {
                var active = new List<RouteItem>();
                foreach (var item in items.Where(Available))
                {
                    if (home[item] == rank)
                    {
                        item.HoldReason = "reason_in_storage";
                        yield return new Receipt { Item = item, Reason = item.HoldReason };
                    }
                    else if (levels[item][rank] != null) active.Add(item);
                }
                if (active.Count == 0) continue;
                foreach (var printer in printers)
                {
                    var batch = active.Where(i => Available(i) && levels[i][rank].Contains(printer)).ToList();
                    if (batch.Count > 0)
                        foreach (var receipt in PrinterPlanner.RunPrinter(batch, printer, space)) yield return receipt;
                }
                var ordered = active.Where(Available).OrderByDescending(i => Math.Max(i.ChillBonus, i.FreezeBonus))
                    .ThenBy(i => levels[i][rank].Count(a => a.Cold != ColdZone.None));
                foreach (var item in FurnaceFlux.OrderForProcessing(ordered, furnace))
                {
                    var machines = levels[item][rank].Where(t => (t.ProcessingInput || t.Cold != ColdZone.None) && !t.Printer).ToList();
                    if (machines.Count == 0) continue;
                    foreach (var receipt in Routing.Run(new List<RouteItem> { item }, machines.Count == 1 ? machines : Destinations(item, machines, space), space, options, false))
                        yield return receipt;
                }
                // Keep stock scoring and caps across all eligible items in this tier.
                foreach (var machine in vending)
                {
                    var batch = active.Where(i => Available(i) && levels[i][rank].Contains(machine)).ToList();
                    if (batch.Count == 0) continue;
                    foreach (var receipt in Routing.Run(batch, new List<RouteTarget> { machine }, space, options, false))
                        yield return receipt;
                }
                foreach (var item in active.Where(Available))
                {
                    var stores = levels[item][rank].Where(t => !t.ProcessingInput && !t.Vending && t.Cold == ColdZone.None).ToList();
                    if (stores.Count == 0) continue;
                    foreach (var receipt in Routing.Run(new List<RouteItem> { item }, stores.Count == 1 ? stores : Destinations(item, stores, space), space, options, false))
                        yield return receipt;
                }
            }
        }
        internal static IEnumerable<Receipt> Sort(List<RouteItem> items, List<RouteTarget> areas, IRouteSpace space, StockOptions options)
        { return Sort(items, areas, space, options, false); }

        internal static IEnumerable<Receipt> Sort(List<RouteItem> items, List<RouteTarget> areas, IRouteSpace space, StockOptions options, bool cooperative)
        {
            var targets = areas.Where(a => !a.Vending || options.Enabled).OrderBy(a => a.Key, StringComparer.Ordinal).ToList();
            var cold = targets.Where(a => a.Cold != ColdZone.None).ToList();
            // Reserve one unit per enabled trap before refrigeration, vending or exact-item storage.
            var traps = targets.Where(t => t.MouseTrap).ToList();
            if (traps.Count > 0)
            {
                foreach (var bait in items.Where(i => Available(i) && !i.SourceVending && !i.SourceMouseTrap && MouseTrapBait.IsBait(i.Facts)))
                {
                    foreach (var trap in traps)
                    {
                        if (bait.Remaining <= 0) break;
                        if (trap.Key == bait.SourceKey || !Accepts(bait, trap) || space.Existing(trap, MouseTrapBait.BaitId) > 0) continue;
                        foreach (var receipt in Routing.Run(new List<RouteItem> { bait }, new List<RouteTarget> { trap }, space, options, false))
                            yield return receipt;
                    }
                }
            }
            var poweredVending = targets.Where(a => a.Vending && a.VendingPowered).ToList();
            var finished = items.Where(i => i.ColdReady && i.SourceCold != ColdZone.None).ToList();
            if (finished.Count > 0 && poweredVending.Count > 0)
                foreach (var receipt in RouteLevels(finished, poweredVending, space, options, cooperative))
                    yield return receipt;

            var vendingPull = items.Where(i => i.SourceVending).ToList();
            if (vendingPull.Count > 0)
            {
                bool freedVending = false;
                var rechillOnly = vendingPull.Where(i => i.VendingRechillOnly).ToList();
                if (rechillOnly.Count > 0 && options.RechillWarmFromVending && cold.Count > 0)
                {
                    foreach (var item in rechillOnly.Where(Available))
                    {
                        var coldTargets = Destinations(item, cold, space);
                        if (coldTargets.Count > 0)
                        {
                            foreach (var receipt in Routing.Run(new List<RouteItem> { item }, coldTargets, space, options, false))
                            {
                                if (receipt.Moved > 0) freedVending = true;
                                yield return receipt;
                            }
                        }
                    }
                }
                var recallMarkup = vendingPull.Where(i => !i.VendingRechillOnly && MarketEvents.ShouldRecallFromVending(i.MarketMod, options.RecallMarkupFromVending)).ToList();
                if (recallMarkup.Count > 0)
                {
                    var nonVendingTargets = targets.Where(t => !t.Vending && !t.ProcessingInput && !t.Printer).ToList();
                    if (nonVendingTargets.Count > 0)
                    {
                        foreach (var receipt in RouteLevels(recallMarkup, nonVendingTargets, space, options, cooperative))
                        {
                            if (receipt.Moved > 0) freedVending = true;
                            yield return receipt;
                        }
                    }
                }
                foreach (var item in vendingPull.Where(Available))
                {
                    item.HoldReason = "reason_vending_keep";
                    yield return new Receipt { Item = item, Reason = item.HoldReason };
                }
                if (freedVending && poweredVending.Count > 0)
                {
                    var remainingFinished = finished.Where(Available).ToList();
                    if (remainingFinished.Count > 0)
                        foreach (var receipt in RouteLevels(remainingFinished, poweredVending, space, options, cooperative))
                            yield return receipt;
                }
            }

            foreach (var item in items.Where(Available))
            {
                if (item.ColdReady && item.SourceCold != ColdZone.None) item.HoldReason = "reason_keep_cold";
                else if (item.SourceMouseTrap && MouseTrapBait.IsBait(item.Facts) && targets.Any(t => t.MouseTrap && t.Key == item.SourceKey))
                    item.HoldReason = "reason_in_trap";
                else
                {
                    var origin = cold.FirstOrDefault(t => t.Key == item.SourceKey && Accepts(item, t));
                    var zone = origin == null ? item.SourceCold : origin.Cold;
                    if (Fridge.Bonus(item, zone) <= 0) continue;
                    var better = Destinations(item, cold, space).Where(t => Fridge.Bonus(item, t.Cold) > Fridge.Bonus(item, zone)).ToList();
                    foreach (var receipt in Routing.Run(new List<RouteItem> { item }, better, space, options, false)) yield return receipt;
                    if (item.Remaining == 0) continue;
                    item.HoldReason = "reason_in_fridge";
                }
                yield return new Receipt { Item = item, Reason = item.HoldReason };
            }
            // Recipe demand is bounded by the chip. Never retry it as an unlimited input.
            var recipes = targets.Where(t => t.Printer && (!PrinterPlanner.HasRecipe(t) || t.PrinterSpec.RecipeMode)).ToList();
            foreach (var printer in recipes)
                foreach (var receipt in PrinterPlanner.RunPrinter(items, printer, space)) yield return receipt;
            targets.RemoveAll(t => recipes.Contains(t));
            foreach (var receipt in RouteLevels(items, targets, space, options, cooperative)) yield return receipt;
            foreach (var item in items.Where(Available)) yield return new Receipt { Item = item, Reason = "reason_remaining" };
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
        internal static bool MergeExclusions(Rule rule, IEnumerable<string> items, IEnumerable<string> tags)
        {
            var exclusions = items.Select(id => new FilterNode { Kind = "item", Value = id })
                .Concat(tags.Select(tag => new FilterNode { Kind = "type", Value = tag })).ToList();
            if (exclusions.Count == 0) return false;

            var original = rule.Negative;
            var editable = AreaFilters.Simple(original);
            var children = editable != null && editable.Kind == "any"
                ? new List<FilterNode>(editable.Children)
                : new List<FilterNode> { original };

            foreach (var exclusion in exclusions)
                if (!children.Any(c => !c.Not && c.Kind == exclusion.Kind && c.Value == exclusion.Value))
                    children.Add(exclusion);

            rule.Reject = new FilterNode { Children = children };
            return true;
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

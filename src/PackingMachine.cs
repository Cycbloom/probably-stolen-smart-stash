using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    internal sealed class PackingMachine
    {
        internal const string ModId = "artisan_workshop";
        internal const string ItemId = "artisan_workshop_packaging_machine";
        private const string AutoPackTag = "artisan_workshop_auto_pack";

        private readonly GameItem machine;
        private readonly PixelWindow window;
        internal readonly GameGridInventory Input, Output;

        private PackingMachine(GameItem machine, GameGridInventory input, GameGridInventory output)
        {
            this.machine = machine;
            window = machine.contentWindow;
            Input = input;
            Output = output;
        }

        internal bool IsOpen
        {
            get { return machine.contentWindow == window && WindowOpen(window) && GeneralHelper.IsItemEffectivelyOwned(machine); }
        }

        private static bool WindowOpen(PixelWindow candidate)
        {
            return candidate != null && !candidate.isLocked && candidate.handler != null && candidate.handler.gameObject.activeInHierarchy;
        }

        private bool AutoPack { get { return machine.IsTag(AutoPackTag) && machine.GetTagReadonly(AutoPackTag).GetBool(); } }
        private string OriginKey { get { return "artisan_origin:" + machine.uniqueId; } }

        internal static string Section(GameInventory grid)
        {
            return grid != null && grid.GetParentItem()?.identifier == ItemId ? MachineAreas.Role(grid) : "";
        }

        internal static bool Contains(GameInventory grid)
        {
            for (int depth = 0; grid != null && depth < 64; depth++)
            {
                var owner = grid.GetParentItem();
                if (owner == null) return false;
                if (owner.identifier == ItemId) return true;
                grid = owner.parentInventory;
            }
            return false;
        }

        internal static bool OrdinaryStorage(GameInventory grid)
        {
            return !Contains(grid) && !MachineAreas.Input(grid) && !MachineAreas.Output(grid) &&
                Fridge.Zone(grid) == ColdZone.None && Vending.Machine(grid) == null &&
                !(grid.GetParentItem()?.IsGameItemType("MACHINE") ?? false);
        }

        internal static PackingMachine FindOpen(IEnumerable<GameInventory> grids)
        {
            var machines = grids.Select(g => g.GetParentItem()).Where(i => i?.identifier == ItemId &&
                WindowOpen(i.contentWindow)).Distinct()
                .OrderByDescending(i => i.contentWindow.focusStamp);
            foreach (var owner in machines)
            {
                var gridList = grids.OfType<GameGridInventory>().Where(g => g.GetParentItem() == owner);
                var input = gridList.FirstOrDefault(g => Section(g) == "storage");
                var output = gridList.FirstOrDefault(g => Section(g) == "output");
                if (input == null || output == null || !ModHelper.IsModRunning(ModId)) continue;
                var found = new PackingMachine(owner, input, output);
                if (found.IsOpen) return found;
            }
            return null;
        }

        // The companion mod owns the recipe table. Only rows with an explicit unit count
        // and no geometry-based layout are predictable by a single-item fill.
        internal static Dictionary<string, int> ReadBatchCounts(string table)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string line in (table ?? "").Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#", StringComparison.Ordinal)) continue;
                var fields = line.TrimEnd('\r').Split('\t');
                int count;
                if (fields.Length < 11 || fields[4] != "active" ||
                    !int.TryParse(fields[5], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out count) ||
                    count < 1 || fields[1].Length == 0 || fields.Skip(12).Any(field => field.Length > 0)) continue;
                // These recipes consume their inputs to make a different product.
                if (fields[9] == "artisan_workshop_common_chemical_pack" || fields[9] == "artisan_workshop_restricted_chemical_pack" ||
                    fields[9] == "artisan_workshop_large_water_filter" || fields[9] == "artisan_workshop_kotton_fabric_pack") continue;
                if (counts.ContainsKey(fields[1])) return new Dictionary<string, int>(StringComparer.Ordinal);
                counts.Add(fields[1], count);
            }
            return counts;
        }

        internal IEnumerable<Receipt> Move(RouteReport report, Dictionary<GameInventory, Rule> rules,
            List<RouteTarget> stores, LiveSpace space)
        {
            if (!IsOpen) yield break;
            if (AutoPack)
            {
                report.Summary = Loc.Get("pack_auto_on");
                yield break;
            }
            if (ItemsIn(Output).Any())
            {
                report.Summary = Loc.Get("pack_result_waiting");
                foreach (var receipt in ReturnPacks(report, rules, stores, space)) yield return receipt;
                yield break;
            }

            if (!Storage.Access(Input).Insert || !Storage.Accessible(Input, true))
            {
                report.Summary = Loc.Get("pack_input_unavailable");
                yield break;
            }

            var counts = ReadBatchCounts(ModHelper.ReadModFileText(ModId, "packaging.tsv"));
            var outputs = ModHelper.Lookup<Func<string, string[]>>(ModId, "packaging.outputs.v1");
            if (counts.Count == 0 || outputs == null)
            {
                report.Summary = Loc.Get("pack_recipes_missing");
                yield break;
            }
            var target = Runner.Target(Input, Storage.Read(Input));
            target.Rule = AreaPolicy.EffectiveRule(target.Rule, true);
            var loaded = ItemsIn(Input).ToList();
            long loadedCount = loaded.Sum(i => (long)i.unitCount);
            var loose = report.Items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason) &&
                ((NativeSource)i.Native).Grid != Output && !((NativeSource)i.Native).Item.IsTag("NOT_FOR_RESALE") &&
                AreaPolicy.Accepts(i, target)).ToList();
            report.Summary = Loc.Get("pack_no_batch");
            foreach (var group in loose.GroupBy(i => new { i.SourceKey, i.Facts.Id }))
            {
                string id = group.Key.Id;
                int count;
                if (!IsOpen || AutoPack) yield break;
                if (!counts.TryGetValue(id, out count) || loaded.Any(i => i.identifier != id) ||
                    !(outputs(id)?.Length > 0)) continue;

                int needed = MissingBatchUnits(count, loadedCount);
                if (needed == 0) break;
                if (group.Sum(i => (long)i.Remaining) < needed) continue;
                var plan = Plan(group, target, needed, new PreviewSpace(report));
                if (plan == null) continue;

                int moved = 0;
                foreach (var step in plan)
                {
                    if (!IsOpen || AutoPack || ItemsIn(Output).Any()) yield break;
                    var current = ItemsIn(Input).ToList();
                    if (current.Any(i => i.identifier != id)) yield break;
                    int request = Math.Min(step.Moved, MissingBatchUnits(count, current.Sum(i => (long)i.unitCount)));
                    if (request == 0) break;
                    var result = space.Put(step.Item, target, request);
                    if (result.Amount <= 0) break;
                    moved += result.Amount;
                    step.Item.Remaining -= result.Amount;
                    if (machine.uniqueId != 0) ModHelper.SetModData(Core.Id, OriginKey, Codec.List(new[] { id, group.Key.SourceKey }));
                    report.Summary = Loc.Get("pack_loaded", moved);
                    yield return new Receipt { Item = step.Item, Target = target, Moved = result.Amount, Reason = "reason_placed" };
                    if (result.Amount < request) break;
                }
                if (moved > 0) yield break;
            }
            if (loaded.Count != 0 && loaded.All(i => i.identifier == loaded[0].identifier) &&
                counts.TryGetValue(loaded[0].identifier, out int required) && MissingBatchUnits(required, loadedCount) == 0)
                report.Summary = Loc.Get("pack_ready");
        }

        internal static int MissingBatchUnits(int count, long existing)
        {
            return (int)Math.Max(0L, count - Math.Max(0L, existing));
        }

        internal static List<Receipt> Plan(IEnumerable<RouteItem> stock, RouteTarget target, int needed, IRouteSpace preview)
        {
            var plan = new List<Receipt>();
            foreach (var item in stock)
            {
                int available = item.Remaining;
                while (needed > 0 && available > 0)
                {
                    int amount = preview.Put(item, target, Math.Min(needed, available)).Amount;
                    if (amount <= 0) break;
                    plan.Add(new Receipt { Item = item, Moved = amount });
                    available -= amount;
                    needed -= amount;
                }
                if (needed == 0) return plan;
            }
            return null;
        }

        private IEnumerable<Receipt> ReturnPacks(RouteReport report, Dictionary<GameInventory, Rule> rules,
            List<RouteTarget> stores, LiveSpace space)
        {
            var origin = Codec.ReadList(machine.uniqueId == 0 ? "" : ModHelper.GetModData(Core.Id, OriginKey, ""));
            var primaryInput = ModHelper.Lookup<Func<string, string>>(ModId, "packaging.primary-input.v1");
            var originGrid = origin.Count == 2 ? rules.Keys.FirstOrDefault(g => Storage.Key(g) == origin[1] && Storage.Access(g).Insert) : null;
            RouteTarget home = originGrid == null ? null : Runner.Target(originGrid, rules[originGrid]);
            int moved = 0;
            foreach (var item in report.Items.Where(i => ((NativeSource)i.Native).Grid == Output && string.IsNullOrEmpty(i.HoldReason)))
            {
                var destinations = AreaPolicy.Destinations(item, stores, space);
                PreferOrigin(destinations, home, item, home != null && primaryInput?.Invoke(item.Facts.Id) == origin[0]);
                foreach (var target in destinations)
                {
                    if (!IsOpen || AutoPack || item.Remaining <= 0) break;
                    var result = space.Put(item, target, item.Remaining);
                    if (result.Amount <= 0) continue;
                    moved += result.Amount;
                    item.Remaining -= result.Amount;
                    report.Summary = Loc.Get("pack_returned", moved);
                    yield return new Receipt { Item = item, Target = target, Moved = result.Amount, Reason = "reason_placed" };
                }
            }
        }

        internal static void PreferOrigin(List<RouteTarget> destinations, RouteTarget origin, RouteItem item, bool sameRecipe)
        {
            if (!sameRecipe || origin == null || origin.Rule.Negative.Matches(item.Facts)) return;
            destinations.RemoveAll(a => a.Key == origin.Key);
            destinations.Insert(0, origin);
        }

        private static IEnumerable<GameItem> ItemsIn(GameGridInventory grid)
        {
            return grid.childItems.Where(i => i != null && i.parentInventory == grid && i.unitCount > 0);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SmartStash
{
    internal sealed class NativeSource
    {
        internal GameItem Item;
        internal GameInventory Grid;
    }
    internal sealed class RouteReport
    {
        internal bool Preview, Complete, Approximate, Packing;
        internal int Moved;
        internal string Summary = Loc.Get("run_waiting");
        internal List<RouteItem> Items = new List<RouteItem>();
        internal List<Receipt> Receipts = new List<Receipt>();
        internal EmporiumEntry Scene;
        internal PlayerStore Save;
        internal bool InStore;
        internal int Revision;
        internal int SourceCount, TargetCount;
#if STASH_PROFILE
        internal long ActiveTicks, PeakTicks, ScanTicks, FrameStart;
        internal int Frames;
        internal void RecordFrame()
        {
            long elapsed = Stopwatch.GetTimestamp() - FrameStart;
            ActiveTicks += elapsed;
            PeakTicks = Math.Max(PeakTicks, elapsed);
            Frames++;
            if (!Complete) return;
            double ms = 1000.0 / Stopwatch.Frequency;
            Core.Log($"[Perf] preview={Preview} packing={Packing} items={Items.Count} targets={TargetCount} moved={Moved} " +
                $"frames={Frames} scan={ScanTicks * ms:F2}ms route+move={(ActiveTicks - ScanTicks) * ms:F2}ms " +
                $"active={ActiveTicks * ms:F2}ms peak={PeakTicks * ms:F2}ms");
        }
#endif
        internal HashSet<string> ScannedKeys = new HashSet<string>(), SourceKeys = new HashSet<string>();
        internal StockOptions Options;
    }
    internal static class Runner
    {
        private static IEnumerator<Receipt> work;
        internal static RouteReport Report;
        private static string lastSummary;
        internal static string LastSummary { get { return lastSummary ?? Loc.Get("run_never"); } }
        internal static bool Busy { get { return work != null; } }
        internal static void Cancel()
        {
            if (work != null) work.Dispose(); work = null;
            if (Report != null && !Report.Complete) Report.Summary = Loc.Get("run_cancelled");
        }
        internal static void Clear() { Cancel(); Report = null; }
        internal static void Start() { if (!Busy) { Editor.Close(); Begin(false); } }
        internal static void Preview() { Begin(true); }
        internal static string AreaStatus(RouteReport report, string key)
        {
            if (!report.ScannedKeys.Contains(key)) return Loc.Get("run_area_missing");
            if (!report.SourceKeys.Contains(key)) return Loc.Get("run_area_not_source");
            var items = report.Items.Where(i => i.SourceKey == key).ToList();
            if (items.Count == 0) return Loc.Get("run_area_empty");
            int moved = report.Receipts.Where(r => r.Moved > 0 && r.Item.SourceKey == key).Sum(r => r.Moved);
            int left = items.Sum(i => i.Remaining);
            if (left == 0) return Loc.Get("run_area_moved", moved);
            var first = new Dictionary<RouteItem, string>();
            foreach (var receipt in report.Receipts)
            {
                if (receipt.Target == null || receipt.Moved != 0 || receipt.Item.SourceKey != key ||
                    string.IsNullOrEmpty(receipt.Reason) || receipt.Reason == "reason_mismatch" ||
                    receipt.Reason == "reason_excluded" || first.ContainsKey(receipt.Item)) continue;
                first[receipt.Item] = receipt.Reason;
            }
            var reasons = items.Where(i => i.Remaining > 0).GroupBy(i => i.HoldReason ??
                (first.TryGetValue(i, out var reason) ? reason : "reason_no_target"))
                .OrderByDescending(g => g.Sum(i => i.Remaining)).ToList();
            string detail = string.Join(" · ", reasons.Take(3).Select(g => $"{Loc.Get(g.Key)} ({g.Sum(i => i.Remaining)})"));
            return Loc.Get("run_area_remaining", moved, left) + " · " + detail + (reasons.Count > 3 ? " …" : "");
        }
        private static void Begin(bool preview)
        {
            if (Busy || EmporiumEntry.Instance == null || PlayerStore.Instance == null || (!preview && Editor.IsOpen)) return;
            if (!preview && Core.LegacyRunning)
            { Editor.Notice(Loc.Get("run_legacy")); return; }
            if (!preview) Storage.Migrate(); Settings.LoadStock();
            Report = new RouteReport { Preview = preview, Scene = EmporiumEntry.Instance, Save = PlayerStore.Instance, InStore = Storage.InStore, Revision = Storage.Revision, Options = Settings.StockSnapshot() };
            work = Gather(Report).GetEnumerator();
        }
        internal static void Tick()
        {
            if (!Busy) return;
            if (Report.Scene != EmporiumEntry.Instance || Report.Save != PlayerStore.Instance || Report.InStore != Storage.InStore || TransitUI.IsOpen)
            { Clear(); return; }
            long start = Stopwatch.GetTimestamp();
#if STASH_PROFILE
            Report.FrameStart = start;
#endif
            int steps = 0, transfers = 0;
            do
            {
                if (!work.MoveNext())
                {
                    work.Dispose(); work = null; Report.Complete = true;
                    int left = Report.Items.Sum(i => i.Remaining);
                    if (!Report.Packing)
                        Report.Summary = Report.SourceCount == 0 ? Loc.Get("run_no_sources") :
                            Report.TargetCount == 0 ? Loc.Get("run_no_targets") :
                            Loc.Get(Report.Preview ? "run_predicted" : "run_moved", Report.Moved, left);
                    if (Report.Approximate) Report.Summary += " " + Loc.Get("run_approximate");
                    lastSummary = Report.Summary; if (!Report.Preview) Core.Log(lastSummary);
#if STASH_PROFILE
                    Report.RecordFrame();
#endif
                    Editor.ReportChanged(); return;
                }
                Receipt receipt = work.Current;
                if (receipt != null)
                {
                    Report.Receipts.Add(receipt); Report.Moved += receipt.Moved;
                    if (receipt.Moved > 0) transfers++;
                }
                steps++;
                // Keep the transfer cap, but don't spend a frame on 24 cheap scan steps.
            } while (steps < 128 && transfers < 24 && Stopwatch.GetTimestamp() - start < Stopwatch.Frequency * 3 / 1000);
#if STASH_PROFILE
            Report.RecordFrame();
#endif
        }
        internal static RouteTarget Target(GameInventory grid, Rule rule, string key = null)
        {
            bool processing = MachineAreas.Input(grid);
            bool mouseTrap = MachineAreas.MouseTrap(grid);
            bool vending = Vending.Machine(grid) != null;
            bool fridge = Fridge.Smart(grid);
            return new RouteTarget
            {
                Key = key ?? Storage.Key(grid), Name = Storage.Display(grid, rule),
                Rule = AreaPolicy.EffectiveRule(rule, fridge || vending || processing, mouseTrap),
                Fallback = !processing && !fridge && !vending && rule.Positive.Kind == "all" && !rule.Positive.Not && rule.Positive.Children.Count == 0,
                Cold = fridge ? Fridge.Zone(grid) : ColdZone.None,
                Feed = MachineFeed.Read(grid, key ?? Storage.Key(grid)), ProcessingInput = processing, MouseTrap = mouseTrap, InputMachine = processing ? grid.GetParentItem() : null,
                Vending = vending, VendingPowered = vending && Vending.Powered(grid), Native = grid
            };
        }
        private static bool KeepContainer(GameItem item, HashSet<GameItem> parents, HashSet<string> openMaterials)
        {
            if (parents.Contains(item) || item.IsTag("LOU_TOY_BOX_TAG")) return true;
            // A detached view has no back-reference. Keep matching pack shells stationary during refill.
            return openMaterials.Count > 0 && openMaterials.Contains(MachineFeed.Primary(item.identifier));
        }
        private static IEnumerable<Receipt> Gather(RouteReport report)
        {
            var collected = Storage.Collect();
            var packer = report.Preview ? null : PackingMachine.FindOpen(collected);
            report.Packing = packer != null;
            if (report.Packing) report.Summary = Loc.Get("pack_window_closed");
            var keys = new Dictionary<GameInventory, string>();
            foreach (var grid in collected) keys[grid] = Storage.Key(grid);
            var keyed = collected.Where(g => keys[g] != null).OrderBy(g => keys[g], StringComparer.Ordinal).ToList();
            report.ScannedKeys = new HashSet<string>(keyed.Select(g => keys[g]));
            var grids = keyed.Where(g => report.Packing
                ? !Storage.IsSalesCounter(g) && PackingMachine.OrdinaryStorage(g)
                : !PackingMachine.Contains(g)).ToList();
            var rules = new Dictionary<GameInventory, Rule>();
            foreach (var grid in grids) { rules[grid] = Storage.Read(grid, keys[grid], report.Preview); yield return null; }
            var access = grids.ToDictionary(g => g, g => Storage.Access(g, keys[g]));
            var targets = grids.Where(g => !Storage.IsSalesCounter(g) && AreaPolicy.CanTarget(access[g], rules[g].Input, Fridge.Smart(g), Vending.Machine(g) != null, report.Options.Enabled, MachineAreas.Input(g)))
                .Select(g => Target(g, rules[g], keys[g])).ToList();
            bool vendingEnabled = targets.Any(t => t.Vending);
            bool rechillFromVending = !report.Packing && report.Options.RechillWarmFromVending && targets.Any(t => t.Cold != ColdZone.None);
            bool recallMarkupFromVending = !report.Packing && report.Options.RecallMarkupFromVending && targets.Any(t => !t.Vending && !t.ProcessingInput && !t.Printer);
            var sources = grids.Where(g => access[g].Remove && Storage.RemoveSupported(g)).ToList();
            if (packer != null && Storage.Access(packer.Output).Remove) sources.Add(packer.Output);
            if (packer != null && !keys.ContainsKey(packer.Output)) keys[packer.Output] = Storage.Key(packer.Output);
            var vendingSources = (rechillFromVending || recallMarkupFromVending)
                ? grids.Where(g => Vending.Machine(g) != null && !sources.Contains(g)).ToList()
                : new List<GameInventory>();
            report.SourceKeys = new HashSet<string>(sources.Select(g => keys[g]));
            report.SourceCount = sources.Count; report.TargetCount = targets.Count;
            var openMaterials = new HashSet<string>(grids.Where(MachineFeed.PackView).Select(MachineFeed.ViewMaterial));
            var parents = new HashSet<GameItem>(grids.Select(g => g.GetParentItem()).Where(Storage.IsContainerBody));
            foreach (var grid in sources.Concat(vendingSources).Concat(targets.Select(t => (GameInventory)t.Native)).Distinct())
            {
                GameItem p = grid.GetParentItem(); int depth = 0;
                while (p != null && depth++ < 64) { parents.Add(p); p = p.parentInventory == null ? null : p.parentInventory.GetParentItem(); }
            }
            MachineAreas.ConfigureTargets(targets);
            var protectedIds = new HashSet<string>(Storage.ProtectedIds(), StringComparer.Ordinal);
            bool needText = report.Packing || targets.Any(t => t.Rule.Uses("text"));
            bool needName = needText || targets.Any(t => t.Rule.Uses("name"));
            var seen = new HashSet<GameItem>();
            foreach (var source in sources)
            {
                string sourceKey = keys[source];
                ColdZone sourceCold = Fridge.Smart(source) ? Fridge.Zone(source) : ColdZone.None;
                var output = MachineAreas.Output(source) ? source.GetParentItem() : null;
                bool trap = MachineAreas.MouseTrap(source);
                foreach (var item in source.childItems.ToArray().Where(i => i != null).OrderBy(i => i.modifiedShape == null ? 0 : i.modifiedShape.minY)
                    .ThenBy(i => i.modifiedShape == null ? 0 : i.modifiedShape.minX).ThenBy(i => i.uniqueId))
                {
                    if (item.parentInventory != source || item.unitCount <= 0 || !MachineFeed.CanTake(source, item) || !seen.Add(item)) continue;
                    var types = new List<string>(item.GetGameItemType());
                    if (item.state != null && item.state.dict != null) types.AddRange(item.state.dict.Keys.Where(k => !types.Contains(k)));
                    string name = needName ? item.GetDisplayName(false) ?? item.identifier : item.identifier;
                    string hold = !Storage.Accessible(source, false) ? "reason_source_locked" : !GeneralHelper.IsItemEffectivelyOwned(item) ? "reason_not_owned" :
                        ItemPinHelper.IsPinned(item) ? "reason_pinned" : protectedIds.Contains(item.identifier) ? "reason_protected" : KeepContainer(item, parents, openMaterials) ? "reason_container" : null;
                    string text = !needText ? "" : name + " " + item.identifier + " " + item.shortDescription + " " + item.longDescription + " " + string.Join(" ", types.ToArray());
                    if (vendingEnabled) Vending.AddStockTags(item, types);
                    int price = vendingEnabled ? VendingMachineHelper.GetVendingPrice(item) : 0;
                    int marketMod = vendingEnabled ? MarketEvents.ItemModifier(item) : 0;
                    report.Items.Add(new RouteItem { Token = sourceKey + ":" + item.uniqueId, SourceKey = sourceKey,
                        Facts = new FilterFacts { Id = item.identifier, Name = name, Types = types, Text = text },
                        HoldReason = hold, Units = item.unitCount, Remaining = item.unitCount, Price = price,
                        MarketMod = marketMod, Multiplier = vendingEnabled ? Vending.Multiplier(item, price) : 0,
                        ChillBonus = Fridge.Bonus(item, ColdZone.Chill), FreezeBonus = Fridge.Bonus(item, ColdZone.Freeze),
                        SourceCold = sourceCold, ColdReady = Fridge.Ready(item, sourceCold),
                        OutputMachine = output, SourceMouseTrap = trap,
                        Sellable = price > 0 && !HopperHelper.IsHopper(item), Native = new NativeSource { Item = item, Grid = source } });
                    yield return null;
                }
            }
            foreach (var source in vendingSources)
            {
                string sourceKey = keys[source];
                foreach (var item in source.childItems.ToArray().Where(i => i != null).OrderBy(i => i.modifiedShape == null ? 0 : i.modifiedShape.minY)
                    .ThenBy(i => i.modifiedShape == null ? 0 : i.modifiedShape.minX).ThenBy(i => i.uniqueId))
                {
                    if (item.parentInventory != source || item.unitCount <= 0 || !MachineFeed.CanTake(source, item) || !seen.Add(item)) continue;
                    int chillBonus = Fridge.Bonus(item, ColdZone.Chill);
                    int freezeBonus = Fridge.Bonus(item, ColdZone.Freeze);
                    bool shouldRechill = rechillFromVending && (chillBonus > 0 || freezeBonus > 0) && !Fridge.Ready(item, ColdZone.None);
                    int marketMod = recallMarkupFromVending ? MarketEvents.ItemModifier(item) : 0;
                    bool shouldRecallMarkup = recallMarkupFromVending && MarketEvents.ShouldRecallFromVending(marketMod, true);
                    if (!shouldRechill && !shouldRecallMarkup) continue;
                    var types = new List<string>(item.GetGameItemType());
                    if (item.state != null && item.state.dict != null) types.AddRange(item.state.dict.Keys.Where(k => !types.Contains(k)));
                    string name = needName ? item.GetDisplayName(false) ?? item.identifier : item.identifier;
                    string hold = !Storage.Accessible(source, false) ? "reason_source_locked" : !GeneralHelper.IsItemEffectivelyOwned(item) ? "reason_not_owned" :
                        ItemPinHelper.IsPinned(item) ? "reason_pinned" : protectedIds.Contains(item.identifier) ? "reason_protected" : KeepContainer(item, parents, openMaterials) ? "reason_container" : null;
                    string text = !needText ? "" : name + " " + item.identifier + " " + item.shortDescription + " " + item.longDescription + " " + string.Join(" ", types.ToArray());
                    report.Items.Add(new RouteItem { Token = sourceKey + ":" + item.uniqueId, SourceKey = sourceKey,
                        Facts = new FilterFacts { Id = item.identifier, Name = name, Types = types, Text = text },
                        HoldReason = hold, Units = item.unitCount, Remaining = item.unitCount, MarketMod = marketMod,
                        ChillBonus = chillBonus, FreezeBonus = freezeBonus,
                        SourceCold = ColdZone.None, ColdReady = false, SourceVending = true,
                        VendingRechillOnly = shouldRechill && !shouldRecallMarkup,
                        Native = new NativeSource { Item = item, Grid = source } });
                    yield return null;
                }
            }
#if STASH_PROFILE
            report.ScanTicks = report.ActiveTicks + (Stopwatch.GetTimestamp() - report.FrameStart);
#endif
            if (packer != null)
            {
                foreach (var receipt in packer.Move(report, rules, targets, new LiveSpace())) yield return receipt;
                yield break;
            }
            StockOptions options = report.Options;
            IRouteSpace space = report.Preview ? (IRouteSpace)new PreviewSpace(report) : new LiveSpace();
            foreach (Receipt receipt in AreaPolicy.Sort(report.Items, targets, space, options, cooperative: true)) yield return receipt;
        }
    }
    internal sealed class LiveSpace : IRouteSpace
    {
        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            var source = (NativeSource)item.Native; var grid = (GameInventory)target.Native;
            bool vendingRechill = item.SourceVending && item.VendingRechillOnly && target.Cold != ColdZone.None;
            bool vendingRecall = item.SourceVending && !item.VendingRechillOnly && !target.Vending;
            if (Storage.IsSalesCounter(grid) || (!(vendingRechill || vendingRecall) && !Storage.Access(source.Grid).Remove) || !Storage.Access(grid).Insert)
                return new Placement { Reason = "reason_permission" };
            if (source.Item.parentInventory != source.Grid || !GeneralHelper.IsItemEffectivelyOwned(source.Item) || ItemPinHelper.IsPinned(source.Item) ||
                !Storage.Accessible(source.Grid, false)) return new Placement { Reason = "reason_source_changed" };
            if (MachineFeed.PackView(grid) && (Storage.Key(grid) != target.Key || !(grid.parent is PixelWindow view) || !view.IsVisible()))
                return new Placement { Reason = "reason_target_locked" };
            if (!MachineFeed.CanTake(source.Grid, source.Item) || !AreaPolicy.StateMatches(item, target))
                return new Placement { Reason = "reason_mismatch" };
            if (!Storage.Accessible(grid, true)) return new Placement { Reason = "reason_target_locked" };
            // Sorting spans frames. A removed or switched chip invalidates the queued move.
            if (target.Printer && (!PrinterPlanner.HasRecipe(target) ||
                MachineAreas.ActiveRecipeId(MachineAreas.PrinterChip(grid)) != target.PrinterRecipeKey))
                return new Placement { Reason = PrinterPlanner.ReasonNoChip };
            if (target.Vending && item.ColdReady && (!Vending.Powered(grid) || !Fridge.Ready(source.Item, item.SourceCold)))
                return new Placement { Reason = "reason_cold_changed" };
            if (vendingRechill && Fridge.Ready(source.Item, ColdZone.None))
                return new Placement { Reason = "reason_cold_changed" };
            if (vendingRecall && MarketEvents.ItemModifier(source.Item) <= 0)
                return new Placement { Reason = "reason_source_changed" };
            if (GraphUtils.FindParentEquals(grid, source.Item)) return new Placement { Reason = "reason_self" };
            requested = Math.Min(requested, source.Item.unitCount);
            if (requested <= 0) return new Placement { Reason = "reason_quantity" };
            int left = GraphUtils.TryAcceptAll(grid, source.Item, requested);
            return new Placement { Amount = Math.Max(0, requested - left), Reason = "reason_native_rejection" };
        }
        public int Existing(RouteTarget target, string id)
        { var grid = (GameInventory)target.Native; return grid.childItems.Where(i => i != null && i.parentInventory == grid && i.identifier == id).Sum(i => i.unitCount); }
    }
}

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
        internal bool Preview, Complete, Approximate;
        internal int Moved;
        internal string Summary = "正在计算…";
        internal List<RouteItem> Items = new List<RouteItem>();
        internal List<Receipt> Receipts = new List<Receipt>();
        internal EmporiumEntry Scene;
        internal PlayerStore Save;
        internal bool InStore;
        internal int Revision;
        internal int SourceCount, TargetCount;
        internal HashSet<string> ScannedKeys = new HashSet<string>(), SourceKeys = new HashSet<string>();
        internal StockOptions Options;
    }
    internal static class Runner
    {
        private static IEnumerator<Receipt> work;
        internal static RouteReport Report;
        internal static string LastSummary = "尚未执行智能归仓。";
        internal static bool Busy { get { return work != null; } }
        internal static void Cancel()
        {
            if (work != null) work.Dispose(); work = null;
            if (Report != null && !Report.Complete) Report.Summary = "任务已取消；请重新预览。";
        }
        internal static void Clear() { Cancel(); Report = null; }
        internal static void Start() { if (!Busy) { Editor.Close(); Begin(false); } }
        internal static void Preview() { Begin(true); }
        internal static string AreaStatus(RouteReport report, string key)
        {
            if (!report.ScannedKeys.Contains(key)) return "未从店内物品列表找到此区域";
            if (!report.SourceKeys.Contains(key)) return "此区域未作为拿出来源";
            var items = report.Items.Where(i => i.SourceKey == key).ToList();
            if (items.Count == 0) return "此区域没有可归类的物品";
            int moved = report.Receipts.Where(r => r.Moved > 0 && r.Item.SourceKey == key).Sum(r => r.Moved);
            int left = items.Sum(i => i.Remaining);
            if (left == 0) return "已移出 " + moved + " 件";
            var reasons = items.Where(i => i.Remaining > 0).GroupBy(i => i.HoldReason ?? report.Receipts
                .Where(r => r.Item == i && r.Target != null && r.Moved == 0).Select(r => r.Reason)
                .FirstOrDefault(r => !string.IsNullOrEmpty(r) && r != "接收条件不符" && r != "本位置排除") ?? "没有匹配且允许放入的接收区")
                .OrderByDescending(g => g.Sum(i => i.Remaining)).ToList();
            return "已移出 " + moved + " 件，剩余 " + left + " 件：" + string.Join("；", reasons.Take(3).Select(g => g.Key + "（" + g.Sum(i => i.Remaining) + " 件）").ToArray()) + (reasons.Count > 3 ? "等" : "");
        }
        private static void Begin(bool preview)
        {
            if (Busy || EmporiumEntry.Instance == null || PlayerStore.Instance == null || (!preview && Editor.IsOpen)) return;
            if (!preview && Core.LegacyRunning)
            { Editor.Notice("请停用原版一键归仓及两个伴随补丁，再使用智能归仓。"); return; }
            if (!preview) Storage.Migrate(); Settings.LoadStock();
            Report = new RouteReport { Preview = preview, Scene = EmporiumEntry.Instance, Save = PlayerStore.Instance, InStore = Storage.InStore, Revision = Storage.Revision, Options = Settings.StockSnapshot() };
            work = Gather(Report).GetEnumerator();
        }
        internal static void Tick()
        {
            if (!Busy) return;
            if (Report.Scene != EmporiumEntry.Instance || Report.Save != PlayerStore.Instance || Report.InStore != Storage.InStore || TransitUI.IsOpen)
            { Clear(); return; }
            var timer = Stopwatch.StartNew(); int steps = 0;
            do
            {
                if (!work.MoveNext())
                {
                    work.Dispose(); work = null; Report.Complete = true;
                    int left = Report.Items.Sum(i => i.Remaining);
                    Report.Summary = Report.SourceCount == 0 ? "没有允许拿出的可用位置。按反引号打开设置，分别选择允许放入、允许拿出。" :
                        Report.TargetCount == 0 ? "没有允许放入且已指定用途的可用位置，物品保持原位。" :
                        (Report.Preview ? "预计归类 " : "已归类 ") + Report.Moved + " 件；其余 " + left + " 件保持原位。" +
                        (Report.Approximate ? " 部分特殊位置无法精确模拟，已在路径标注。" : "");
                    LastSummary = Report.Summary; if (!Report.Preview) Core.Log(LastSummary);
                    Editor.ReportChanged(); return;
                }
                Receipt receipt = work.Current;
                if (receipt != null) { Report.Receipts.Add(receipt); Report.Moved += receipt.Moved; }
                steps++;
            } while (steps < 24 && timer.Elapsed.TotalMilliseconds < 3);
        }
        private static IEnumerable<Receipt> Gather(RouteReport report)
        {
            var grids = Storage.Collect().Where(g => Storage.Key(g) != null).OrderBy(Storage.Key, StringComparer.Ordinal).ToList();
            report.ScannedKeys = new HashSet<string>(grids.Select(Storage.Key));
            var rules = new Dictionary<GameInventory, Rule>();
            foreach (var grid in grids) { rules[grid] = Storage.Read(grid); yield return null; }
            var access = grids.ToDictionary(g => g, Storage.Access);
            var targets = grids.Where(g => AreaPolicy.CanTarget(access[g], rules[g].Input, Fridge.Smart(g), Vending.Machine(g) != null, report.Options.Enabled, MachineAreas.Input(g)))
                .Select(g => new RouteTarget { Key = Storage.Key(g), Name = Storage.Display(g, rules[g]), Rule = AreaPolicy.EffectiveRule(rules[g], Fridge.Smart(g) || Vending.Machine(g) != null || MachineAreas.Input(g)),
                    Fallback = !MachineAreas.Input(g) && !Fridge.Smart(g) && Vending.Machine(g) == null && rules[g].Positive.Kind == "all" && !rules[g].Positive.Not && rules[g].Positive.Children.Count == 0,
                    Cold = Fridge.Smart(g) ? Fridge.Zone(g) : ColdZone.None,
                    ProcessingInput = MachineAreas.Input(g), InputMachine = MachineAreas.Input(g) ? g.GetParentItem() : null,
                    Vending = Vending.Machine(g) != null, VendingPowered = Vending.Machine(g) != null && Vending.Powered(g), Native = g }).ToList();
            var sources = grids.Where(g => access[g].Remove && Storage.RemoveSupported(g)).ToList();
            report.SourceKeys = new HashSet<string>(sources.Select(Storage.Key));
            report.SourceCount = sources.Count; report.TargetCount = targets.Count;
            var parents = new HashSet<GameItem>(grids.Select(g => g.GetParentItem()).Where(Storage.IsContainerBody));
            foreach (var grid in sources.Concat(targets.Select(t => (GameInventory)t.Native)).Distinct())
            {
                GameItem p = grid.GetParentItem(); int depth = 0;
                while (p != null && depth++ < 64) { parents.Add(p); p = p.parentInventory == null ? null : p.parentInventory.GetParentItem(); }
            }
            List<string> protectedIds = Storage.ProtectedIds();
            var seen = new HashSet<GameItem>();
            foreach (var source in sources)
                foreach (var item in source.childItems.ToArray().Where(i => i != null).OrderBy(i => i.modifiedShape == null ? 0 : i.modifiedShape.minY)
                    .ThenBy(i => i.modifiedShape == null ? 0 : i.modifiedShape.minX).ThenBy(i => i.uniqueId))
                {
                    if (item.parentInventory != source || item.unitCount <= 0 || !seen.Add(item)) continue;
                    var types = new List<string>(item.GetGameItemType());
                    if (item.state != null && item.state.dict != null) types.AddRange(item.state.dict.Keys.Where(k => !types.Contains(k)));
                    string name = item.GetDisplayName(false) ?? item.identifier;
                    string hold = !Storage.Accessible(source, false) ? "来源上锁或无法访问" : !GeneralHelper.IsItemEffectivelyOwned(item) ? "非己方物品，不搬运" :
                        ItemPinHelper.IsPinned(item) ? "物品已固定" : protectedIds.Contains(item.identifier) ? "全局保护清单" : parents.Contains(item) ? "保留容器本体" : null;
                    int price = VendingMachineHelper.GetVendingPrice(item);
                    ColdZone sourceCold = Fridge.Smart(source) ? Fridge.Zone(source) : ColdZone.None;
                    report.Items.Add(new RouteItem { Token = Storage.Key(source) + ":" + item.uniqueId, SourceKey = Storage.Key(source),
                        Facts = new FilterFacts { Id = item.identifier, Name = name, Types = types, Text = name + " " + item.identifier + " " + item.shortDescription + " " + item.longDescription + " " + string.Join(" ", types.ToArray()) },
                        HoldReason = hold, Units = item.unitCount, Remaining = item.unitCount, Price = price, Multiplier = Vending.Multiplier(item, price),
                        ChillBonus = Fridge.Bonus(item, ColdZone.Chill), FreezeBonus = Fridge.Bonus(item, ColdZone.Freeze),
                        SourceCold = sourceCold, ColdReady = Fridge.Ready(item, sourceCold),
                        OutputMachine = MachineAreas.Output(source) ? source.GetParentItem() : null,
                        Sellable = price > 0 && !HopperHelper.IsHopper(item), Native = new NativeSource { Item = item, Grid = source } });
                    yield return null;
                }
            StockOptions options = report.Options;
            IRouteSpace space = report.Preview ? (IRouteSpace)new PreviewSpace(report) : new LiveSpace();
            foreach (Receipt receipt in AreaPolicy.Sort(report.Items, targets, space, options)) yield return receipt;
        }
    }
    internal sealed class LiveSpace : IRouteSpace
    {
        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            var source = (NativeSource)item.Native; var grid = (GameInventory)target.Native;
            if (!Storage.Access(source.Grid).Remove || !Storage.Access(grid).Insert)
                return new Placement { Reason = "此位置未允许拿出或放入" };
            if (source.Item.parentInventory != source.Grid || !GeneralHelper.IsItemEffectivelyOwned(source.Item) || ItemPinHelper.IsPinned(source.Item) ||
                !Storage.Accessible(source.Grid, false)) return new Placement { Reason = "来源物品状态已变化" };
            if (!Storage.Accessible(grid, true)) return new Placement { Reason = "位置上锁或无法访问" };
            if (target.Vending && item.ColdReady && (!Vending.Powered(grid) || !Fridge.Ready(source.Item, item.SourceCold)))
                return new Placement { Reason = "售货机缺电或冷藏加成已失效，保留成品" };
            if (GraphUtils.FindParentEquals(grid, source.Item)) return new Placement { Reason = "不能把容器放进自身" };
            requested = Math.Min(requested, source.Item.unitCount);
            if (requested <= 0) return new Placement { Reason = "来源数量已变化" };
            int left = GraphUtils.TryAcceptAll(grid, source.Item, requested);
            return new Placement { Amount = Math.Max(0, requested - left), Reason = "空间不足、形状放不下或原生条件拒收" };
        }
        public int Existing(RouteTarget target, string id)
        { var grid = (GameInventory)target.Native; return grid.childItems.Where(i => i != null && i.parentInventory == grid && i.identifier == id).Sum(i => i.unitCount); }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using SmartStash;

internal static class RoutingTests
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static FilterNode Leaf(string kind, string value, bool not = false) { return new FilterNode { Kind = kind, Value = value, Not = not }; }
    private static FilterNode Group(string kind, params FilterNode[] children) { return new FilterNode { Kind = kind, Children = children.ToList() }; }
    private static RouteItem Item(string id, int units, params string[] types)
    {
        return new RouteItem { Token = id, SourceKey = "source", Facts = new FilterFacts { Id = id, Name = id, Text = id, Types = types.ToList() },
            Units = units, Remaining = units, Sellable = true, Price = 10, Multiplier = 1 };
    }
    private static RouteTarget Target(string key, FilterNode condition = null)
    {
        return new RouteTarget { Key = key, Name = key, Rule = new Rule { Input = true, Receive = condition ?? Group("all"), Reject = Group("any") } };
    }
    private sealed class Space : IRouteSpace
    {
        internal Dictionary<string, int> Free = new Dictionary<string, int>();
        internal Dictionary<string, int> Stock = new Dictionary<string, int>();
        internal HashSet<string> Rejected = new HashSet<string>();
        internal bool CreditSources;
        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            if (Rejected.Contains(target.Key + ":" + item.Facts.Id)) return new Placement { Reason = "原生条件拒收" };
            int n; Free.TryGetValue(target.Key, out n); n = Math.Min(n, requested); Free[target.Key] -= n;
            string key = target.Key + ":" + item.Facts.Id; int existing; Stock.TryGetValue(key, out existing); Stock[key] = existing + n;
            if (CreditSources && Free.ContainsKey(item.SourceKey))
            {
                Free[item.SourceKey] += n;
                string from = item.SourceKey + ":" + item.Facts.Id; int count; Stock.TryGetValue(from, out count); Stock[from] = Math.Max(0, count - n);
            }
            return new Placement { Amount = n, Reason = "无空间" };
        }
        public int Existing(RouteTarget target, string id) { int count; Stock.TryGetValue(target.Key + ":" + id, out count); return count; }
    }
    private static List<Receipt> Run(List<RouteItem> items, List<RouteTarget> targets, Space s, StockOptions options = null)
    { return Routing.Run(items, targets, s, options ?? new StockOptions()).ToList(); }
    internal static int RunAll()
    {
        Filters(); IndexedRouting(); Routes(); Ordering(); Areas(); Categories(); ColdStorage(); ColdPipeline(); AccessPermissions(); InitialAccess(); ProcessingPriority(); YeastPriority(); PackingBatches(); return checks;
    }
    private static void PackingBatches()
    {
        const string paper = "supplies\ttoilet_paper\t厕纸\tToilet Paper\tactive\t6\t6\t4\ttoilet_paper_pack\t\tHOUSEHOLD_GOOD";
        const string grid = "food\tfish\t鱼\tFish\tactive\t6\t6\t4\tfish_pack\t\tFOOD\t\tsmall_fish\t8x4";
        const string pitcher = "supplies\tfilter\t滤芯\tFilter\tactive\t6\t\t\tfilter\tartisan_workshop_large_water_filter\tFILTER";
        var quantities = PackingMachine.ReadBatchCounts(paper + "\r\n" + grid + "\n" + pitcher + "\n" + paper.Replace("toilet_paper", "soap").Replace("active", "deferred"));
        Check(quantities.Count == 1 && quantities["toilet_paper"] == 6, "TSV supplies counts for active fixed-count packing only");
        Check(PackingMachine.ReadBatchCounts(paper + "\n" + paper).Count == 0, "duplicate recipe rows disable automatic filling rather than choosing an ambiguous count");
        Check(PackingMachine.MissingBatchUnits(6, 2) == 4 && PackingMachine.MissingBatchUnits(6, 9) == 0, "input stock counts toward one batch without overfilling");

        var first = Item("toilet_paper", 3);
        var second = Item("toilet_paper", 30);
        var input = Target("packer");
        var room = new Space { Free = { [input.Key] = 30 } };
        var plan = PackingMachine.Plan(new[] { first, second }, input, 6, room);
        Check(plan.Count == 2 && plan[0].Moved == 3 && plan[1].Moved == 3 && second.Remaining == 30,
            "a batch takes exactly six from separate stacks without moving items during preflight");
        Check(PackingMachine.Plan(new[] { second }, input, 4, new Space { Free = { [input.Key] = 30 } }).Sum(step => step.Moved) == 4,
            "preloaded items only need the missing quantity");
        Check(PackingMachine.Plan(new[] { first }, input, 6, new Space { Free = { [input.Key] = 30 } }) == null &&
            PackingMachine.Plan(new[] { second }, input, 6, new Space { Free = { [input.Key] = 5 } }) == null,
            "a short source or full input never schedules a partial batch");

        var packed = Item("toilet_paper_pack", 1, "HOUSEHOLD_GOOD");
        var original = Target("original");
        var other = Target("other");
        var destinations = new List<RouteTarget> { other, original };
        PackingMachine.PreferOrigin(destinations, original, packed, true);
        Check(destinations.Count == 2 && destinations[0] == original, "matching finished packs prefer the original storage without duplicating it");
        destinations = new List<RouteTarget> { other };
        PackingMachine.PreferOrigin(destinations, original, packed, false);
        Check(destinations.Count == 1 && destinations[0] == other, "unrelated packs do not inherit the last batch's source");
        original.Rule.Reject = Leaf("item", "toilet_paper_pack");
        PackingMachine.PreferOrigin(destinations, original, packed, true);
        Check(destinations.Count == 1 && destinations[0] == other, "source exclusions still apply to returns");
    }
    private static void InitialAccess()
    {
        var fridge = AreaAccess.Initial(true, false, false);
        var vending = AreaAccess.Initial(false, true, false);
        var output = AreaAccess.Initial(false, false, true);
        var ordinary = AreaAccess.Initial(false, false, false);
        var crate = AreaAccess.Initial(false, false, false, true);
        Check(fridge.Insert && fridge.Remove, "smart fridge preset enables refill and finished export together");
        Check(vending.Insert && !vending.Remove, "vending preset only enables stock insertion");
        Check(!output.Insert && output.Remove, "production output preset only enables product collection");
        Check(!ordinary.Insert && !ordinary.Remove, "ordinary inventories and unconfigured machine inputs stay disabled");
        Check(!crate.Insert && crate.Remove, "opened supply crate defaults only to removal so loot can be classified without receiving more goods");
        Check(!AreaAccess.Initial(false, true, true).Remove, "vending identity never defaults to removal even with output role");
        foreach (var preset in new[] { fridge, vending, output, ordinary, crate })
        {
            var initial = AreaAccess.Resolve(null, preset);
            Check(initial.Insert == preset.Insert && initial.Remove == preset.Remove, "only missing saved choice adopts location preset");
            for (int bits = 0; bits < 4; bits++)
            {
                var saved = new AreaAccess { Insert = (bits & 1) != 0, Remove = (bits & 2) != 0 };
                var resolved = AreaAccess.Resolve(saved.Serialize(), preset);
                Check(resolved.Insert == saved.Insert && resolved.Remove == saved.Remove, "manual action combination overrides every preset, including both explicitly off");
            }
            foreach (string broken in new[] { "", "broken", "v1~1", "v1~true~true" })
            {
                var denied = AreaAccess.Resolve(broken, preset);
                Check(!denied.Insert && !denied.Remove, "malformed saved choice fails closed rather than reopening preset actions");
            }
        }
        var separate = AreaAccess.Resolve(null, fridge); separate.Insert = false;
        Check(fridge.Insert && fridge.Remove && separate.Remove, "editing one area never changes preset or other action");
        var restored = AreaAccess.Resolve(separate.Serialize(), fridge);
        Check(!restored.Insert && restored.Remove, "manually disabled refill remains disabled while export stays on");
    }
    private static void ProcessingPriority()
    {
        var furnace = Target("furnace", Leaf("item", "ore")); furnace.ProcessingInput = true; furnace.InputMachine = new object();
        var store = Target("materials", Leaf("type", "MATERIAL"));
        var vending = Target("vending", Leaf("item", "ore")); vending.Vending = true;
        var ore = Item("ore", 5, "MATERIAL"); ore.SourceKey = "materials";
        var space = new Space { Free = new Dictionary<string, int> { { "furnace", 2 }, { "materials", 10 }, { "vending", 10 } } };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { ore }, new List<RouteTarget> { store, vending, furnace }, space, new StockOptions { Enabled = true, HighCap = 1 }).ToList();
        var moves = receipts.Where(r => r.Moved > 0).ToList();
        Check(moves[0].Target == furnace && moves[0].Moved == 2, "processing input precedes vending and already-matching warehouse");
        Check(moves.Where(r => r.Target == vending).Sum(r => r.Moved) == 1 && ore.Remaining == 2, "machine overflow can restock vending while correct warehouse remainder stays put");
        ore = Item("ore", 1, "MATERIAL"); ore.SourceKey = "materials"; space.Free["furnace"] = 0;
        receipts = AreaPolicy.Sort(new List<RouteItem> { ore }, new List<RouteTarget> { furnace, store }, space, new StockOptions()).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "full processing machine preserves goods already in appropriate storage");
        ore = Item("ore", 1, "MATERIAL"); space.Free["furnace"] = 0;
        receipts = AreaPolicy.Sort(new List<RouteItem> { ore }, new List<RouteTarget> { furnace, store }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == store, "failed machine intake falls through to ordinary storage");
        var product = Item("ingot", 1, "MATERIAL"); product.OutputMachine = furnace.InputMachine; space.Free["furnace"] = 5;
        receipts = AreaPolicy.Sort(new List<RouteItem> { product }, new List<RouteTarget> { furnace, store }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == store, "machine product does not loop into same machine's material intake");
        var nextMachine = Target("next", Leaf("type", "MATERIAL")); nextMachine.ProcessingInput = true; nextMachine.InputMachine = new object(); space.Free["next"] = 5;
        product = Item("ingot", 1, "MATERIAL"); product.OutputMachine = furnace.InputMachine;
        receipts = AreaPolicy.Sort(new List<RouteItem> { product }, new List<RouteTarget> { furnace, nextMachine, store }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == nextMachine, "product may feed a different explicitly enabled processing machine");
        furnace.Rule.Reject = Leaf("item", "ore"); ore = Item("ore", 1, "MATERIAL");
        receipts = AreaPolicy.Sort(new List<RouteItem> { ore }, new List<RouteTarget> { furnace, store }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == store, "processing priority never bypasses local exclusions");
    }
    private static void YeastPriority()
    {
        var daily = Target("daily", Leaf("type", "HOUSEHOLD_GOOD"));
        var brewing = Target("brewing"); brewing.ProcessingInput = true; brewing.InputMachine = new object();
        var original = new Rule { Receive = new FilterNode() };
        brewing.Rule = AreaPolicy.EffectiveRule(original, true);
        var yeast = Item("wine_yeast", 3, "HOUSEHOLD_GOOD", "WINE_YEAST_TAG"); yeast.SourceKey = "daily";
        var space = new Space { Free = new Dictionary<string, int> { { "daily", 10 }, { "brewing", 2 } } };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { yeast }, new List<RouteTarget> { daily, brewing }, space, new StockOptions()).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "unrestricted machine cannot drain a matching household area");
        brewing.Rule = new Rule { Input = true, Receive = Leaf("item", "wine_yeast") };
        yeast.HoldReason = null;
        receipts = AreaPolicy.Sort(new List<RouteItem> { yeast }, new List<RouteTarget> { daily, brewing }, space, new StockOptions()).ToList();
        Check(receipts.Where(r => r.Moved > 0).Single().Target == brewing && yeast.Remaining == 1, "household yeast already in daily storage refills native processing first and leaves overflow in place");
        Check(!original.Input && original.Positive.Children.Count == 0 && original.Positive.Kind == "any", "automatic processing rule never rewrites saved unassigned classification");
        yeast = Item("wine_yeast", 1, "HOUSEHOLD_GOOD", "WINE_YEAST_TAG");
        space.Free["brewing"] = 2; space.Rejected.Add("brewing:wine_yeast");
        receipts = AreaPolicy.Sort(new List<RouteItem> { yeast }, new List<RouteTarget> { daily, brewing }, space, new StockOptions()).ToList();
        Check(receipts.Any(r => r.Target == brewing && r.Moved == 0 && r.Reason == "原生条件拒收") && receipts.Single(r => r.Moved > 0).Target == daily, "native processing rejection falls through to daily storage");
        space.Rejected.Clear();
        original.Reject = Leaf("name", "wine_yeast"); brewing.Rule = AreaPolicy.EffectiveRule(original, true);
        yeast = Item("wine_yeast", 1, "HOUSEHOLD_GOOD", "WINE_YEAST_TAG"); yeast.SourceKey = "daily";
        receipts = AreaPolicy.Sort(new List<RouteItem> { yeast }, new List<RouteTarget> { daily, brewing }, space, new StockOptions()).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "automatic yeast refill still respects exact-name local exclusion");
        original.Input = true; original.Receive = Leaf("type", "MATERIAL"); original.Reject = new FilterNode();
        brewing.Rule = AreaPolicy.EffectiveRule(original, true);
        Check(!AreaPolicy.Accepts(yeast, brewing), "explicit processing category limit is retained instead of silently widened");
        yeast.HoldReason = "全局保护清单";
        brewing.Rule = AreaPolicy.EffectiveRule(new Rule(), true);
        receipts = AreaPolicy.Sort(new List<RouteItem> { yeast }, new List<RouteTarget> { daily, brewing }, space, new StockOptions()).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "processing priority cannot take globally protected yeast");
        var vending = Target("vending"); vending.Vending = true; space.Free["vending"] = 10;
        yeast = Item("wine_yeast", 1, "HOUSEHOLD_GOOD", "WINE_YEAST_TAG");
        receipts = AreaPolicy.Sort(new List<RouteItem> { yeast }, new List<RouteTarget> { vending, daily }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == daily, "disabled vending never acts as unlimited ordinary storage for unprocessed goods");
        Check(!AreaPolicy.CanTarget(new AreaAccess { Insert = true }, true, false, true, false), "ordinary category choice cannot override global vending pause");
    }
    private static void AccessPermissions()
    {
        foreach (string raw in new[] { null, "", "v1~true~1", "v1~1", "v2~1~1", "v1~1~1~extra" })
        {
            var denied = AreaAccess.Parse(raw);
            Check(!denied.Insert && !denied.Remove, "missing or malformed explicit permissions deny both actions");
            Check(!AreaPolicy.CanTarget(denied, true, true, true, true), "category rules and special machines cannot bypass default insert denial");
        }
        for (int bits = 0; bits < 4; bits++)
        {
            var access = new AreaAccess { Insert = (bits & 1) != 0, Remove = (bits & 2) != 0 };
            var loaded = AreaAccess.Parse(access.Serialize());
            Check(loaded.Insert == access.Insert && loaded.Remove == access.Remove, "two independent permission bits survive roundtrip");
            Check(AreaPolicy.CanTarget(loaded, true, false, false, false) == access.Insert, "ordinary insert permission does not depend on removal permission");
            Check(AreaPolicy.SafeSource(loaded.Remove, false, false, false, false) == access.Remove, "ordinary removal permission does not depend on insert permission");
            Check(AreaPolicy.CanTarget(loaded, false, true, false, false) == access.Insert, "fridge auto policy requires insert permission");
            Check(AreaPolicy.CanTarget(loaded, false, false, true, true) == access.Insert, "vending auto policy requires insert permission");
            Check(AreaPolicy.CanTarget(loaded, false, false, false, false, true) == access.Insert, "processing auto policy requires insert permission without a redundant category selection");
            loaded.Insert = !loaded.Insert;
            Check(loaded.Remove == access.Remove, "changing insert permission preserves removal permission");
        }
        var configured = new Rule { Input = true, Output = true, Receive = Leaf("type", "FOOD") };
        var freshAccess = AreaAccess.Parse(configured.Serialize());
        Check(!freshAccess.Insert && !freshAccess.Remove, "legacy rule flags do not authorize either action");
        AreaFilters.ToggleType(configured, "MEDICAL");
        Check(!freshAccess.Insert && !freshAccess.Remove, "selecting categories does not silently grant permissions");
        var chill = Target("chill"); chill.Cold = ColdZone.Chill;
        var vending = Target("vending"); vending.Vending = true;
        var food = Target("food", Leaf("type", "FOOD"));
        var accessByKey = new Dictionary<string, AreaAccess> {
            { "chill", new AreaAccess { Remove = true } }, { "vending", new AreaAccess { Insert = true } }, { "food", new AreaAccess { Insert = true } }
        };
        var targets = new[] { chill, vending, food }.Where(t => AreaPolicy.CanTarget(accessByKey[t.Key], t.Rule.Input, t.Cold != ColdZone.None, t.Vending, true)).ToList();
        var finished = Item("drink", 3, "FOOD"); finished.SourceKey = "chill"; finished.SourceCold = ColdZone.Chill; finished.ColdReady = true; finished.ChillBonus = 20;
        var pending = Item("pending", 1, "FOOD"); pending.SourceKey = "chill"; pending.SourceCold = ColdZone.Chill; pending.ChillBonus = 20;
        var space = new Space { Free = new Dictionary<string, int> { { "chill", 10 }, { "vending", 10 }, { "food", 10 } } };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { finished, pending }, targets, space, new StockOptions { Enabled = true, HighCap = 1 }).ToList();
        Check(receipts.Where(r => r.Item == finished).Sum(r => r.Moved) == 1 && finished.Remaining == 2 && finished.HoldReason == "reason_keep_cold", "remove-only fridge exports demand and keeps leftover finished stock without insert permission");
        Check(!receipts.Any(r => r.Item == pending && r.Moved > 0), "remove-only fridge keeps unfinished goods pending instead of draining them to ordinary storage");
        Check(!receipts.Any(r => r.Target == chill && r.Moved > 0), "remove-only fridge is never a refill destination");
        accessByKey["chill"] = new AreaAccess { Insert = true };
        var incoming = Item("fresh", 1, "FOOD"); incoming.ChillBonus = 20;
        finished = Item("drink", 3, "FOOD"); finished.SourceKey = "chill"; finished.SourceCold = ColdZone.Chill; finished.ColdReady = true; finished.ChillBonus = 20;
        var sources = new[] { incoming, finished }.Where(i => i.SourceKey == "source" || accessByKey[i.SourceKey].Remove).ToList();
        receipts = AreaPolicy.Sort(sources, new List<RouteTarget> { chill }, space, new StockOptions { Enabled = true, HighCap = 2 }).ToList();
        Check(receipts.Single(r => r.Moved > 0).Item == incoming && finished.Remaining == 3, "insert-only fridge accepts new goods while existing stock is never gathered as source");
        accessByKey["chill"] = new AreaAccess { Insert = true, Remove = true };
        finished = Item("drink", 3, "FOOD"); finished.SourceKey = "chill"; finished.SourceCold = ColdZone.Chill; finished.ColdReady = true; finished.ChillBonus = 20;
        incoming = Item("fresh", 1, "FOOD"); incoming.ChillBonus = 20;
        targets = new[] { chill, vending, food }.Where(t => AreaPolicy.CanTarget(accessByKey[t.Key], t.Rule.Input, t.Cold != ColdZone.None, t.Vending, true)).ToList();
        sources = new[] { incoming, finished }.Where(i => i.SourceKey == "source" || accessByKey[i.SourceKey].Remove).ToList();
        space = new Space { CreditSources = true, Free = new Dictionary<string, int> { { "chill", 0 }, { "vending", 10 }, { "food", 10 } } };
        receipts = AreaPolicy.Sort(sources, targets, space, new StockOptions { Enabled = true, HighCap = 1 }).ToList();
        Check(receipts.Any(r => r.Item == finished && r.Target == vending && r.Moved == 1) && receipts.Any(r => r.Item == incoming && r.Target == chill && r.Moved == 1), "enabling both fridge actions permits finished exports and same-run raw refill together");
    }
    private static void ColdPipeline()
    {
        var chill = Target("chill"); chill.Cold = ColdZone.Chill;
        var vending = Target("vending"); vending.Vending = true;
        var food = Target("food", Leaf("type", "FOOD"));
        var areas = new List<RouteTarget> { chill, vending, food };
        var options = new StockOptions { Enabled = true, HighCap = 2, LowCap = 1 };
        Func<int, RouteItem> ready = count => { var item = Item("juice", count, "FOOD"); item.ColdReady = true; item.SourceCold = ColdZone.Chill; item.SourceKey = "chill"; item.ChillBonus = 20; item.FreezeBonus = 20; return item; };
        Func<RouteItem> fresh = () => { var item = Item("juice", 2, "FOOD"); item.ChillBonus = 20; item.FreezeBonus = 20; return item; };
        var finished = ready(10); var raw = fresh();
        var space = new Space { CreditSources = true, Free = new Dictionary<string, int> { { "chill", 0 }, { "vending", 10 }, { "food", 10 } }, Stock = new Dictionary<string, int> { { "chill:juice", 10 } } };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { raw, finished }, areas, space, options).ToList();
        var moves = receipts.Where(r => r.Moved > 0).ToList();
        Check(moves.Where(r => r.Item == finished && r.Target == vending).Sum(r => r.Moved) == 2 && finished.Remaining == 8, "export only vending demand from ten finished units");
        Check(finished.HoldReason == "reason_keep_cold" && !moves.Any(r => r.Item == finished && r.Target != vending), "unused finished units remain cold without bouncing into another area");
        Check(moves.Last().Item == raw && moves.Last().Target == chill && raw.Remaining == 0, "raw goods refill space released by finished exports in same run");
        Check(moves.Take(2).All(r => r.Item == finished) && moves.Sum(r => r.Moved) == 4, "finished exports precede raw refill with each unit moved only once");
        finished = ready(4); raw = fresh(); space.Free["chill"] = 0; space.Stock["vending:juice"] = 2;
        receipts = AreaPolicy.Sort(new List<RouteItem> { raw, finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Item == finished && r.Moved > 0) && finished.Remaining == 4, "existing vending cap leaves all finished goods cold");
        finished = ready(4); space.Stock["vending:juice"] = 0; space.Free["vending"] = 0;
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0) && finished.HoldReason == "reason_keep_cold", "full vending machine does not remove finished goods");
        finished = ready(4); space.Free["vending"] = 10; vending.Rule.Reject = Leaf("item", "juice");
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "vending exclusion keeps finished goods in fridge");
        vending.Rule.Reject = Group("any"); vending.VendingPowered = false; finished = ready(4);
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0) && finished.HoldReason == "reason_keep_cold", "unpowered vending cannot export cold finished goods through later stage");
        vending.VendingPowered = true; finished = ready(4); options.Enabled = false;
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "disabled restocking preserves finished fridge goods");
        options.Enabled = true; options.Minimum = 100; finished = ready(4);
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "finished exports obey shared score threshold");
        options.Minimum = 0; finished = ready(4); finished.ColdReady = false;
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0) && finished.Remaining == 4, "eligible but not yet processed fridge items wait for native cycle");
        finished = ready(3); finished.HoldReason = "全局保护清单";
        receipts = AreaPolicy.Sort(new List<RouteItem> { finished }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0), "finished goods still respect global protection");
    }
    private static void ColdStorage()
    {
        var chill = Target("chill"); chill.Cold = ColdZone.Chill;
        var freeze = Target("freeze"); freeze.Cold = ColdZone.Freeze;
        var food = Target("food", Leaf("type", "FOOD"));
        var vending = Target("vending"); vending.Vending = true;
        var drink = Item("drink", 1, "FOOD"); drink.ChillBonus = 20; drink.FreezeBonus = 20;
        var icecream = Item("icecream", 1, "FOOD"); icecream.FreezeBonus = 25;
        var spirit = Item("spirit", 1, "FOOD"); spirit.ChillBonus = 20; spirit.FreezeBonus = 25;
        var bread = Item("bread", 1, "FOOD");
        var areas = new List<RouteTarget> { chill, freeze, food, vending };
        var space = new Space { Free = areas.ToDictionary(a => a.Key, a => 20) };
        var options = new StockOptions { Enabled = true, LowCap = 1, HighCap = 2 };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { drink, icecream, spirit, bread }, areas, space, options).Where(r => r.Moved > 0).ToList();
        Check(receipts.Single(r => r.Item == drink).Target == chill, "qualifying drink reserves chill space before vending");
        Check(receipts.Single(r => r.Item == icecream).Target == freeze, "icecream only enters freezer");
        Check(receipts.Single(r => r.Item == spirit).Target == freeze, "spirit chooses stronger freezer bonus");
        Check(receipts.Single(r => r.Item == bread).Target == food, "ordinary food category outranks unrestricted vending");
        var overflowDrink = Item("overflow", 1, "FOOD"); overflowDrink.ChillBonus = 20; overflowDrink.FreezeBonus = 20;
        var priorityIcecream = Item("icecream2", 1, "FOOD"); priorityIcecream.FreezeBonus = 25;
        space.Free["chill"] = 0; space.Free["freeze"] = 1;
        receipts = AreaPolicy.Sort(new List<RouteItem> { overflowDrink, priorityIcecream }, areas, space, options).ToList();
        Check(receipts.Where(r => r.Target == freeze && r.Moved > 0).Single().Item == priorityIcecream, "chill overflow cannot crowd out goods needing freezer bonus");
        space.Free["freeze"] = 1;
        overflowDrink = Item("overflow2", 1, "FOOD"); overflowDrink.ChillBonus = 20; overflowDrink.FreezeBonus = 20;
        receipts = AreaPolicy.Sort(new List<RouteItem> { overflowDrink }, areas, space, options).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == freeze, "spare freezer capacity can chill drinks when chill zone is full");
        space.Free["chill"] = 20; space.Free["freeze"] = 20;
        spirit = Item("spirit", 1, "FOOD"); spirit.ChillBonus = 20; spirit.FreezeBonus = 25; spirit.SourceKey = "chill";
        receipts = AreaPolicy.Sort(new List<RouteItem> { spirit }, areas, space, options).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == freeze, "spirit in wrong fridge zone can move to better zone");
        drink = Item("drink", 1, "FOOD"); drink.ChillBonus = 20; drink.SourceKey = "chill";
        receipts = AreaPolicy.Sort(new List<RouteItem> { drink }, areas, space, options).ToList();
        Check(!receipts.Any(r => r.Moved > 0) && drink.HoldReason == "reason_in_fridge", "correct fridge contents are preserved instead of restocked into vending");
        drink = Item("drink", 1, "FOOD"); drink.ChillBonus = 20;
        chill.Rule.Reject = Leaf("item", "drink");
        Check(!AreaPolicy.Accepts(drink, chill), "fridge gain never overrides local exclusion");
        chill.Rule.Reject = Group("any"); space.Free["chill"] = 0;
        receipts = AreaPolicy.Sort(new List<RouteItem> { drink }, new List<RouteTarget> { chill, food }, space, options).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == food, "full fridge leaves appropriate ordinary storage available");
        var shared = new StockOptions { Enabled = true, LowCap = 1, HighCap = 3 };
        var stockItem = Item("sale", 8); space = new Space { Free = new Dictionary<string, int> { { "vending", 10 } }, Stock = new Dictionary<string, int> { { "vending:sale", 1 } } };
        receipts = AreaPolicy.Sort(new List<RouteItem> { stockItem }, new List<RouteTarget> { vending }, space, shared).ToList();
        Check(receipts.Sum(r => r.Moved) == 2, "vending uses single shared cap including existing stock");
        shared.HighCap = 1; stockItem = Item("sale", 8);
        space = new Space { Free = new Dictionary<string, int> { { "vending", 10 } } };
        receipts = AreaPolicy.Sort(new List<RouteItem> { stockItem }, new List<RouteTarget> { vending }, space, shared).ToList();
        Check(receipts.Sum(r => r.Moved) == 1, "changing shared configuration applies on next vending run");
    }
    private static void Categories()
    {
        var household = CategoryGroups.All.Single(c => c.NameKey == "category_household");
        var storage = CategoryGroups.All.Single(c => c.NameKey == "category_storage");
        var separate = new Rule(); CategoryGroups.Toggle(separate, household);
        Check(separate.Matches(new[] { "HOUSEHOLD_GOOD" }, "daily", "") && !separate.Matches(new[] { "STORAGE" }, "box", ""), "household preset never includes storage containers");
        CategoryGroups.Toggle(separate, storage); CategoryGroups.Toggle(separate, household);
        Check(separate.Matches(new[] { "STORAGE" }, "box", "") && !separate.Matches(new[] { "HOUSEHOLD_GOOD" }, "daily", ""), "storage preset remains selected independently of household");
        var medical = CategoryGroups.All.Single(c => c.NameKey == "category_medical");
        var material = CategoryGroups.All.Single(c => c.NameKey == "category_materials");
        var documents = CategoryGroups.All.Single(c => c.NameKey == "category_documents");
        var accessCards = CategoryGroups.All.Single(c => c.NameKey == "category_cards");
        var weapons = CategoryGroups.All.Single(c => c.NameKey == "category_weapons");
        var modules = CategoryGroups.All.Single(c => c.NameKey == "category_modules");
        var documentArea = new Rule(); CategoryGroups.Toggle(documentArea, documents);
        Check(documentArea.Matches(new[] { "DOCUMENT" }, "document", "") && !documentArea.Matches(new[] { "ACCESS_CARD" }, "card", ""), "document category does not include access cards");
        CategoryGroups.Toggle(documentArea, accessCards); CategoryGroups.Toggle(documentArea, documents);
        Check(documentArea.Matches(new[] { "ACCESS_CARD" }, "card", "") && !documentArea.Matches(new[] { "DOCUMENT" }, "document", ""), "access card category works independently from documents");
        var armorArea = Rule.Parse(new Rule { Input = true, Receive = Group("any", Leaf("type", "ARMOR")) }.Serialize());
        Check(CategoryGroups.Count(armorArea, weapons) == 1 && !armorArea.Matches(new[] { "WEAPON" }, "weapon", ""), "old armor-only area remains partial weapon category without expanding acceptance");
        var moduleArea = new Rule(); CategoryGroups.Toggle(moduleArea, modules);
        Check(moduleArea.Matches(new[] { "MODULE" }, "module", "") && moduleArea.Matches(new[] { "NODE" }, "node", "") && moduleArea.Matches(new[] { "PRINTER_MODULE" }, "printer", "") && !moduleArea.Matches(new[] { "MODDABLE" }, "modifiable weapon", ""), "module group includes modules and nodes without selecting every moddable object");
        var rule = new Rule { Reject = Group("any", Leaf("item", "excluded")) };
        Check(CategoryGroups.Count(rule, medical) == 0, "unassigned area has no selected medical tags");
        CategoryGroups.Toggle(rule, medical);
        Check(rule.Matches(new[] { "MEDICAL" }, "medicine", "") && rule.Matches(new[] { "MEDICAL_TOOL" }, "instrument", ""), "medical shortcut accepts both medicine and medical tools");
        Check(CategoryGroups.Selected(rule).SetEquals(medical.Tags), "expanded tag selection reflects group selection");
        AreaFilters.ToggleType(rule, "MEDICAL_TOOL");
        Check(CategoryGroups.Count(rule, medical) == 1 && !rule.Matches(new[] { "MEDICAL_TOOL" }, "instrument", ""), "deselecting leaf creates partial parent and stops matching that leaf");
        Check(CategoryGroups.Count(Rule.Parse(rule.Serialize()), medical) == 1, "partial selection survives save roundtrip without broadening legacy rules");
        CategoryGroups.Toggle(rule, medical);
        Check(CategoryGroups.Count(rule, medical) == medical.Tags.Length, "clicking partially selected parent selects all children");
        CategoryGroups.Toggle(rule, material);
        rule.Receive.Children.Add(Leaf("item", "special"));
        CategoryGroups.Toggle(rule, medical);
        Check(CategoryGroups.Count(rule, medical) == 0 && CategoryGroups.Count(rule, material) == material.Tags.Length, "clearing one group preserves other selected groups");
        Check(rule.Matches(new string[0], "special", "", "special") && !rule.Matches(new[] { "MATERIAL" }, "excluded", "", "excluded"), "group operations preserve specific items and exclusions");
        CategoryGroups.Toggle(rule, medical);
        Check(!rule.Matches(new[] { "MEDICAL_TOOL" }, "excluded", "", "excluded"), "medical tools remain subject to exclusions");
        var allTags = CategoryGroups.All.SelectMany(c => c.Tags).ToArray();
        Check(allTags.Distinct().Count() == allTags.Length, "each grouped tag appears under exactly one parent");
        Check(allTags.All(TypeHelper.ALL_TYPES_LIST.Contains), "all mapped child tags exist in game's tag list");
        Check(weapons.Tags.Contains("SECURITY_SUPPLY"), "weapons category includes 1.0.1 security supply tag");
        var otherTags = CategoryGroups.OtherTags();
        Check(otherTags.Contains("LOTTERY") && otherTags.Contains("PAWN_TICKET_ID") && !otherTags.Any(allTags.Contains),
            "other tags expose ungrouped game tags such as lottery and pawn tickets without duplicating grouped tags");
        foreach (var category in CategoryGroups.All)
        {
            var area = new Rule(); CategoryGroups.Toggle(area, category);
            foreach (string tag in category.Tags)
                Check(area.Matches(new[] { tag }, tag, ""), "group selection accepts concrete tag " + tag);
            var loaded = Rule.Parse(area.Serialize());
            Check(CategoryGroups.Count(loaded, category) == category.Tags.Length, "complete selection persists for " + category.Name);
            foreach (string tag in category.Tags) AreaFilters.ToggleType(loaded, tag);
            Check(CategoryGroups.Count(loaded, category) == 0 && !loaded.Matches(category.Tags, "anything", ""), "clearing individual children clears group " + category.Name);
        }
    }
    private static void Areas()
    {
        Check(!AreaPolicy.SafeSource(false, false, false, false, false), "counter and storage are not sources without explicit removal permission");
        Check(AreaPolicy.SafeSource(true, false, false, false, false), "explicit removal allows ordinary inventory as source");
        Check(!AreaPolicy.SafeSource(true, true, false, false, false), "explicit permission still cannot drain working machine input");
        Check(AreaPolicy.SafeSource(true, true, true, false, false), "machine output can be collected after explicit removal permission");
        Check(!AreaPolicy.SafeSource(true, true, false, true, false), "never empty vending stock");
        Check(!AreaPolicy.SafeSource(false, true, false, false, true) && AreaPolicy.SafeSource(true, true, false, false, true), "fridge removal requires its own explicit permission");
        var purpose = new Rule { Reject = Group("any", Leaf("item", "battery")) };
        AreaFilters.ToggleType(purpose, "HOUSEHOLD_GOOD");
        AreaFilters.ToggleType(purpose, "MEDICAL");
        Check(purpose.Positive.Children.Count == 2 && purpose.Positive.Kind == "any", "category cards accumulate multiple selections");
        var savedPurpose = Rule.Parse(purpose.Serialize());
        Check(savedPurpose.Matches(new[] { "HOUSEHOLD_GOOD" }, "cleaner", "") && savedPurpose.Matches(new[] { "MEDICAL" }, "bandage", ""), "saved multi-category area accepts either category");
        Check(!savedPurpose.Matches(new[] { "TOOL" }, "hammer", ""), "unselected categories do not enter area");
        Check(!savedPurpose.Matches(new[] { "HOUSEHOLD_GOOD", "MEDICAL" }, "battery", "", "battery"), "exclusions override every selected category");
        AreaFilters.ToggleType(purpose, "HOUSEHOLD_GOOD");
        Check(purpose.Positive.Children.Count == 1 && purpose.Positive.Children[0].Value == "MEDICAL", "clicking selected category removes only that category");
        AreaFilters.ToggleType(purpose, "MEDICAL");
        Check(!purpose.Positive.Matches(new FilterFacts { Types = new List<string> { "MEDICAL" } }), "clearing last category accepts nothing instead of everything");
        Check(purpose.Negative.Matches(new FilterFacts { Id = "battery" }), "toggling categories preserves exclusions");
        purpose.Receive.Children.Add(Leaf("item", "special"));
        AreaFilters.ToggleType(purpose, "TOOL");
        Check(purpose.Matches(new string[0], "special", "", "special"), "selecting categories preserves explicitly picked items");
        purpose.Input = false;
        AreaFilters.ToggleType(purpose, "MEDICAL");
        Check(purpose.Positive.Children.Count == 1 && purpose.Positive.Children[0].Value == "MEDICAL", "first selection after clearing purpose starts fresh");
        foreach (string type in new[] { "TOOL", "MATERIAL", "HOUSEHOLD_GOOD" }) AreaFilters.ToggleType(purpose, type);
        Check(AreaFilters.Purpose(purpose, t => t).Contains("purpose_many"), "summary indicates selections beyond three categories");
        var daily = Target("daily", Leaf("type", "HOUSEHOLD_GOOD"));
        var material = Target("material", Leaf("type", "MATERIAL"));
        var battery = Item("battery", 2, "MATERIAL"); battery.SourceKey = "daily";
        var space = new Space { Free = new Dictionary<string, int> { { "daily", 5 }, { "material", 5 } } };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { battery }, new List<RouteTarget> { daily, material }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == material, "misfiled item reclassified without user configuring source");
        var correct = Item("cleaner", 1, "HOUSEHOLD_GOOD"); correct.SourceKey = "daily";
        receipts = AreaPolicy.Sort(new List<RouteItem> { correct }, new List<RouteTarget> { daily }, space, new StockOptions()).ToList();
        Check(!receipts.Any(r => r.Moved > 0) && correct.HoldReason == "reason_in_storage", "correctly filed items stay put");
        var special = Target("battery-area", Leaf("item", "battery"));
        battery = Item("battery", 1, "HOUSEHOLD_GOOD"); battery.SourceKey = "daily";
        space = new Space { Free = new Dictionary<string, int> { { "daily", 5 }, { "battery-area", 5 } } };
        receipts = AreaPolicy.Sort(new List<RouteItem> { battery }, new List<RouteTarget> { daily, special }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == special, "specific item assignment automatically wins over broad category");
        var daily2 = Target("daily2", Leaf("type", "HOUSEHOLD_GOOD")); var loose = Item("cleaner", 1, "HOUSEHOLD_GOOD");
        space = new Space { Free = new Dictionary<string, int> { { "daily", 2 }, { "daily2", 2 } }, Stock = new Dictionary<string, int> { { "daily2:cleaner", 2 } } };
        receipts = AreaPolicy.Sort(new List<RouteItem> { loose }, new List<RouteTarget> { daily, daily2 }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == daily2, "matching existing stock consolidates automatically");
        var root = Group("any", Leaf("item", "battery"));
        Check(object.ReferenceEquals(root, AreaFilters.Simple(root)), "rendering simple filters preserves live picker group identity");
        var rejectAll = Group("all");
        Check(AreaFilters.Simple(rejectAll).Kind == "all", "opening simple UI never erases reject-all legacy rule");
        var misc = Target("misc"); misc.Fallback = true;
        var full = Item("cleaner", 1, "HOUSEHOLD_GOOD");
        space = new Space { Free = new Dictionary<string, int> { { "daily", 0 }, { "misc", 10 } } };
        receipts = AreaPolicy.Sort(new List<RouteItem> { full }, new List<RouteTarget> { daily, misc }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == misc, "loose goods can reach fallback after dedicated storage fills");
        var unknown = Item("unknown", 1, "UNKNOWN");
        receipts = AreaPolicy.Sort(new List<RouteItem> { unknown }, new List<RouteTarget> { daily, misc }, space, new StockOptions()).ToList();
        Check(receipts.Single(r => r.Moved > 0).Target == misc, "miscellaneous handles items with no matching dedicated area");
    }
    private static void Ordering()
    {
        var saved = new List<string> { "a", "disabled", "b", "fallback" };
        var active = new List<string> { "a", "b", "fallback" };
        var result = OrderRules.Move(saved, active, "b", -1, "fallback");
        Check(result.Where(active.Contains).SequenceEqual(new[] { "b", "a", "fallback" }), "hidden disabled rows do not swallow reorder action");
        Check(OrderRules.Move(saved, active, "b", 1, "fallback").SequenceEqual(saved), "cannot move a regular target after fallback");
        Check(OrderRules.Move(saved, active, "fallback", -1, "fallback").SequenceEqual(saved), "fallback position is fixed");
        var priorities = new[] { new KeyValuePair<string, int>("z", 100), new KeyValuePair<string, int>("c", 5), new KeyValuePair<string, int>("d", 5) };
        Check(OrderRules.AppendMissing(new string[0], priorities).SequenceEqual(new[] { "z", "c", "d" }), "legacy priority seeds once with stable equal-priority ties");
        Check(OrderRules.AppendMissing(new[] { "c", "z" }, priorities).SequenceEqual(new[] { "c", "z", "d" }), "saved visible order always overrides legacy numeric priority");
    }
    private static void IndexedRouting()
    {
        var areas = new List<RouteTarget> {
            Target("ingots", Leaf("type", "REFINED_MATERIAL")),
            Target("bottles", Group("any", Leaf("item", "wine_bottle"), Leaf("type", "wine"))),
            Target("mixed", Group("any", Leaf("item", "soap"), Leaf("name", "named"))),
            Target("text", Group("all", Leaf("type", "blocked", true), Leaf("text", "body"))),
            Target("negative", Group("any", Leaf("item", "soap"), Leaf("type", "blocked", true))),
            Target("all"), Target("none", Group("any")), Target("misc", Group("any"))
        };
        areas.Last().Fallback = true;
        areas[2].Rule.Reject = Group("any", Leaf("text", "reject"));
        Check(areas[2].Rule.Uses("text") && areas[2].Rule.Uses("name") && !areas[1].Rule.Uses("text"),
            "name and text requirements include nested exclusions");
        var index = new TargetIndex(areas);
        for (int n = 0; n < 60; n++)
        {
            var item = Item(new[] { "wine_bottle", "metal_ingot", "soap", "other" }[n % 4], 1,
                n % 3 == 0 ? "blocked" : n % 5 == 0 ? "wine" : "MATERIAL");
            item.Facts.Name = n % 3 == 1 ? "named" : "other";
            item.Facts.Text = n % 2 == 0 ? "body" : "reject";
            index.Mark(item.Facts);
            Check(Enumerable.Range(0, areas.Count).All(i => index.Possible(i) || AreaPolicy.Priority(areas[i], item) < 0),
                "index never discards an eligible target or loses non-indexed alternatives");
        }

        Func<bool, List<string>> trace = cooperative => {
            var items = Enumerable.Range(0, 96).Select(n => Item(n % 2 == 0 ? "wine_bottle" : "metal_ingot", 1)).ToList();
            var space = new Space { Free = areas.ToDictionary(t => t.Key, t => 20) };
            var receipts = AreaPolicy.Sort(items, areas, space, new StockOptions(), cooperative).ToList();
            Check(receipts.Count(r => r == null) == (cooperative ? 3 : 0), "only live scheduling yields matching checkpoints");
            return receipts.Where(r => r != null).Select(r => r.Item.Token + "/" + r.Target?.Key + "/" + r.Reason + "/" + r.Moved).ToList();
        };
        Check(trace(false).SequenceEqual(trace(true)), "matching checkpoints preserve all decisions and their order");
    }
    private static void Filters()
    {
        for (int bits = 0; bits < 4; bits++)
        {
            bool a = (bits & 1) != 0, b = (bits & 2) != 0;
            var f = new FilterFacts { Types = new List<string>() }; if (a) f.Types.Add("a"); if (b) f.Types.Add("b");
            var xor = Group("any", Group("all", Leaf("type", "a"), Leaf("type", "b", true)), Group("all", Leaf("type", "a", true), Leaf("type", "b")));
            Check(xor.Matches(f) == (a ^ b), "nested groups express XOR");
            Check(FilterNode.Parse(xor.Serialize()).Matches(f) == (a ^ b), "nested codec preserves logic");
        }
        var exact = Leaf("item", "battery");
        Check(exact.Matches(new FilterFacts { Id = "battery", Name = "电池" }), "exact ID matches localized item");
        Check(!exact.Matches(new FilterFacts { Id = "large-battery", Name = "大电池" }), "exact ID doesn't exclude similar names");
        var picked = new FilterNode();
        Check(picked.AddItem("battery") && !picked.AddItem("battery"), "picking adds one stable item identifier");
        var savedPick = FilterNode.Parse(picked.Serialize());
        Check(savedPick.Matches(new FilterFacts { Id = "battery", Name = "Battery" }) &&
            savedPick.Matches(new FilterFacts { Id = "battery", Name = "电池" }) &&
            !savedPick.Matches(new FilterFacts { Id = "battery_pack", Name = "Battery" }),
            "saved picks survive language changes and distinguish identifiers with the same name");
        var exactName = Leaf("name", "电池");
        Check(exactName.Matches(new FilterFacts { Name = "电池" }) && !exactName.Matches(new FilterFacts { Name = "大电池" }) && !exactName.Matches(new FilterFacts { Name = "电池组" }), "picked full names never match prefix or suffix variants");
        Check(FilterNode.Parse(exactName.Serialize()).Matches(new FilterFacts { Name = "电池" }), "full picked name survives save roundtrip");
        Check(!new Rule { Receive = Group("all"), Reject = exactName }.Matches(new string[0], "电池", "") && new Rule { Receive = Group("all"), Reject = exactName }.Matches(new string[0], "大电池", ""), "exact-name exclusions do not suppress longer item names");
        var r = Rule.FromLegacy("in~0~HOUSEHOLD_GOOD~清洁剂~777", "in~1~PAWN_TICKET_ID~当票~0~1", "and");
        string raw = r.Serialize(); var migrated = Rule.Parse(raw);
        Check(raw.StartsWith("v3~") && migrated.Priority == 777, "v3 seeds legacy priority");
        Check(migrated.Matches(new[] { "HOUSEHOLD_GOOD" }, "清洁剂", "清洁剂"), "legacy include conjunction retained");
        Check(!migrated.Matches(new[] { "HOUSEHOLD_GOOD", "PAWN_TICKET_ID" }, "清洁剂", "清洁剂 当票"), "legacy negative group retained");
        migrated.Reject.Kind = "any";
        Check(!migrated.Matches(new[] { "HOUSEHOLD_GOOD", "PAWN_TICKET_ID" }, "清洁剂", "清洁剂"), "exclude mode is independently editable");
        Check(!migrated.Matches(new[] { "HOUSEHOLD_GOOD" }, "其它", "其它"), "exclude mode does not change receive mode");
        migrated.DisplayName = "日用品~柜,自定义";
        Check(Rule.Parse(migrated.Serialize()).DisplayName == migrated.DisplayName, "container name survives punctuation");
        Check(!Group("any").Matches(new FilterFacts()) && Group("all").Matches(new FilterFacts()), "empty groups explicit");
        bool rejected = false;
        try { FilterNode.Parse("unknown:"); } catch (FormatException) { rejected = true; }
        Check(rejected, "unknown filter rejected");
    }
    private static void Routes()
    {
        var daily = Target("daily", Leaf("type", "HOUSEHOLD_GOOD")); daily.Rule.Reject = Group("any", Leaf("item", "battery"), Leaf("item", "tape"));
        var material = Target("material", Leaf("type", "MATERIAL"));
        var battery = Item("battery", 2, "HOUSEHOLD_GOOD", "MATERIAL"); var cleaner = Item("cleaner", 1, "HOUSEHOLD_GOOD");
        var space = new Space { Free = new Dictionary<string, int> { { "daily", 3 }, { "material", 3 } } };
        var receipts = Run(new List<RouteItem> { battery, cleaner }, new List<RouteTarget> { daily, material }, space);
        Check(receipts.Any(x => x.Item == battery && x.Target == daily && x.Reason == "reason_excluded"), "local rejection explained");
        Check(receipts.Single(x => x.Item == battery && x.Moved > 0).Target == material, "excluded item still reaches later target");
        Check(receipts.Single(x => x.Item == cleaner && x.Moved > 0).Target == daily, "category minus exact item works");
        RouteTarget a = Target("a"), b = Target("b"), fallback = Target("fallback"); fallback.Fallback = true;
        var stack = Item("stack", 5);
        space = new Space { Free = new Dictionary<string, int> { { "a", 3 }, { "b", 5 }, { "fallback", 10 } } };
        receipts = Run(new List<RouteItem> { stack }, new List<RouteTarget> { fallback, a, b }, space);
        Check(receipts.Where(x => x.Moved > 0).Select(x => x.Target.Key + x.Moved).SequenceEqual(new[] { "a3", "b2" }), "partial stack falls through and fallback is pinned last");
        Check(stack.Remaining == 0 && receipts.Sum(x => x.Moved) == 5, "no duplication or loss");
        var overlap = Item("overlap", 1, "MEDICAL", "HOUSEHOLD_GOOD");
        var med = Target("med", Leaf("type", "MEDICAL"));
        space = new Space { Free = new Dictionary<string, int> { { "med", 1 }, { "daily", 1 } } };
        receipts = Run(new List<RouteItem> { overlap }, new List<RouteTarget> { med, daily }, space);
        Check(receipts.Single(x => x.Moved > 0).Target == med, "first listed overlapping category wins");
        overlap.Remaining = 1; space = new Space { Free = new Dictionary<string, int> { { "med", 1 }, { "daily", 1 } } };
        receipts = Run(new List<RouteItem> { overlap }, new List<RouteTarget> { daily, med }, space);
        Check(receipts.Single(x => x.Moved > 0).Target == daily, "reordering changes actual route");
        var protectedItem = Item("keep", 3); protectedItem.HoldReason = "全局保护清单";
        receipts = Run(new List<RouteItem> { protectedItem }, new List<RouteTarget> { fallback }, new Space { Free = new Dictionary<string, int> { { "fallback", 10 } } });
        Check(receipts.Count == 1 && receipts[0].Target == null && protectedItem.Remaining == 3, "global protection overrides fallback");
        var already = Item("already", 1); already.SourceKey = "a";
        receipts = Run(new List<RouteItem> { already }, new List<RouteTarget> { a, fallback }, new Space { Free = new Dictionary<string, int> { { "a", 1 }, { "fallback", 1 } } });
        Check(!receipts.Any(x => x.Moved > 0) && already.HoldReason == "reason_sorted", "already placed item cannot drain to fallback");
        var retained = Item("retained", 2);
        receipts = Run(new List<RouteItem> { retained }, new List<RouteTarget> { a }, new Space { Free = new Dictionary<string, int> { { "a", 0 } } });
        Check(retained.Remaining == 2 && receipts.Last().Reason == "reason_remaining", "no capacity retains remainder with explanation");
        var vending = Target("vending"); vending.Vending = true;
        var cheap = Item("cheap", 1); cheap.Price = 15;
        var good = Item("good", 4); good.Price = 21; good.SourceKey = "second-source";
        space = new Space { Free = new Dictionary<string, int> { { "vending", 10 }, { "fallback", 10 } } };
        var options = new StockOptions { Enabled = true, LowCap = 1, HighCap = 2, Relative = 80 };
        receipts = Run(new List<RouteItem> { cheap, good }, new List<RouteTarget> { vending, fallback }, space, options);
        Check(receipts.First(x => x.Moved > 0).Item == good, "vending compares all sources before selecting");
        Check(receipts.Where(x => x.Target == vending).Sum(x => x.Moved) == 1, "fixed relative floor rejects weak repeats");
        Check(receipts.Where(x => x.Target == fallback).Sum(x => x.Moved) == 4, "vending leftovers continue to fallback");
        good.Remaining = 4; space = new Space { Free = new Dictionary<string, int> { { "vending", 10 }, { "fallback", 10 } }, Stock = new Dictionary<string, int> { { "vending:good", 2 } } };
        receipts = Run(new List<RouteItem> { good }, new List<RouteTarget> { vending, fallback }, space, options);
        Check(receipts.Any(x => x.Target == vending && x.Reason == "reason_cap") && receipts.Where(x => x.Target == vending).Sum(x => x.Moved) == 0, "existing stock cap explained and enforced");
    }
}

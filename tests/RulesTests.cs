using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SmartStash;

internal static class Tests
{
    private static int assertions;
    private static string managed;
    private static void Check(bool ok, string reason)
    {
        assertions++; if (!ok) throw new Exception(reason);
    }
    private static StockCandidate C(string id, double score, int existing, int cap)
    {
        return new StockCandidate { Id = id, Available = 10, BaseScore = score, Existing = existing, Cap = cap };
    }
    private static void Matching()
    {
        string[] food = { "FOOD", "PAWN_TICKET_ID" }, junk = { "JUNK" };
        Rule r = new Rule();
        Check(r.Matches(food, "battery", "battery"), "empty positive accepts");
        r.ExcludedTypes.Add("PAWN_TICKET_ID");
        Check(!r.Matches(food, "battery", "battery"), "instance pawn tag excludes");
        Check(r.Matches(junk, "battery", "battery"), "exclusion is local and selective");
        r.ExcludedTypes.Clear(); r.Types.Add("FOOD"); r.Keywords.Add("juice");
        Check(!r.Matches(food, "bread", "bread"), "AND needs keyword");
        Check(!r.Matches(junk, "juice", "juice"), "AND needs type");
        Check(r.Matches(food, "juice", "juice"), "complete name matches");
        Check(!r.Matches(food, "JUICE", "JUICE") && !r.Matches(food, "apple juice", "apple juice"), "name matching requires full exact equality");
        r.Or = true;
        Check(r.Matches(food, "bread", "bread"), "OR accepts type");
        Check(r.Matches(junk, "juice", "juice"), "OR accepts keyword");
        r.Types.Clear();
        Check(!r.Matches(food, "bread", "bread juice"), "empty type doesn't wildcard OR");
        r.AllText = true;
        Check(r.Matches(food, "bread", "bread juice"), "full text includes description");
        r.Keywords.Clear();
        Check(r.Matches(junk, "bread", "bread"), "both empty still accepts");
        r.ExcludedKeywords.Add("juice");
        Check(!r.Matches(junk, "juice", "juice"), "exclude keywords block");
        Check(r.Matches(junk, "bread", "juice"), "exclude text range separate");
        r.ExcludeAllText = true;
        Check(!r.Matches(junk, "bread", "juice"), "exclude full text applies");
        r.ExcludedTypes.Add("FOOD"); r.Or = false;
        Check(r.Matches(junk, "juice", "juice"), "AND also controls exclusion");
        Check(!r.Matches(food, "juice", "juice"), "AND exclusion matches both");
    }
    private static void Migration()
    {
        Rule r = Rule.FromLegacy("in,out~1~FOOD,PAWN_TICKET_ID~果汁,电池~17", "in~1~PAWN_TICKET_ID~当票~0~1", "or");
        Check(r.Input && r.Output && r.AllText && r.Or && r.Priority == 17, "legacy flags priority mode");
        Check(!r.Types.Contains("PAWN_TICKET_ID") && r.ExcludedTypes.Contains("PAWN_TICKET_ID"), "normalize tri-state conflict");
        Check(r.ExcludedKeywords.SequenceEqual(new[] { "当票" }) && r.ExcludeAllText, "hidden legacy exclusion keywords preserved");
        Check(!r.Matches(new[] { "FOOD", "PAWN_TICKET_ID" }, "果汁", "果汁"), "exclude wins positive match");
        Rule old = Rule.FromLegacy("in~0~FOOD~~0", null, null);
        Check(!old.Or && old.Keywords.Count == 0 && old.Matches(new[] { "FOOD" }, "bread", "bread"), "legacy default AND");
        r.Keywords.Add("含,逗号;分号~波浪 空格");
        Rule round = Rule.Parse(r.Serialize());
        Check(round != null && round.Serialize() == r.Serialize(), "new codec lossless unicode and delimiters");
        Check(Rule.Parse("v2~in~0~0~0~%%%~~~0~") == null, "malformed new codec rejected");
        Check(Rule.Parse("bad") == null, "truncated legacy rejected");
        Check(Rule.Split("a, a；b\n含 空格").SequenceEqual(new[] { "a", "b", "含 空格" }), "manual words preserve internal spaces");
        Rule punctuation = Rule.FromLegacy("in~0~~特殊;名称~2147483647", null, null);
        Check(punctuation.Priority == int.MaxValue && punctuation.Keywords.Single() == "特殊;名称", "legacy priority and literal punctuation preserved");
    }
    private static void Stock()
    {
        double top;
        var a = C("food", 150, 1, 0); var b = C("material", 99, 0, 0);
        var list = new List<StockCandidate> { a, b };
        double floor = StockRules.Floor(list, 0, 0, out top);
        Check(top == 99 && floor == 0, "existing stock reduces next score");
        string[] expected = { "material", "food", "material", "food" };
        foreach (string id in expected)
        {
            StockCandidate next = StockRules.Select(list, floor);
            Check(next != null && next.Id == id, "greedy score ordering " + id);
            next.Existing++; next.Available--;
        }
        a.Existing = 1; b.Existing = 0;
        floor = StockRules.Floor(list, 50, 0, out top);
        Check(StockRules.Select(list, floor) == b, "absolute threshold first material");
        b.Existing++;
        Check(StockRules.Select(list, floor) == a, "absolute threshold then food");
        a.Existing++;
        Check(StockRules.Select(list, floor) == null, "absolute threshold stops below 50");
        a = C("juice", 21, 0, 2); b = C("salt", 15, 0, 2); list = new List<StockCandidate> { b, a };
        floor = StockRules.Floor(list, 0, 80, out top);
        Check(Math.Abs(floor - 16.8) < .0001 && StockRules.Select(list, floor) == a, "relative threshold and cross-box selection");
        a.Existing++;
        Check(StockRules.Select(list, floor) == null, "relative floor fixed for batch");
        a = C("capped-expensive", 10000, 1, 1); b = C("salt", 15, 0, 2); list = new List<StockCandidate> { a, b };
        floor = StockRules.Floor(list, 0, 80, out top);
        Check(top == 15 && floor == 12 && StockRules.Select(list, floor) == b, "capped goods excluded before baseline");
        b.Existing = 2;
        Check(StockRules.Select(list, 0) == null, "repeat batch honors existing cap");
        b.Cap = 0;
        Check(StockRules.Select(list, 0) == b, "zero cap unlimited");
        b.Available = 0;
        Check(StockRules.Select(list, 0) == null, "source exhausted");
        var low = C("same-id", 10, 0, 2); var high = C("same-id", 30, 0, 2);
        Check(StockRules.Select(new List<StockCandidate> { low, high }, 0) == high, "same ID different quality valued separately");
    }
    private static Assembly Resolve(object sender, ResolveEventArgs e)
    {
        string path = System.IO.Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
        return System.IO.File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }
    private static void Integration()
    {
        Assembly mod = typeof(Core).Assembly;
        Check(mod.GetReferencedAssemblies().All(a => a.Name != "OneKeyStash" && a.Name != "OneKeyStashExclude" && a.Name != "VendingRestock"), "no legacy assembly dependency");
        Check(mod.GetTypes().Count(t => typeof(IMod).IsAssignableFrom(t)) == 1, "one loader entry");
        Check(!Core.Enabled, "offline checks do not enable or touch game state");
        Check(mod.GetType("SmartStash.Editor").GetMethod("SmokePreview", BindingFlags.NonPublic | BindingFlags.Static) == null, "release excludes menu-only UI test entry");
        var h = new Harmony("local.smart_stash.tests");
        try
        {
            h.PatchAll(mod);
            var patched = Harmony.GetAllPatchedMethods().Where(m => Harmony.GetPatchInfo(m).Owners.Contains(h.Id)).ToList();
            Check(patched.Count == 5, "native sort menu, item-pick, mod settings and hotkey label patches bind");
            Check(patched.Any(m => m.Name == "TryOpenSortMenu") && patched.Any(m => m.Name == "TriggerButton"), "correct native menu methods patched");
            Check(patched.Any(m => m.DeclaringType == typeof(TreeNodeRender) && m.Name == "OnPointerClick"), "picks follow the native pointer click");
            Check(patched.Any(m => m.DeclaringType == typeof(ModConfigWindow) && m.Name == "BuildEntry"), "mod settings share counter limit fields");
            Core.Enabled = true;
            try
            {
                Check(KeyBindHelper.KeyName(UnityEngine.KeyCode.BackQuote) == "`" &&
                    KeyBindHelper.KeyName(UnityEngine.KeyCode.F6) == "F6", "the backquote label uses the keycap while remapped keys keep their own display names");
            }
            finally { Core.Enabled = false; }
        }
        finally { h.UnpatchAll(h.Id); }
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "OneKeyStash"), "legacy DLL never loaded");
    }
    private static int Main(string[] args)
    {
        managed = args[0]; AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try { return Run(); } catch (Exception e) { Console.WriteLine("FAIL: " + e); return 1; }
    }
    private static void PickClick()
    {
        var item = (GameItemElement)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        var otherItem = (GameItemElement)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        var coveredArea = (GameGridInventory)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Check(ItemPickInput.ClickTarget(item, item) == item, "a click on the same exposed item is picked");
        Check(ItemPickInput.ClickTarget(null, item) == null, "a button that closes before release does not pick the item revealed underneath it");
        Check(ItemPickInput.ClickTarget(coveredArea, item) == null, "a native window surface that closes does not pick the item behind it");
        Check(ItemPickInput.ClickTarget(item, null) == null, "releasing over a window button does not pick the pressed item");
        Check(ItemPickInput.ClickTarget(item, otherItem) == null, "releasing over a different item does not pick either item");
    }
    private static void CounterStockingGesture()
    {
        CounterStocking.Tick(false, false, 0);
        var cancelled = new StockGesture();
        var customer = new object();
        cancelled.Update(customer, true, 0);
        Check(cancelled.Pending, "first press waits for the double press interval");
        cancelled.Cancel();
        Check(!cancelled.Pending && cancelled.Update(customer, false, 1) == StockPress.None,
            "an interrupted stocking request cannot fire after cancellation");

        var gesture = new StockGesture();
        var buyer = new object();
        var other = new object();
        Check(gesture.Update(buyer, true, 0f) == StockPress.None, "first press is pending while a double press is possible");
        Check(gesture.Update(buyer, true, .1f) == StockPress.Double, "rapid presses form one double gesture");
        Check(gesture.Update(buyer, false, .4f) == StockPress.None, "a double gesture does not also fire a single");
        Check(gesture.Update(buyer, true, 1f) == StockPress.None && gesture.Update(buyer, true, 1.4f) == StockPress.Single &&
            gesture.Update(buyer, false, 1.8f) == StockPress.Single, "separate presses stay independent single gestures");
        Check(gesture.Update(buyer, true, 2f) == StockPress.None && gesture.Update(other, true, 2.1f) == StockPress.None &&
            gesture.Update(other, false, 2.5f) == StockPress.Single, "changing customer cancels the previous press");
        Check(gesture.Update(buyer, true, 3f) == StockPress.None && gesture.Update(null, false, 3.1f) == StockPress.None &&
            gesture.Update(buyer, false, 3.5f) == StockPress.None, "closing the tablet cancels a pending press");

        Check(CounterStocking.RoundDownLimit(100, true, 75) == 5 &&
            CounterStocking.RoundDownLimit(1000, true, 75) == 10,
            "automatic limit preserves the earlier percentage and cap");
        Check(CounterStocking.RoundDownLimit(100, false, 0) == 0 && CounterStocking.RoundDownLimit(100, false, 75) == 75,
            "custom round-down limit is an exact credit amount and zero disables it");
        var ceilings = CounterStocking.QuoteCeilings(100, int.MaxValue).ToList();
        Check(ceilings[0] == 100 && ceilings[1] == 101 && ceilings.Last() == int.MaxValue &&
            ceilings.Count < 50 && ceilings.Distinct().SequenceEqual(ceilings.OrderBy(value => value)),
            "large custom limits stay within the native quote range and require bounded preview passes");
        Check(CounterStocking.QuoteCeilings(100, 0).Single() == 100 &&
            CounterStocking.QuoteCeilings(100, 3).SequenceEqual(new long[] { 100, 101, 102, 103 }),
            "zero only searches within budget and small custom caps check each credit");
        Check(CounterStocking.BetterTotal(98, 95, 100, 0) && !CounterStocking.BetterTotal(101, 98, 100, 0), "single press improves the receipt within budget");
        Check(CounterStocking.BetterTotal(101, 100, 100, 5) && CounterStocking.BetterTotal(101, 103, 100, 5) &&
            !CounterStocking.BetterTotal(106, 99, 100, 5), "double press prefers the smallest permitted write-off");
    }
    private static void CounterStockingCrimeLimit()
    {
        var clean = new StockRisk(false, false, 0);
        var contraband = new StockRisk(true, false, 0);
        var stolen = new StockRisk(false, true, 25);
        var both = new StockRisk(true, true, 25);
        Check(clean.Priority < contraband.Priority && contraband.Priority < stolen.Priority && stolen.Priority < both.Priority,
            "stocking prefers clean goods and considers stolen goods after contraband");
        Check(CounterCrime.CanAdd(0, 100, clean, 0) && !CounterCrime.CanAdd(0, 0, contraband, 0) &&
            !CounterCrime.CanAdd(0, 0, stolen, 1), "the default excludes all risky goods and leaves clean stocking available");
        Check(CounterCrime.CanAdd(100, 92, contraband, 8) && !CounterCrime.CanAdd(100, 92, contraband, 9) &&
            !CounterCrime.CanAdd(100, 100, stolen, 0), "current and pending crime count toward the limit, and exactly reaching it stops further risky stocking");
        Check(!CounterCrime.CanAdd(100, long.MaxValue, contraband, 0), "unknown pending crime prevents adding risky goods");
        Check(contraband.Estimate(200, amount => amount) == 200 && stolen.Estimate(200, amount => amount) == 50,
            "contraband uses the full quote and stolen goods use heat as a percentage");
        Check(both.Estimate(200, amount => amount / 2) == 125 &&
            both.Estimate(200, amount => 0) == 0, "contraband and fencing are adjusted separately by the buyer");
    }
    private static void CounterStockingFilters()
    {
        var cola = new FilterFacts { Id = "cola", Types = new List<string> { "FOOD", "BREVAGE" } };
        var battery = new FilterFacts { Id = "battery", Types = new List<string> { "ENERGY_CELL" } };
        var water = new FilterFacts { Id = "water", Types = new List<string> { "WATER", "FOOD" } };
        var perfumes = new[] { "neuroactive_perfume", "pheromone_perfume", "self_refilling_neuroactive_perfume" };
        string hypertechGroup = SharedStockExclusions.HypertechGroupKey;
        var defaults = new[] { "wine_bottle", "turbo_booster_adv", "wine_yeast_infinite", hypertechGroup }.Concat(perfumes);
        var fresh = SharedStockExclusions.ReadConfigured(null);
        Check(new HashSet<string>(fresh.Keys).SetEquals(defaults), "the original items, trade perfumes and the hypertech group start excluded");
        var migrated = SharedStockExclusions.ReadConfigured(SharedStockExclusions.Encode(
            new Dictionary<string, string> { ["cola"] = "Cola" }));
        Check(new HashSet<string>(migrated.Keys).SetEquals(defaults.Concat(new[] { "cola" })),
            "opening an old list adds defaults alongside its existing entries");
        migrated.Remove("wine_bottle");
        var saved = SharedStockExclusions.ReadConfigured(SharedStockExclusions.SerializeConfigured(migrated));
        Check(!saved.ContainsKey("wine_bottle") && saved.ContainsKey("wine_yeast_infinite") &&
            SharedStockExclusions.ReadConfigured(SharedStockExclusions.SerializeConfigured(new Dictionary<string, string>())).Count == 0,
            "removing a default or clearing the whole list persists after reopening");

        var previous = new Dictionary<string, string> { ["wine_superyeast"] = "", ["cola"] = "Cola" };
        var updated = SharedStockExclusions.ReadConfigured("v1|" + SharedStockExclusions.Encode(previous));
        Check(new HashSet<string>(updated.Keys).SetEquals(perfumes.Concat(new[] { "cola", "wine_yeast_infinite", hypertechGroup })),
            "upgrading a v1 list adds newly introduced defaults and replaces the old yeast preset");
        var updatedIds = new HashSet<string>(updated.Keys);
        Check(perfumes.All(id => !CounterStocking.AllowsStock(new Rule(), new FilterFacts { Id = id }, updatedIds)),
            "all three trade perfumes are skipped by the stocking filter");
        updated.Remove("neuroactive_perfume");
        Check(!SharedStockExclusions.ReadConfigured(SharedStockExclusions.SerializeConfigured(updated)).ContainsKey("neuroactive_perfume"),
            "a perfume removed from the new defaults stays removed");

        var v2Entries = new Dictionary<string, string> { ["cola"] = "Cola", ["pheromone_perfume"] = "" };
        var hypertechDefaults = SharedStockExclusions.ReadConfigured("v2|" + SharedStockExclusions.Encode(v2Entries));
        Check(new HashSet<string>(hypertechDefaults.Keys).SetEquals(v2Entries.Keys.Concat(new[] { "wine_yeast_infinite", hypertechGroup })),
            "upgrading a v2 list adds the hypertech group without reviving removed perfumes");
        var hypertechItems = new[] {
            "hypertech_electronic", "energy_credit_hyp", "turbo_booster_hypertech", "hypertech_bay",
            "mind_reprogrammer", "system_uncapped_neural_core", "module_programmer_hypertech", "hypertech_power_cell"
        };
        var hypertechIds = new HashSet<string>(hypertechDefaults.Keys);
        var advancedTool = new FilterFacts { Id = "turbo_booster_adv", Types = new List<string> { "TOOL" } };
        Check(hypertechItems.All(id => !CounterStocking.AllowsStock(new Rule(), new FilterFacts { Id = id }, hypertechIds)) &&
            CounterStocking.AllowsStock(new Rule(), advancedTool, hypertechIds),
            "the default group excludes the original hypertech supplier inventory and power cell without covering standard tools");
        advancedTool.Types.Add("HYPERTECH_CHARGE_RATE_TAG");
        Check(!CounterStocking.AllowsStock(new Rule(), advancedTool, hypertechIds),
            "an installed hypertech upgrade also brings a tool under the group");
        hypertechDefaults.Remove(hypertechGroup);
        var removedGroup = SharedStockExclusions.ReadConfigured(SharedStockExclusions.SerializeConfigured(hypertechDefaults));
        Check(CounterStocking.AllowsStock(new Rule(), advancedTool, new HashSet<string>(removedGroup.Keys)),
            "removing the group restores normal stocking eligibility after reload");

        var v3Entries = new Dictionary<string, string>
        {
            ["wine_superyeast"] = "",
            ["turbo_booster_adv"] = ""
        };
        var corrected = SharedStockExclusions.ReadConfigured("v3|" + SharedStockExclusions.Encode(v3Entries));
        Check(new HashSet<string>(corrected.Keys).SetEquals(new[] { "turbo_booster_adv", "wine_yeast_infinite" }),
            "the new default replaces super yeast without restoring other defaults removed by the player");
        v3Entries["wine_superyeast"] = "Super Yeast";
        v3Entries["wine_yeast_infinite"] = "My Bioreactor";
        var explicitItems = SharedStockExclusions.ReadConfigured("v3|" + SharedStockExclusions.Encode(v3Entries));
        Check(explicitItems["wine_superyeast"] == "Super Yeast" && explicitItems["wine_yeast_infinite"] == "My Bioreactor",
            "explicit exclusions for both yeast items are respected");
        corrected.Remove("wine_yeast_infinite");
        Check(!SharedStockExclusions.ReadConfigured(SharedStockExclusions.SerializeConfigured(corrected)).ContainsKey("wine_yeast_infinite"),
            "removing the new default stays effective after rereading the current format");

        var savedExclusions = new Dictionary<string, string> { ["turbo:advanced"] = "高级涡轮", ["cola"] = "Cola, chilled" };
        var shared = SharedStockExclusions.Decode(SharedStockExclusions.Encode(savedExclusions));
        Check(shared.Count == 2 && shared["turbo:advanced"] == "高级涡轮" && shared["cola"] == "Cola, chilled",
            "the shared config roundtrips punctuated item IDs and names across sessions");
        var sharedIds = new HashSet<string>(shared.Keys, StringComparer.Ordinal);
        var otherSave = new Rule();
        otherSave.Receive = new FilterNode();
        otherSave.Receive.AddItem("cola");
        otherSave.Input = true;
        Check(!CounterStocking.AllowsStock(new Rule(), cola, sharedIds) &&
            !CounterStocking.AllowsStock(otherSave, cola, sharedIds) &&
            CounterStocking.AllowsStock(new Rule(), battery, sharedIds),
            "shared item exclusions apply across save rules and override an exact allowance");
        shared.Remove("cola");
        Check(CounterStocking.AllowsStock(otherSave, cola,
            new HashSet<string>(SharedStockExclusions.Decode(SharedStockExclusions.Encode(shared)).Keys)),
            "removing a shared entry restores the save rule for that item");

        var rule = new Rule();

        Check(!CounterStocking.HasSelection(rule) && CounterStocking.AllowsStock(rule, cola) &&
            CounterStocking.AllowsStock(rule, battery), "the empty counter filter defers to customer demand");
        AreaFilters.ToggleType(rule, "FOOD");
        Check(CounterStocking.HasSelection(rule) && CounterStocking.AllowsStock(rule, cola) &&
            !CounterStocking.AllowsStock(rule, battery), "counter uses the shared category filter");
        rule.Receive.AddItem("battery");
        Check(CounterStocking.AllowsStock(rule, battery), "counter accepts an exact item alongside a selected category");
        rule.Reject = new FilterNode();
        rule.Reject.AddItem("cola");
        Check(!CounterStocking.AllowsStock(rule, cola) && CounterStocking.AllowsStock(rule, water),
            "an exact exclusion wins over a selected category and leaves adjacent goods eligible");

        Check(AreaFilters.MergeExclusions(rule, new[] { "cola" }, new[] { "ENERGY_CELL" }) &&
            rule.Reject.Children.Count == 2 && !CounterStocking.AllowsStock(rule, battery),
            "legacy exclusions merge with editable rules, deduplicate, and override exact inclusions");
        var restored = Rule.Parse(rule.Serialize());
        Check(restored != null && !CounterStocking.AllowsStock(restored, battery) &&
            CounterStocking.AllowsStock(restored, water), "counter filters survive a save roundtrip");

        rule.Receive = new FilterNode();
        Check(!CounterStocking.HasSelection(rule) && !CounterStocking.AllowsStock(rule, battery) &&
            CounterStocking.AllowsStock(rule, water), "removing the last selection falls back to demand and preserves exclusions");
        rule.Input = false;
        rule.Receive.AddItem("cola");
        Check(CounterStocking.AllowsStock(rule, water), "a disabled allow list does not restrict eligible customer stock");
    }
    private static int Run()
    {
        Matching(); Migration(); Stock(); PickClick(); CounterStockingGesture(); CounterStockingCrimeLimit(); CounterStockingFilters(); Integration();
        assertions += RoutingTests.RunAll(); assertions += MarketEventsTests.RunAll(); assertions += PreviewTests.RunAll(); assertions += SpecialNativeTests.RunAll(); assertions += FixtureNativeTests.RunAll();
        Console.WriteLine("PASS: " + assertions + " assertions (matching, migration, restock, native Harmony integration; no save access)"); return 0;
    }
}

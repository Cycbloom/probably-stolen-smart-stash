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
            Check(patched.Count == 2, "native sort menu patches bind");
            Check(patched.Any(m => m.Name == "TryOpenSortMenu") && patched.Any(m => m.Name == "TriggerButton"), "correct native methods patched");
        }
        finally { h.UnpatchAll(h.Id); }
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "OneKeyStash"), "legacy DLL never loaded");
    }
    private static int Main(string[] args)
    {
        managed = args[0]; AppDomain.CurrentDomain.AssemblyResolve += Resolve;
        try { return Run(); } catch (Exception e) { Console.WriteLine("FAIL: " + e); return 1; }
    }
    private static int Run()
    {
        Matching(); Migration(); Stock(); Integration();
        assertions += RoutingTests.RunAll(); assertions += PreviewTests.RunAll(); assertions += SpecialNativeTests.RunAll(); assertions += FixtureNativeTests.RunAll();
        Console.WriteLine("PASS: " + assertions + " assertions (matching, migration, restock, native Harmony integration; no save access)"); return 0;
    }
}

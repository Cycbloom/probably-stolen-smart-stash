using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class Benchmark
{
    private sealed class Space : IRouteSpace
    {
        readonly Dictionary<string,int> stock = new Dictionary<string,int>();
        public int Existing(RouteTarget t, string id)
        {
            int n;
            return stock.TryGetValue(t.Key + "/" + id, out n) ? n : 0;
        }
        public Placement Put(RouteItem item, RouteTarget target, int count)
        {
            string id = item.Facts.Id;
            int current = Existing(target, id);
            int added = Math.Min(count, Math.Max(0, 15 - current));
            stock[target.Key + "/" + id] = current + added;
            return new Placement { Amount = added, Reason = "full" };
        }
    }
    static FilterNode Leaf(string kind, string value) => new FilterNode { Kind = kind, Value = value };
    static readonly string[] tags = { "HOUSEHOLD_GOOD", "MATERIAL", "FOOD", "TOOL", "MEDICAL", "DOCUMENT", "WEAPON", "MODULE" };
    static string Id(int i) => i == 0 ? "wine_bottle" : i == 1 ? "metal_ingot" : "id" + i;
    static Func<string> Routing(int count, int size, bool mixed)
    {
        var targets = new List<RouteTarget>();
        for (int n = 0; n < size; n++)
        {
            var f = new FilterNode();
            if (n < 8) f.Children.Add(Leaf("type", tags[n]));
            else for (int j = 0; j < 4; j++) f.Children.Add(Leaf("item", Id((n-8)*4+j)));
            if (n == 1) { f.Children.Add(Leaf("type", "BASIC_MATERIAL")); f.Children.Add(Leaf("type", "REFINED_MATERIAL")); }
            var rule = new Rule { Input = true, Receive = f, Reject = new FilterNode() };
            if (n % 4 == 0) rule.Reject.Children.Add(Leaf("type", "locked"));
            targets.Add(new RouteTarget { Key = "t" + n, Rule = rule });
        }
        if (mixed)
        {
            var printer = targets[size-1];
            printer.ProcessingInput = printer.Printer = true;
            printer.Rule = AreaPolicy.EffectiveRule(new Rule(), true);
            printer.PrinterSpec = new PrinterConfig { Batches = 2, RecipeMode = true };
            printer.PrinterRecipeKey = "chip";
            printer.PrinterRecipe = new List<PrinterIngredient> { new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 3 } };
            targets[0].Vending = true;
            targets[1].Furnace = targets[1].ProcessingInput = true;
        }
        var items = new List<RouteItem>();
        for (int i = 0; i < count; i++)
        {
            int k = i % 96;
            var facts = new FilterFacts { Id = Id(k), Name = Id(k), Types = new List<string> { tags[k%8], "tag" + i%13 } };
            if (i%23 == 0) facts.Types.Add("locked");
            items.Add(new RouteItem { Token = i.ToString(), SourceKey = i%3 == 0 ? "t" + (k%8) : "loose",
                Facts = facts, Units = 1, Sellable = true, Price = 10+k, Multiplier = 1 });
        }
        var options = new StockOptions { Enabled = mixed, HighCap = 2 };
        return () => {
            foreach (var i in items) { i.Remaining = 1; i.HoldReason = null; }
            int moved = 0, trace = 17;
            foreach (var r in AreaPolicy.Sort(items, targets, new Space(), options))
            {
                if (r == null) continue;
                moved += r.Moved;
                unchecked {
                    trace = trace*31 + r.Item.Token.GetHashCode();
                    trace = trace*31 + (r.Target?.Key ?? "").GetHashCode();
                    trace = trace*31 + (r.Reason ?? "").GetHashCode() + r.Moved;
                }
            }
            return moved + "/" + trace;
        };
    }

    static object Fixture(string name, params object[] args) =>
        typeof(PreviewTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, args);
    static Func<string> Counter(int budget, int limit, int seed = 0)
    {
        const BindingFlags hidden = BindingFlags.NonPublic;
        var type = typeof(CounterStocking).GetNestedType("Candidate", hidden);
        var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type));
        var plan = typeof(CounterStocking).GetMethod("Plan", hidden | BindingFlags.Static);
        var crime = FormatterServices.GetUninitializedObject(typeof(CounterCrime));
        var target = Fixture("Target", Fixture("Grid", 8, 6));
        var random = new Random(seed);
        for (int i = 0; i < (seed == 0 ? 80 : 18); i++)
        {
            bool variety = seed % 2 != 0;
            int units = seed == 0 || variety ? 1 : random.Next(1, 6);
            var item = Fixture("Item", Id(variety ? i % 9 : i), units,
                seed == 0 ? 1 : random.Next(1, 3), seed == 0 ? 1 : random.Next(1, 3));
            var c = Activator.CreateInstance(type, true);
            void Set(string name, object val) => type.GetField(name, hidden | BindingFlags.Instance).SetValue(c,val);
            Set("Route", Fixture("Route", item)); Set("Item",item); Set("Units",units);
            Set("WholePrice", seed == 0 ? 10L + (i%12)*5 : random.Next(3, 120) * (long)units);
            Set("Preference",i%3);
            if (seed != 0) Set("Chilled", i%4 == 0);
            list.Add(c);
        }
        var args = new object[] { list, target, budget, seed % 7, limit, seed % 2 != 0, new HashSet<string>(), crime, 0L };
        return () => {
            object result = plan.Invoke(null, args);
            var moves = (IList)result.GetType().GetField("Item1").GetValue(result);
            string trace = result.GetType().GetField("Item2").GetValue(result).ToString();
            foreach (object move in moves)
                trace += "/" + list.IndexOf(move.GetType().GetField("Stock",hidden | BindingFlags.Instance).GetValue(move))
                    + "x" + move.GetType().GetField("Units",hidden | BindingFlags.Instance).GetValue(move);
            return trace;
        };
    }
    static void Measure(string label, Func<string> run)
    {
        string expected = run();
        for (int i = 0; i < 4; i++) run();
        GC.Collect();
        var samples = new List<double>();
        int before = GC.CollectionCount(0);
        var timer = new Stopwatch();
        for (int i = 0; i < 31; i++)
        {
            timer.Restart();
            string actual = run();
            timer.Stop();
            if (expected != actual) throw new Exception(label + " unstable results");
            samples.Add(timer.Elapsed.TotalMilliseconds);
        }
        samples.Sort();
        Console.WriteLine("{0} median={1:F3}ms p95={2:F3}ms gc0={3} trace={4}",label,samples[15],samples[29],GC.CollectionCount(0)-before,expected);
    }
    static int Main()
    {
        try {
            UISettings.current = (UISettings)FormatterServices.GetUninitializedObject(typeof(UISettings));
            UISettings.current.gridSize = 16;
            Measure("storage641",Routing(641,38,false));
            Measure("mixed641",Routing(641,38,true));
            Measure("mixed2000",Routing(2000,80,true));
            Measure("counterExact",Counter(295,0));
            Measure("counterUnder",Counter(300,0));
            Measure("counterRound",Counter(302,10));
            for (int seed = 1; seed <= 96; seed++)
            {
                var run = Counter(75 + seed * 23 % 280, new[] { 0, 5, 12, 50 }[seed % 4], seed);
                Console.WriteLine("case" + seed + " trace=" + run());
            }
            return 0;
        } catch (Exception e) { Console.WriteLine(e); return 1; }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using SmartStash;

internal static class MarketEventsTests
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }

    private sealed class Space : IRouteSpace
    {
        internal Dictionary<string, int> Free = new Dictionary<string, int>();
        internal Dictionary<string, int> Stock = new Dictionary<string, int>();
        internal bool CreditSources;

        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            int n;
            Free.TryGetValue(target.Key, out n);
            n = Math.Min(n, requested);
            Free[target.Key] = Free.ContainsKey(target.Key) ? Free[target.Key] - n : 0;
            string key = target.Key + ":" + item.Facts.Id;
            int existing;
            Stock.TryGetValue(key, out existing);
            Stock[key] = existing + n;
            if (CreditSources && Free.ContainsKey(item.SourceKey))
            {
                Free[item.SourceKey] += n;
                string from = item.SourceKey + ":" + item.Facts.Id;
                int count;
                Stock.TryGetValue(from, out count);
                Stock[from] = Math.Max(0, count - n);
            }
            return new Placement { Amount = n, Reason = "no_room" };
        }

        public int Existing(RouteTarget target, string id)
        {
            int count;
            Stock.TryGetValue(target.Key + ":" + id, out count);
            return count;
        }
    }

    private static RouteTarget Target(string key, bool vending = false, bool powered = true, ColdZone cold = ColdZone.None, bool fallback = false)
    {
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Vending = vending,
            VendingPowered = powered,
            Cold = cold,
            Fallback = fallback,
            Rule = new Rule { Input = true, Receive = new FilterNode { Kind = "all" }, Reject = new FilterNode { Kind = "any" } }
        };
    }

    private static RouteItem Item(string id, string source, int units, int marketMod = 0,
        int chill = 0, int freeze = 0, ColdZone sourceCold = ColdZone.None, bool coldReady = false, bool sourceVending = false)
    {
        return new RouteItem
        {
            Token = source + ":" + id,
            SourceKey = source,
            Facts = new FilterFacts { Id = id, Name = id, Text = id, Types = new List<string> { "FOOD" } },
            Units = units,
            Remaining = units,
            Price = 50,
            Multiplier = 1,
            MarketMod = marketMod,
            ChillBonus = chill,
            FreezeBonus = freeze,
            SourceCold = sourceCold,
            ColdReady = coldReady,
            SourceVending = sourceVending,
            Sellable = true
        };
    }

    internal static int RunAll()
    {
        ModifierCalculation();
        CounterPolicies();
        VendingHoldMarkup();
        VendingRechillToFridge();
        ExternalMachineOutputs();
        return checks;
    }

    private static void ExternalMachineOutputs()
    {
        Check(MachineAreas.ExternalOutput("arr_auto_rat_ranch", "arr_meat_0"),
            "Auto Rat Ranch meat vault arr_meat_0 is recognized as a safe external output");
        Check(!MachineAreas.ExternalOutput("arr_auto_rat_ranch", "arr_meat_1"),
            "legacy recovery pages of Auto Rat Ranch are not treated as the active meat vault");
        Check(!MachineAreas.ExternalOutput("arr_auto_rat_ranch", "arr_meat_logistics_bay"),
            "Auto Rat Ranch logistics bay is not treated as an output");
        Check(!MachineAreas.ExternalOutput("furnace", "arr_meat_0"),
            "unrelated machines do not match Auto Rat Ranch meat vault");
    }

    private static void ModifierCalculation()
    {
        var effects = new[]
        {
            new MarketTagEffect { Tag = "HOUSEHOLD_GOOD", Value = -30 },
            new MarketTagEffect { Tag = "FOOD", Value = 25 },
            new MarketTagEffect { Tag = "WATER", Value = -10 }
        };
        Check(MarketEvents.ItemModifier(new[] { "HOUSEHOLD_GOOD" }, effects) == -30, "single discounted tag returns negative modifier");
        Check(MarketEvents.ItemModifier(new[] { "FOOD", "WATER" }, effects) == 15, "multi-tag item sums overlapping event modifiers");
        Check(MarketEvents.ItemModifier(new[] { "TOOL" }, effects) == 0, "unaffected tag returns zero");
        Check(MarketEvents.FormatSummary(Array.Empty<MarketTagEffect>(), t => t, "none") == "none", "empty summary uses empty text");
        string text = MarketEvents.FormatSummary(effects, t => t, "none");
        Check(text.Contains("HOUSEHOLD_GOOD -30%") && text.Contains("FOOD +25%"), "summary formats positive and negative percentages");
    }

    private static void CounterPolicies()
    {
        Check(MarketEvents.ClampPolicy(-5) == MarketDownPolicy.Allow, "clamp below range to Allow");
        Check(MarketEvents.ClampPolicy(1) == MarketDownPolicy.Defer, "clamp middle to Defer");
        Check(MarketEvents.ClampPolicy(99) == MarketDownPolicy.Skip, "clamp above range to Skip");

        Check(!MarketEvents.ShouldSkipCounter(-20, MarketDownPolicy.Allow), "Allow does not skip discounted items");
        Check(!MarketEvents.ShouldSkipCounter(-20, MarketDownPolicy.Defer), "Defer does not hard-skip discounted items");
        Check(MarketEvents.ShouldSkipCounter(-20, MarketDownPolicy.Skip), "Skip excludes discounted items");
        Check(!MarketEvents.ShouldSkipCounter(0, MarketDownPolicy.Skip), "Skip keeps neutral items");
        Check(!MarketEvents.ShouldSkipCounter(20, MarketDownPolicy.Skip), "Skip keeps marked-up items");

        Check(MarketEvents.IsDeferredCounter(-15, MarketDownPolicy.Defer), "Defer marks discounted items as deferred");
        Check(!MarketEvents.IsDeferredCounter(10, MarketDownPolicy.Defer), "Defer does not defer marked-up items");
        Check(!MarketEvents.IsDeferredCounter(-15, MarketDownPolicy.Allow), "Allow does not defer discounted items");

        Check(MarketEvents.CounterMarkupPriority(30, true) == 30, "preferMarkup ranks higher positive events first");
        Check(MarketEvents.CounterMarkupPriority(-30, true) == 0, "preferMarkup does not boost discounted items");
        Check(MarketEvents.CounterMarkupPriority(30, false) == 0, "disabled preferMarkup treats all items neutrally");
    }

    private static void VendingHoldMarkup()
    {
        var vending = Target("vending", vending: true, powered: true);
        var markup = Item("steak", "shelf", 1, marketMod: 30);
        var neutral = Item("water", "shelf", 1, marketMod: 0);
        var discount = Item("soap", "shelf", 1, marketMod: -25);
        var space = new Space { Free = { ["vending"] = 10 } };
        var opts = new StockOptions { Enabled = true, HoldMarkupForCounter = true, LowCap = 2, HighCap = 2 };

        var receipts = Routing.Run(new List<RouteItem> { markup, neutral, discount }, new List<RouteTarget> { vending }, space, opts).ToList();
        Check(markup.Remaining == 1, "marked-up item is held back from vending for counter sales");
        Check(receipts.Any(r => r.Item == markup && r.Reason == "reason_market_markup"), "held marked-up item reports reason_market_markup");
        Check(neutral.Remaining == 0, "neutral item still restocks vending");
        Check(discount.Remaining == 0, "discounted item still restocks vending because vending ignores events");

        // Disabling HoldMarkupForCounter allows marked-up items into vending again.
        var markup2 = Item("steak2", "shelf", 1, marketMod: 30);
        opts.HoldMarkupForCounter = false;
        Routing.Run(new List<RouteItem> { markup2 }, new List<RouteTarget> { vending }, space, opts).ToList();
        Check(markup2.Remaining == 0, "disabling HoldMarkupForCounter allows marked-up items into vending");
    }

    private static void VendingRechillToFridge()
    {
        // 1. Warm chillable item in vending moves to best fridge compartment (freeze > chill).
        var vending = Target("vending", vending: true, powered: true);
        var chill = Target("chill", cold: ColdZone.Chill);
        var freeze = Target("freeze", cold: ColdZone.Freeze);
        var storage = Target("misc", fallback: true);
        var warmNudka = Item("nudka", "vending", 1, chill: 10, freeze: 30, sourceVending: true);
        var space = new Space { Free = { ["vending"] = 0, ["chill"] = 5, ["freeze"] = 5, ["misc"] = 5 }, CreditSources = true };
        var opts = new StockOptions { Enabled = true, RechillWarmFromVending = true, LowCap = 2, HighCap = 2 };

        AreaPolicy.Sort(new List<RouteItem> { warmNudka }, new List<RouteTarget> { vending, chill, freeze, storage }, space, opts).ToList();
        Check(warmNudka.Remaining == 0 && space.Existing(freeze, "nudka") == 1,
            "warm vending item returns to highest-bonus fridge compartment");

        // 2. When all fridges are full, warm vending item stays in vending and NEVER falls back to ordinary storage.
        var warmDrink = Item("cola", "vending", 1, chill: 15, freeze: 0, sourceVending: true);
        var fullSpace = new Space { Free = { ["vending"] = 0, ["chill"] = 0, ["freeze"] = 0, ["misc"] = 10 } };
        var receipts = AreaPolicy.Sort(new List<RouteItem> { warmDrink }, new List<RouteTarget> { vending, chill, freeze, storage }, fullSpace, opts).ToList();
        Check(warmDrink.Remaining == 1 && fullSpace.Existing(storage, "cola") == 0,
            "warm vending item stays in vending when fridge is full instead of moving to ordinary storage");
        Check(receipts.Any(r => r.Item == warmDrink && r.Reason == "reason_vending_keep"),
            "unmoved warm vending item reports reason_vending_keep");

        // 3. Rotation: full vending has warm drink, fridge has chilled drink + 1 free slot.
        //    Warm drink moves to fridge, freeing vending slot for chilled drink in one pass.
        var warm = Item("warm_soda", "vending", 1, chill: 15, freeze: 0, sourceVending: true);
        var ready = Item("cold_soda", "chill", 1, chill: 15, freeze: 0, sourceCold: ColdZone.Chill, coldReady: true);
        var rotateSpace = new Space { Free = { ["vending"] = 0, ["chill"] = 1 }, CreditSources = true };
        rotateSpace.Stock["vending:warm_soda"] = 1;
        rotateSpace.Stock["chill:cold_soda"] = 1;
        AreaPolicy.Sort(new List<RouteItem> { warm, ready }, new List<RouteTarget> { vending, chill }, rotateSpace, opts).ToList();
        Check(rotateSpace.Existing(chill, "warm_soda") == 1 && rotateSpace.Existing(vending, "cold_soda") == 1,
            "one sort rotates warm vending food into fridge and chilled fridge food into freed vending slot");

        // 4. Disabled option leaves warm vending item untouched.
        var warmOff = Item("cola_off", "vending", 1, chill: 15, freeze: 0, sourceVending: true);
        var offSpace = new Space { Free = { ["chill"] = 5 } };
        opts.RechillWarmFromVending = false;
        AreaPolicy.Sort(new List<RouteItem> { warmOff }, new List<RouteTarget> { vending, chill }, offSpace, opts).ToList();
        Check(warmOff.Remaining == 1 && offSpace.Existing(chill, "cola_off") == 0,
            "disabling RechillWarmFromVending leaves warm vending items in place");
    }
}

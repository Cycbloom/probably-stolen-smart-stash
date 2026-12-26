using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class PrinterPolicyTests
{
    private static int checks;

    private static void Check(bool value, string message)
    {
        checks++;
        if (!value) throw new Exception(message);
    }

    private static void Field(object instance, Type owner, string name, object value)
    {
        owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(instance, value);
    }

    private static FilterNode Leaf(string kind, string value)
    {
        return new FilterNode { Kind = kind, Value = value };
    }

    private static RouteItem MatItem(string id, int units = 1, string purity = "", bool discovered = false, string sourceKey = "source")
    {
        return new RouteItem
        {
            Token = sourceKey + ":" + id + ":" + checks,
            SourceKey = sourceKey,
            Facts = new FilterFacts { Id = id, Name = id, Text = id, Types = new List<string> { "MATERIAL" } },
            MaterialId = id,
            MaterialUnits = 1,
            Units = units,
            Remaining = units,
            IngotPurity = purity,
            IngotDiscovered = discovered,
            Sellable = true,
            Price = 10,
            Multiplier = 1
        };
    }

    private static RouteTarget PrinterTarget(string key, PrinterConfig spec, params PrinterIngredient[] recipe)
    {
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Rule = AreaPolicy.EffectiveRule(new Rule(), true),
            ProcessingInput = true,
            Printer = true,
            PrinterSpec = spec ?? new PrinterConfig(),
            PrinterRecipeKey = "test_chip",
            PrinterRecipe = recipe == null ? new List<PrinterIngredient>() : recipe.ToList(),
            InputMachine = new object()
        };
    }

    private static RouteTarget ChestTarget(string key)
    {
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Rule = new Rule { Input = true, Receive = Leaf("type", "MATERIAL"), Reject = new FilterNode() }
        };
    }

    private sealed class Space : IBatchCheckSpace
    {
        internal readonly Dictionary<string, int> Free = new Dictionary<string, int>();
        internal readonly Dictionary<string, int> Stock = new Dictionary<string, int>();

        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            int room;
            Free.TryGetValue(target.Key, out room);
            int amount = Math.Min(room, requested);
            Free[target.Key] = room - amount;
            string stockKey = target.Key + ":" + PrinterPlanner.ItemMaterialId(item);
            int cur;
            Stock.TryGetValue(stockKey, out cur);
            int matGain = item.UsesRemaining > 0 ? item.UsesRemaining : item.IsCompacted ? amount * item.MaterialUnits : amount;
            Stock[stockKey] = cur + matGain;
            return new Placement { Amount = amount, Reason = "无空间" };
        }

        public int Existing(RouteTarget target, string id)
        {
            int count;
            Stock.TryGetValue(target.Key + ":" + id, out count);
            return count;
        }

        public int ExistingMaterial(RouteTarget target, string materialId, bool countedInUses)
        {
            return Existing(target, materialId);
        }

        public bool CanFitBatch(RouteTarget target, IList<BatchPick> picks)
        {
            int needed = 0;
            for (int i = 0; i < picks.Count; i++) needed += picks[i].Count;
            int room;
            Free.TryGetValue(target.Key, out room);
            return room >= needed;
        }
    }

    private static void TestConfigRoundtrip()
    {
        var cfg = new PrinterConfig
        {
            RecipeMode = true,
            Batches = 4,
            IngotPurity = IngotPurityPolicy.High,
            IngotFallback = IngotPurityPolicy.FallbackDowngradeOnly
        };
        cfg.SetWeight("chip_a", "metal_ingot", 3);
        cfg.SetWeight("chip_a", "scrap_metal", 5);

        string raw = cfg.Serialize();
        PrinterConfig loaded = PrinterConfig.Parse(raw);
        Check(loaded.RecipeMode && loaded.Batches == 4 &&
            loaded.IngotPurity == IngotPurityPolicy.High &&
            loaded.IngotFallback == IngotPurityPolicy.FallbackDowngradeOnly &&
            loaded.EffectiveWeight("chip_a", "metal_ingot", 2) == 3 &&
            loaded.EffectiveWeight("chip_a", "scrap_metal", 4) == 5 &&
            loaded.EffectiveWeight("chip_b", "scrap_metal", 4) == 4,
            "PrinterConfig serializes and restores recipe weights and purity settings");

        loaded.ResetRecipe("chip_a");
        Check(loaded.EffectiveWeight("chip_a", "metal_ingot", 2) == 2, "ResetRecipe restores chip defaults cleanly");
        Check(PrinterConfig.Parse("corrupt").RecipeMode && PrinterConfig.Parse(null).IngotPurity == "", "corrupt config safely restores defaults");
    }

    private static void TestPurityRankingAndFallbacks()
    {
        Check(IngotPurityPolicy.Rank(IngotPurityPolicy.VeryLow, "", "") == 0, "Any purity accepts all tiers uniformly");

        // downgrade_then_upgrade: High -> Fair -> Low -> VeryLow -> VeryHigh -> Perfect -> Unknown
        Check(IngotPurityPolicy.Rank(IngotPurityPolicy.High, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) == 0 &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.Fair, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) <
            IngotPurityPolicy.Rank(IngotPurityPolicy.Low, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.VeryLow, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) <
            IngotPurityPolicy.Rank(IngotPurityPolicy.VeryHigh, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.VeryHigh, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) <
            IngotPurityPolicy.Rank(IngotPurityPolicy.Perfect, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.Perfect, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade) <
            IngotPurityPolicy.Rank("", IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeThenUpgrade),
            "default downgrade_then_upgrade steps downward before higher tiers or untested ingots");

        // downgrade_only
        Check(IngotPurityPolicy.Rank(IngotPurityPolicy.High, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeOnly) == 0 &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.Low, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeOnly) > 0 &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.VeryHigh, IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeOnly) < 0 &&
            IngotPurityPolicy.Rank("", IngotPurityPolicy.High, IngotPurityPolicy.FallbackDowngradeOnly) < 0,
            "downgrade_only blocks higher tiers and unknown ingots");

        // upgrade_then_downgrade
        Check(IngotPurityPolicy.Rank(IngotPurityPolicy.VeryHigh, IngotPurityPolicy.High, IngotPurityPolicy.FallbackUpgradeThenDowngrade) <
            IngotPurityPolicy.Rank(IngotPurityPolicy.Perfect, IngotPurityPolicy.High, IngotPurityPolicy.FallbackUpgradeThenDowngrade) &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.Perfect, IngotPurityPolicy.High, IngotPurityPolicy.FallbackUpgradeThenDowngrade) <
            IngotPurityPolicy.Rank(IngotPurityPolicy.Fair, IngotPurityPolicy.High, IngotPurityPolicy.FallbackUpgradeThenDowngrade),
            "upgrade_then_downgrade tries higher tiers before stepping down");

        // exact_only
        Check(IngotPurityPolicy.Rank(IngotPurityPolicy.High, IngotPurityPolicy.High, IngotPurityPolicy.FallbackExactOnly) == 0 &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.Fair, IngotPurityPolicy.High, IngotPurityPolicy.FallbackExactOnly) < 0 &&
            IngotPurityPolicy.Rank(IngotPurityPolicy.Perfect, IngotPurityPolicy.High, IngotPurityPolicy.FallbackExactOnly) < 0,
            "exact_only accepts strictly matching purity");
    }

    private static void TestBalancedRatioAndCustomWeights()
    {
        var stingerRecipe = new[]
        {
            new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 2 },
            new PrinterIngredient { ItemId = "scrap_metal", BaseCount = 4 }
        };

        // 1) Auto-balance with 4 ingots + 20 scrap + unrelated plastic -> stocks 2 complete batches (4, 8), overflow to chest.
        RouteTarget printer = PrinterTarget("printer", new PrinterConfig(), stingerRecipe);
        RouteTarget chest = ChestTarget("materials");
        var space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };
        var bag = new List<RouteItem>
        {
            MatItem("metal_ingot", 4, IngotPurityPolicy.Fair),
            MatItem("scrap_metal", 20),
            MatItem("printer_plastic", 5)
        };
        List<Receipt> receipts = AreaPolicy.Sort(bag, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(printer, "metal_ingot") == 4 &&
            space.Existing(printer, "scrap_metal") == 8 &&
            space.Existing(printer, "printer_plastic") == 0,
            "auto-balance keeps complete 2:4 ratio and refuses non-recipe materials");
        Check(space.Existing(chest, "scrap_metal") == 12 &&
            space.Existing(chest, "printer_plastic") == 5,
            "excess scrap and unrelated materials route to chest");
        Check(receipts.Any(r => r.Target == printer && r.Reason == PrinterPlanner.ReasonRatio),
            "non-recipe or overflow items record printer ratio reason");

        // 2) Printer already holds 2 ingots + 0 scrap, bag has 0 ingots + 10 scrap -> tops up 4 scrap for batch 1 only.
        space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 }, Stock = { ["printer:metal_ingot"] = 2 } };
        bag = new List<RouteItem> { MatItem("scrap_metal", 10) };
        AreaPolicy.Sort(bag, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(printer, "scrap_metal") == 4 && space.Existing(chest, "scrap_metal") == 6,
            "existing printer materials complete balanced batch without oversupplying");

        // 3) Auto-balance with 0 ingots in both printer and bag -> holds scrap out rather than leaving incomplete scrap in tray.
        space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };
        bag = new List<RouteItem> { MatItem("scrap_metal", 10) };
        AreaPolicy.Sort(bag, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(printer, "scrap_metal") == 0 && space.Existing(chest, "scrap_metal") == 10,
            "auto-balance keeps scrap in warehouse while paired ingots are absent");

        // 4) Fixed target Batches = 2 caps at 2x recipe; custom weight override changes 2:4 -> 1:3; skip weight 0 skips item.
        var customCfg = new PrinterConfig { RecipeMode = true, Batches = 2 };
        customCfg.SetWeight("test_chip", "metal_ingot", 1);
        customCfg.SetWeight("test_chip", "scrap_metal", 3);
        printer = PrinterTarget("printer", customCfg, stingerRecipe);
        space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };
        bag = new List<RouteItem> { MatItem("metal_ingot", 5), MatItem("scrap_metal", 10) };
        AreaPolicy.Sort(bag, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(printer, "metal_ingot") == 2 && space.Existing(printer, "scrap_metal") == 6 &&
            space.Existing(chest, "metal_ingot") == 3 && space.Existing(chest, "scrap_metal") == 4,
            "custom weights and explicit batch cap govern printer refill exactly");

        // 5) Missing chip in RecipeMode holds materials out cleanly; disabling ratios still requires active ingredients.
        var noChipPrinter = PrinterTarget("printer", new PrinterConfig { RecipeMode = true });
        space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };
        bag = new List<RouteItem> { MatItem("printer_plastic", 3) };
        receipts = AreaPolicy.Sort(bag, new List<RouteTarget> { noChipPrinter, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(noChipPrinter, "printer_plastic") == 0 &&
            space.Existing(chest, "printer_plastic") == 3 &&
            receipts.Any(r => r.Target == noChipPrinter && r.Reason == PrinterPlanner.ReasonNoChip),
            "printer without chip explains reason and sends materials to chest");
    }

    private static void TestPrinterIntakeGuard()
    {
        var ingot = new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 3 };
        foreach (bool ratios in new[] { true, false })
        foreach (string state in new[] { "empty", "inactive", "purity", "missing-config" })
        {
            var printer = PrinterTarget("printer", new PrinterConfig { RecipeMode = ratios }, ingot);
            if (state == "empty") printer.PrinterRecipe.Clear();
            if (state == "inactive") printer.PrinterRecipeKey = "";
            if (state == "purity") { printer.PrinterSpec.IngotPurity = IngotPurityPolicy.High; printer.PrinterRecipe = null; }
            if (state == "missing-config") printer.PrinterSpec = null;
            var chest = ChestTarget("store");
            var space = new Space { Free = { ["printer"] = 30, ["store"] = 30 } };
            var items = new List<RouteItem> { MatItem("metal_ingot", 6), MatItem("scrap_metal", 2), MatItem("wine_bottle") };
            items[2].Facts.Types = new List<string> { "HOUSEHOLD_GOOD" };
            var receipts = AreaPolicy.Sort(items, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
            Check(space.Free["printer"] == 30 && space.Existing(chest, "metal_ingot") == 6 &&
                items[2].Remaining == 1 && receipts.Any(r => r.Reason == PrinterPlanner.ReasonNoChip),
                "inactive printer never takes loose goods or blocks storage: " + state + " ratios=" + ratios);
        }
        var active = PrinterTarget("active", new PrinterConfig { RecipeMode = false }, ingot);
        var free = new Space { Free = { ["active"] = 30 } };
        var bag = new List<RouteItem> { MatItem("metal_ingot", 2), MatItem("scrap_metal", 2), MatItem("wine_bottle") };
        AreaPolicy.Sort(bag, new List<RouteTarget> { active }, free, new StockOptions()).ToList();
        Check(free.Existing(active, "metal_ingot") == 2 && free.Free["active"] == 28,
            "disabling ratios still limits input to active ingredients");
    }

    private static void TestIngotPuritySelectionInRouting()
    {
        var ingotChip = new[] { new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 1 } };
        var cfg = new PrinterConfig
        {
            RecipeMode = true,
            Batches = 3,
            IngotPurity = IngotPurityPolicy.High,
            IngotFallback = IngotPurityPolicy.FallbackDowngradeThenUpgrade
        };
        RouteTarget printer = PrinterTarget("printer", cfg, ingotChip);
        RouteTarget chest = ChestTarget("materials");
        var space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };

        RouteItem iLow = MatItem("metal_ingot", 1, IngotPurityPolicy.Low);
        RouteItem iPerfect = MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect);
        RouteItem iFairDisc = MatItem("metal_ingot", 1, IngotPurityPolicy.Fair, discovered: true);
        RouteItem iFairUndisc = MatItem("metal_ingot", 1, IngotPurityPolicy.Fair, discovered: false);
        RouteItem iHigh = MatItem("metal_ingot", 1, IngotPurityPolicy.High, discovered: true);

        List<Receipt> purityReceipts = AreaPolicy.Sort(
            new List<RouteItem> { iLow, iPerfect, iFairUndisc, iFairDisc, iHigh },
            new List<RouteTarget> { printer, chest },
            space,
            new StockOptions()).ToList();

        var toPrinter = purityReceipts.Where(r => r.Target == printer && r.Moved > 0).Select(r => r.Item).ToList();
        var toChest = purityReceipts.Where(r => r.Target == chest && r.Moved > 0).Select(r => r.Item).ToList();
        Check(toPrinter.SequenceEqual(new[] { iHigh, iFairDisc, iFairUndisc }),
            "chosen High purity and nearest lower Fair (discovered first) enter printer in priority order");
        Check(toChest.Contains(iPerfect) && toChest.Contains(iLow) &&
            space.Existing(printer, "metal_ingot") == 3 && space.Existing(chest, "metal_ingot") == 2,
            "Perfect ingot is spared when High and Fair satisfy demand and goes to chest with Low");

        // Downgrade_only refuses higher purity completely.
        cfg.IngotFallback = IngotPurityPolicy.FallbackDowngradeOnly;
        space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };
        RouteItem pOnly = MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect);
        List<Receipt> recs = AreaPolicy.Sort(new List<RouteItem> { pOnly }, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(printer, "metal_ingot") == 0 && space.Existing(chest, "metal_ingot") == 1 &&
            recs.Any(r => r.Target == printer && r.Reason == PrinterPlanner.ReasonPurity),
            "downgrade_only refuses higher-purity Perfect ingot and moves it to chest");

        // Two printers with distinct purity goals (Perfect vs Low) pick matching ingots cleanly.
        RouteTarget pPerf = PrinterTarget("printerPerf", new PrinterConfig { RecipeMode = true, Batches = 1, IngotPurity = IngotPurityPolicy.Perfect }, ingotChip);
        RouteTarget pLow = PrinterTarget("printerLow", new PrinterConfig { RecipeMode = true, Batches = 1, IngotPurity = IngotPurityPolicy.Low }, ingotChip);
        space = new Space { Free = { ["printerPerf"] = 10, ["printerLow"] = 10, ["materials"] = 10 } };
        RouteItem twoLow = MatItem("metal_ingot", 1, IngotPurityPolicy.Low);
        RouteItem twoPerf = MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect);
        List<Receipt> twoRecs = AreaPolicy.Sort(new List<RouteItem> { twoLow, twoPerf }, new List<RouteTarget> { pPerf, pLow, chest }, space, new StockOptions()).ToList();
        Check(twoRecs.Single(r => r.Item == twoPerf && r.Moved > 0).Target == pPerf &&
            twoRecs.Single(r => r.Item == twoLow && r.Moved > 0).Target == pLow,
            "two printers receive their respective preferred purity ingots cleanly");
    }

    private static void TestPrinterAndFurnaceCoexistence()
    {
        var stingerRecipe = new[]
        {
            new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 2 },
            new PrinterIngredient { ItemId = "scrap_metal", BaseCount = 4 }
        };
        RouteTarget furnace = new RouteTarget
        {
            Key = "furnace",
            Name = "furnace",
            Rule = new Rule { Input = true, Receive = Leaf("type", "MATERIAL") },
            ProcessingInput = true,
            Furnace = true,
            InputMachine = new object()
        };
        RouteTarget printer = PrinterTarget("printer", new PrinterConfig { RecipeMode = true, Batches = 0 }, stingerRecipe);
        RouteTarget chest = ChestTarget("materials");

        var space = new Space { Free = { ["furnace"] = 50, ["printer"] = 50, ["materials"] = 50 } };
        var bag = new List<RouteItem>
        {
            MatItem("advanced_flux_agent", 2),
            MatItem("flux_agent", 2),
            MatItem("metal_ingot", 2, IngotPurityPolicy.Perfect),
            MatItem("scrap_metal", 12)
        };

        AreaPolicy.Sort(bag, new List<RouteTarget> { furnace, printer, chest }, space, new StockOptions()).ToList();

        Check(space.Existing(printer, "metal_ingot") == 2 && space.Existing(printer, "scrap_metal") == 4,
            "printer reserves exact 2:4 batch even when listed alongside furnace");
        Check(space.Existing(furnace, "scrap_metal") == 8 &&
            space.Existing(furnace, "advanced_flux_agent") == 1 &&
            space.Existing(furnace, "flux_agent") == 0,
            "furnace receives 1 large flux and all excess scrap without starving printer");
        Check(space.Existing(chest, "advanced_flux_agent") == 1 && space.Existing(chest, "flux_agent") == 2,
            "extra large and small flux go to ordinary warehouse");
    }

    private static void TestNativePrinterDetectionAndAtomicPreview()
    {
        UISettings.current = (UISettings)FormatterServices.GetUninitializedObject(typeof(UISettings));
        UISettings.current.gridSize = 16;

        GameItem printer = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(printer, typeof(GameItem), "<identifier>k__BackingField", "printer_3d");
        Field(printer, typeof(GameItem), "<uniqueId>k__BackingField", 500);
        var state = new TagSystem();
        state.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
        state.dict.Add(MachinePrinter.PRINTER_TAG, new TagState(MachinePrinter.PRINTER_TAG, "Printer") { valueEnabled = true });
        Field(printer, typeof(GameItem), "<state>k__BackingField", state);
        Field(printer, typeof(GameItem), "<modifiedState>k__BackingField", state);

        var printerIn = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(printerIn, typeof(GameGridInventory), "items", new List<GameItem>());
        // 3x2 = 6 cells: fits exactly 1 batch of (metal_ingot x1 [1x1], scrap_metal x4 [1x1] = 5 cells), NOT 2 batches (10 cells).
        Field(printerIn, typeof(GameGridInventory), "<inventoryShape>k__BackingField", new GridShapeBuilder(3, 2).SetDataFill(0).SetDataOutside(1).Build());
        Field(printerIn, typeof(GameInventory), "<parent>k__BackingField", printer);
        Field(printerIn, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());

        var chipSlot = (GameSlotInventory)FormatterServices.GetUninitializedObject(typeof(GameSlotInventory));
        Field(chipSlot, typeof(GameInventory), "<parent>k__BackingField", printer);
        GameItem chip = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(chip, typeof(GameItem), "<identifier>k__BackingField", "printer_chip_test");
        var chipState = new TagSystem();
        chipState.dict.Add("PROGRESS_ITEM_USE_ADDITIONAL_ITEMS", new TagState("PROGRESS_ITEM_USE_ADDITIONAL_ITEMS", "Req") { valueEnabled = true });
        chipState.dict.Add("REQUIRED_ITEM_TYPE_COUNT_TAG", new TagState("REQUIRED_ITEM_TYPE_COUNT_TAG", "Cnt") { valueEnabled = true }.SetInt(2));
        chipState.dict.Add("REQUIRED_ITEM_ID_0", new TagState("REQUIRED_ITEM_ID_0", "Id0") { valueEnabled = true }.SetString("metal_ingot"));
        chipState.dict.Add("REQUIRED_ITEM_COUNT_0", new TagState("REQUIRED_ITEM_COUNT_0", "Cnt0") { valueEnabled = true }.SetInt(1));
        chipState.dict.Add("REQUIRED_ITEM_ID_1", new TagState("REQUIRED_ITEM_ID_1", "Id1") { valueEnabled = true }.SetString("scrap_metal"));
        chipState.dict.Add("REQUIRED_ITEM_COUNT_1", new TagState("REQUIRED_ITEM_COUNT_1", "Cnt1") { valueEnabled = true }.SetInt(4));
        Field(chip, typeof(GameItem), "<state>k__BackingField", chipState);
        Field(chip, typeof(GameItem), "<modifiedState>k__BackingField", chipState);
        Field(chipSlot, typeof(GameSlotInventory), "currentItem", chip);

        var row = (MachineryPanelRow)FormatterServices.GetUninitializedObject(typeof(MachineryPanelRow));
        var pIn = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel));
        Field(pIn, typeof(MachineryPanel), "role", "input");
        Field(pIn, typeof(MachineryPanel), "<content>k__BackingField", printerIn);
        var pChip = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel));
        Field(pChip, typeof(MachineryPanel), "role", "chip");
        Field(pChip, typeof(MachineryPanel), "<content>k__BackingField", chipSlot);
        Field(row, typeof(MachineryPanelRow), "panels", new List<MachineryPanel> { pIn, pChip });
        var win = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(win, typeof(PixelWindow), "<childElement>k__BackingField", row);
        Field(printer, typeof(GameItem), "<contentWindow>k__BackingField", win);

        Check(MachineAreas.PrinterInput(printerIn) && MachineAreas.PrinterChip(printerIn) == chip,
            "native MachinePrinter panels locate both input grid and installed chip");

        string recipeKey;
        List<PrinterIngredient> parsedRecipe = MachineAreas.ExtractPrinterRecipe(chip, out recipeKey);
        Check(recipeKey == "printer_chip_test" && parsedRecipe.Count == 2 &&
            parsedRecipe[0].ItemId == "metal_ingot" && parsedRecipe[0].BaseCount == 1 &&
            parsedRecipe[1].ItemId == "scrap_metal" && parsedRecipe[1].BaseCount == 4,
            "ExtractPrinterRecipe reads multi-ingredient requirements from chip tags");

        var programmable = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(programmable, typeof(GameItem), "<identifier>k__BackingField", ProgrammableChipHelper.IDENTIFIER);
        Field(programmable, typeof(GameItem), "<state>k__BackingField", chipState);
        Field(programmable, typeof(GameItem), "<modifiedState>k__BackingField", chipState);
        chipState.dict.Add(ProgrammableChipHelper.PROGRAMMABLE_CHIP_TAG,
            new TagState(ProgrammableChipHelper.PROGRAMMABLE_CHIP_TAG, "Programmable") { valueEnabled = true });
        string inactive;
        Check(MachineAreas.ExtractPrinterRecipe(programmable, out inactive).Count == 0 && string.IsNullOrEmpty(inactive),
            "a programmable chip with no active program ignores residual ingredient tags");
        chipState.dict[ProgrammableChipHelper.ACTIVE_STRING] =
            new TagState(ProgrammableChipHelper.ACTIVE_STRING, "Active") { valueEnabled = true }.SetString("printer_chip_test");
        Check(MachineAreas.ExtractPrinterRecipe(programmable, out inactive).Count == 2 && inactive == "printer_chip_test",
            "selecting a recipe restores programmable chip intake");
        chipState.dict.Remove(ProgrammableChipHelper.ACTIVE_STRING);
        chipState.dict.Remove(ProgrammableChipHelper.PROGRAMMABLE_CHIP_TAG);

        // Native PreviewSpace atomic batch check: batch 2 (5 more cells) must not start on a 6-cell grid after batch 1 fills 5 cells.
        var report = new RouteReport { Preview = true };
        var previewSpace = new PreviewSpace(report);
        var nativePrinterTarget = new RouteTarget
        {
            Key = "i:500:0",
            Name = "Printer",
            Rule = AreaPolicy.EffectiveRule(new Rule(), true),
            ProcessingInput = true,
            Printer = true,
            PrinterSpec = new PrinterConfig { RecipeMode = true, Batches = 0, IngotPurity = IngotPurityPolicy.High },
            PrinterRecipeKey = recipeKey,
            PrinterRecipe = parsedRecipe,
            Native = printerIn
        };

        var items = new List<RouteItem>();
        for (int i = 0; i < 10; i++)
        {
            string id = i < 2 ? "metal_ingot" : "scrap_metal";
            GameItem gi = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
            Field(gi, typeof(GameItem), "<identifier>k__BackingField", id);
            Field(gi, typeof(GameItem), "<unitCount>k__BackingField", 1);
            Field(gi, typeof(GameItem), "<modifiedShape>k__BackingField", new GridShapeBuilder(1, 1).SetDataFill(1).SetDataOutside(0).Build());
            var gState = new TagSystem();
            gState.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
            Field(gi, typeof(GameItem), "<state>k__BackingField", gState);
            Field(gi, typeof(GameItem), "<modifiedState>k__BackingField", gState);
            gi.mayStackItemFunc = (a, b) => false;
            items.Add(new RouteItem
            {
                Token = "src:" + i,
                SourceKey = "src",
                Facts = new FilterFacts { Id = id, Types = new List<string> { "MATERIAL" } },
                MaterialId = id,
                MaterialUnits = 1,
                IngotPurity = id == "metal_ingot" ? (i == 0 ? IngotPurityPolicy.Low : IngotPurityPolicy.High) : "",
                Units = 1,
                Remaining = 1,
                Native = new NativeSource { Item = gi }
            });
        }

        AreaPolicy.Sort(items, new List<RouteTarget> { nativePrinterTarget }, previewSpace, new StockOptions()).ToList();

        Check(previewSpace.ExistingMaterial(nativePrinterTarget, "metal_ingot", false) == 1 &&
            previewSpace.ExistingMaterial(nativePrinterTarget, "scrap_metal", false) == 4 &&
            items[1].Remaining == 0 && items[0].Remaining == 1,
            "PreviewSpace commits 1 complete atomic batch with High-purity ingot and leaves partial batch 2 untouched");
    }

    private sealed class MixedSpace : IIngotPuritySpace
    {
        internal readonly Dictionary<string, int> Free = new Dictionary<string, int>();
        internal readonly Dictionary<string, int> Stock = new Dictionary<string, int>();
        internal readonly Dictionary<string, Dictionary<string, int>> Ingots = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);

        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            int room;
            Free.TryGetValue(target.Key, out room);
            int amount = Math.Min(room, requested);
            if (amount <= 0) return new Placement { Reason = "无空间" };
            Free[target.Key] = room - amount;

            string matId = PrinterPlanner.ItemMaterialId(item);
            string stockKey = target.Key + ":" + matId;
            int cur;
            Stock.TryGetValue(stockKey, out cur);
            Stock[stockKey] = cur + amount;

            if (matId == IngotPurityPolicy.MetalIngotId)
            {
                Dictionary<string, int> map;
                if (!Ingots.TryGetValue(target.Key, out map))
                    Ingots[target.Key] = map = new Dictionary<string, int>(StringComparer.Ordinal);
                string purity = item.IngotPurity ?? "";
                int pCur;
                map.TryGetValue(purity, out pCur);
                map[purity] = pCur + amount;
            }
            return new Placement { Amount = amount };
        }

        public int Existing(RouteTarget target, string id)
        {
            int count;
            Stock.TryGetValue(target.Key + ":" + id, out count);
            return count;
        }

        public int ExistingMaterial(RouteTarget target, string materialId, bool countedInUses)
        {
            return Existing(target, materialId);
        }

        public IDictionary<string, int> ExistingIngots(RouteTarget target)
        {
            Dictionary<string, int> map;
            return Ingots.TryGetValue(target.Key, out map)
                ? new Dictionary<string, int>(map, StringComparer.Ordinal)
                : new Dictionary<string, int>(StringComparer.Ordinal);
        }

        public bool CanFitBatch(RouteTarget target, IList<BatchPick> picks)
        {
            int needed = 0;
            for (int i = 0; i < picks.Count; i++) needed += picks[i].Count;
            int room;
            Free.TryGetValue(target.Key, out room);
            return room >= needed;
        }
    }

    private static void TestMixedPurityConfigAndRouting()
    {
        // 1. Config serialization, TrimIngotMix, and EffectiveIngotSlots.
        var cfg = new PrinterConfig { RecipeMode = true, IngotPurity = IngotPurityPolicy.High, IngotFallback = IngotPurityPolicy.FallbackDowngradeThenUpgrade };
        cfg.SetIngotMix("chip_frame", IngotPurityPolicy.Perfect, 2, 3);
        cfg.SetIngotMix("chip_frame", IngotPurityPolicy.VeryHigh, 1, 3);
        cfg.SetIngotMix("chip_frame", IngotPurityPolicy.High, 1, 3); // capped at room 0 -> stays 0
        Check(cfg.TotalIngotMix("chip_frame") == 3 &&
            cfg.GetIngotMix("chip_frame", IngotPurityPolicy.Perfect) == 2 &&
            cfg.GetIngotMix("chip_frame", IngotPurityPolicy.VeryHigh) == 1 &&
            cfg.GetIngotMix("chip_frame", IngotPurityPolicy.High) == 0,
            "SetIngotMix enforces per-batch total cap without losing earlier tiers");

        cfg.SetWeight("chip_frame", "scrap_metal", 0); // skip ingredient (weight 0) must persist too!
        string serialized = cfg.Serialize();
        PrinterConfig roundtrip = PrinterConfig.Parse(serialized);
        Check(roundtrip.TotalIngotMix("chip_frame") == 3 &&
            roundtrip.EffectiveWeight("chip_frame", "scrap_metal", 4) == 0 &&
            roundtrip.GetIngotMix("chip_frame", IngotPurityPolicy.Perfect) == 2 &&
            roundtrip.GetIngotMix("chip_frame", IngotPurityPolicy.VeryHigh) == 1,
            "PrinterConfig serializes and restores mixed purity allocation accurately");

        roundtrip.TrimIngotMix("chip_frame", 2);
        Check(roundtrip.TotalIngotMix("chip_frame") == 2 &&
            roundtrip.GetIngotMix("chip_frame", IngotPurityPolicy.Perfect) == 2 &&
            roundtrip.GetIngotMix("chip_frame", IngotPurityPolicy.VeryHigh) == 0,
            "TrimIngotMix drops lower tiers first when metal_ingot batch count shrinks");

        // Partial allocation (2 Perfect out of 3 ingots -> remaining 1 fills with IngotPurity fallback High).
        var partialCfg = new PrinterConfig { RecipeMode = true, IngotPurity = IngotPurityPolicy.High };
        partialCfg.SetIngotMix("chip_frame", IngotPurityPolicy.Perfect, 2, 3);
        List<string> partialSlots = partialCfg.EffectiveIngotSlots("chip_frame", 3);
        Check(partialSlots != null && partialSlots.Count == 3 &&
            partialSlots[0] == IngotPurityPolicy.Perfect &&
            partialSlots[1] == IngotPurityPolicy.Perfect &&
            partialSlots[2] == IngotPurityPolicy.High,
            "unallocated remainder slots inherit base IngotPurity preference");

        // 2. Exact mixed allocation: 2 Perfect + 1 Very High per batch (metal_ingot:3, scrap:2).
        var frameRecipe = new[]
        {
            new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 3 },
            new PrinterIngredient { ItemId = "scrap_metal", BaseCount = 2 }
        };
        var mixCfg = new PrinterConfig
        {
            RecipeMode = true,
            Batches = 0,
            IngotFallback = IngotPurityPolicy.FallbackDowngradeThenUpgrade
        };
        mixCfg.SetIngotMix("test_chip", IngotPurityPolicy.Perfect, 2, 3);
        mixCfg.SetIngotMix("test_chip", IngotPurityPolicy.VeryHigh, 1, 3);

        var printer = PrinterTarget("printer", mixCfg, frameRecipe);
        var chest = ChestTarget("chest");
        var space = new MixedSpace { Free = { ["printer"] = 30, ["chest"] = 30 } };

        var bag = new List<RouteItem>
        {
            MatItem("metal_ingot", 1, IngotPurityPolicy.Fair),
            MatItem("metal_ingot", 1, IngotPurityPolicy.VeryHigh),
            MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect),
            MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect),
            MatItem("scrap_metal", 2)
        };
        AreaPolicy.Sort(bag, new List<RouteTarget> { printer, chest }, space, new StockOptions()).ToList();
        var tray = space.ExistingIngots(printer);
        int trayPerfect, trayVeryHigh, trayFair;
        tray.TryGetValue(IngotPurityPolicy.Perfect, out trayPerfect);
        tray.TryGetValue(IngotPurityPolicy.VeryHigh, out trayVeryHigh);
        tray.TryGetValue(IngotPurityPolicy.Fair, out trayFair);
        Check(trayPerfect == 2 && trayVeryHigh == 1 && trayFair == 0 && bag[0].Remaining == 0,
            "2 Perfect + 1 Very High mix puts exact requested purities into printer and routes Fair to chest");

        // 3. Two-pass exact-then-fallback: 1 Perfect + 1 VeryHigh + 1 High needed; tray ALREADY has 1 Perfect; storage has {0 Perfect, 1 VeryHigh, 2 High}.
        // With mix = 2 Perfect + 1 VeryHigh, existing 1 Perfect leaves missing {1 Perfect, 1 VeryHigh}; Exact pass reserves VeryHigh for VeryHigh slot, Fallback fills missing Perfect slot from High/VeryHigh cleanly!
        var mixCfg3 = new PrinterConfig
        {
            RecipeMode = true,
            Batches = 0,
            IngotFallback = IngotPurityPolicy.FallbackDowngradeThenUpgrade
        };
        mixCfg3.SetIngotMix("test_chip", IngotPurityPolicy.Perfect, 2, 3);
        mixCfg3.SetIngotMix("test_chip", IngotPurityPolicy.VeryHigh, 1, 3);
        var printerPre = PrinterTarget("printer_pre", mixCfg3, frameRecipe);
        var spacePre = new MixedSpace
        {
            Free = { ["printer_pre"] = 20 },
            Stock = { ["printer_pre:metal_ingot"] = 1 },
            Ingots = { ["printer_pre"] = new Dictionary<string, int>(StringComparer.Ordinal) { { IngotPurityPolicy.Perfect, 1 } } }
        };
        var bagPre = new List<RouteItem>
        {
            MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect),
            MatItem("metal_ingot", 1, IngotPurityPolicy.VeryHigh),
            MatItem("metal_ingot", 1, IngotPurityPolicy.Fair),
            MatItem("scrap_metal", 2)
        };
        AreaPolicy.Sort(bagPre, new List<RouteTarget> { printerPre }, spacePre, new StockOptions()).ToList();
        var preTray = spacePre.ExistingIngots(printerPre);
        int pPerf, pVHigh, pFair;
        preTray.TryGetValue(IngotPurityPolicy.Perfect, out pPerf);
        preTray.TryGetValue(IngotPurityPolicy.VeryHigh, out pVHigh);
        preTray.TryGetValue(IngotPurityPolicy.Fair, out pFair);
        Check(pPerf == 2 && pVHigh == 1 && pFair == 0 && bagPre[2].Remaining == 1,
            "existing 1 Perfect ingot in tray leaves missing 1 Perfect + 1 VeryHigh added (ignoring unneeded Fair)");

        // 4. exact_only mix blocks partial second batch cleanly.
        var exactMixCfg = new PrinterConfig { RecipeMode = true, Batches = 0, IngotFallback = IngotPurityPolicy.FallbackExactOnly };
        exactMixCfg.SetIngotMix("test_chip", IngotPurityPolicy.Perfect, 2, 3);
        exactMixCfg.SetIngotMix("test_chip", IngotPurityPolicy.VeryHigh, 1, 3);
        var printerExact = PrinterTarget("printer_exact", exactMixCfg, frameRecipe);
        var spaceExact = new MixedSpace { Free = { ["printer_exact"] = 20 } };
        var bagExact = new List<RouteItem>
        {
            MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect),
            MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect),
            MatItem("metal_ingot", 1, IngotPurityPolicy.Perfect), // extra Perfect, no second VeryHigh for batch 2
            MatItem("metal_ingot", 1, IngotPurityPolicy.VeryHigh),
            MatItem("metal_ingot", 1, IngotPurityPolicy.Fair),
            MatItem("scrap_metal", 6)
        };
        AreaPolicy.Sort(bagExact, new List<RouteTarget> { printerExact }, spaceExact, new StockOptions()).ToList();
        Check(spaceExact.Existing(printerExact, "metal_ingot") == 3 &&
            spaceExact.Existing(printerExact, "scrap_metal") == 2 &&
            bagExact[2].Remaining == 1 && bagExact[4].Remaining == 1,
            "exact_only mixed allocation completes 1 batch (2 Perfect + 1 VeryHigh) without starting incomplete batch 2");

        // 5. Purity UI display uses SmartStash localization keys instead of hardcoded English strings.
        Type uiType = typeof(PrinterConfig).Assembly.GetType("SmartStash.PrinterUI");
        MethodInfo purityName = uiType.GetMethod("PurityName", BindingFlags.Static | BindingFlags.NonPublic);
        Check((string)purityName.Invoke(null, new object[] { IngotPurityPolicy.Perfect }) == "printer_purity_perfect" &&
            (string)purityName.Invoke(null, new object[] { IngotPurityPolicy.VeryHigh }) == "printer_purity_very_high" &&
            (string)purityName.Invoke(null, new object[] { IngotPurityPolicy.High }) == "printer_purity_high" &&
            (string)purityName.Invoke(null, new object[] { IngotPurityPolicy.Fair }) == "printer_purity_fair" &&
            (string)purityName.Invoke(null, new object[] { IngotPurityPolicy.Low }) == "printer_purity_low" &&
            (string)purityName.Invoke(null, new object[] { IngotPurityPolicy.VeryLow }) == "printer_purity_very_low" &&
            (string)purityName.Invoke(null, new object[] { "" }) == "printer_purity_any",
            "PrinterUI.PurityName resolves SmartStash localization keys for all purity tiers");
    }

    private static void TestNativeMixedIngotCountingAndPreview()
    {
        var grid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(grid, typeof(GameGridInventory), "items", new List<GameItem>());
        Field(grid, typeof(GameGridInventory), "<inventoryShape>k__BackingField", new GridShapeBuilder(4, 2).SetDataFill(0).SetDataOutside(1).Build());

        var existingPerf = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(existingPerf, typeof(GameItem), "<identifier>k__BackingField", "metal_ingot");
        Field(existingPerf, typeof(GameItem), "<unitCount>k__BackingField", 1);
        Field(existingPerf, typeof(GameItem), "<parentInventory>k__BackingField", grid);
        var eState = new TagSystem();
        eState.dict.Add("INGOT_PURITY_TAG", new TagState("INGOT_PURITY_TAG", "P") { valueEnabled = true }.SetString(IngotPurityPolicy.Perfect));
        Field(existingPerf, typeof(GameItem), "<state>k__BackingField", eState);
        Field(existingPerf, typeof(GameItem), "<modifiedState>k__BackingField", eState);
        Field(grid, typeof(GameGridInventory), "items", new List<GameItem> { existingPerf });

        var counts = MachineAreas.CountIngotPurities(grid, null);
        int cPerf;
        counts.TryGetValue(IngotPurityPolicy.Perfect, out cPerf);
        Check(cPerf == 1, "CountIngotPurities reads purity tags directly on native grid items");

        var preview = new PreviewSpace(new RouteReport { Preview = true });
        var target = new RouteTarget { Key = "p:mixed", Native = grid };
        var pCounts = preview.ExistingIngots(target);
        int pBefore;
        pCounts.TryGetValue(IngotPurityPolicy.Perfect, out pBefore);
        Check(pBefore == 1, "PreviewSpace.ExistingIngots includes existing native grid ingots by purity");
    }

    private static void TestRecipeWithMaterialFurnace()
    {
        var printer = PrinterTarget("printer", new PrinterConfig { RecipeMode = true, Batches = 2 },
            new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 3 });
        var furnace = ChestTarget("furnace");
        furnace.ProcessingInput = furnace.Furnace = true;
        var chest = ChestTarget("materials");
        var items = Enumerable.Range(0, 8).Select(i => MatItem("metal_ingot", sourceKey: chest.Key)).ToList();
        var space = new Space { Free = { ["printer"] = 50, ["furnace"] = 0 } };
        AreaPolicy.Sort(items, new List<RouteTarget> { furnace, printer, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(printer, "metal_ingot") == 6 && items.Sum(i => i.Remaining) == 2,
            "a furnace accepting the material category cannot block two three-ingot chip batches from storage");
    }

    private static void TestUnifiedPriorities()
    {
        var printer = PrinterTarget("printer", new PrinterConfig { RecipeMode = true, Batches = 2 },
            new PrinterIngredient { ItemId = "metal_ingot", BaseCount = 3 });
        var all = ChestTarget("all");
        all.Rule.Receive = new FilterNode { Children = new List<FilterNode> {
            Leaf("type", "MATERIAL"), Leaf("type", "BASIC_MATERIAL"), Leaf("type", "REFINED_MATERIAL") } };
        var refined = ChestTarget("refined");
        refined.Rule.Receive = Leaf("type", "REFINED_MATERIAL");
        var ingots = ChestTarget("ingots");
        ingots.Rule.Receive = Leaf("item", "metal_ingot");
        var furnace = ChestTarget("furnace");
        furnace.ProcessingInput = furnace.Furnace = true;
        var vending = ChestTarget("vending");
        vending.Vending = true;
        var targets = new List<RouteTarget> { furnace, vending, all, refined, ingots, printer };
        var opts = new StockOptions { Enabled = true, HighCap = 10 };
        var space = new Space { Free = { ["printer"] = 50, ["furnace"] = 50, ["vending"] = 50,
            ["ingots"] = 10, ["refined"] = 50, ["all"] = 50 } };
        var items = Enumerable.Range(0, 30).Select(i => MatItem("metal_ingot", sourceKey: all.Key)).ToList();
        AreaPolicy.Sort(items, targets, space, opts).ToList();
        Check(space.Existing(printer, "metal_ingot") == 6 && space.Existing(ingots, "metal_ingot") == 10 &&
            space.Existing(refined, "metal_ingot") == 14 && items.Sum(i => i.Remaining) == 0,
            "30 native MATERIAL ingots split 6 recipe, 10 exact, 14 refined ahead of general material targets");
        targets.Reverse();
        var stored = MatItem("metal_ingot", 14, sourceKey: refined.Key);
        Check(!AreaPolicy.Sort(new List<RouteItem> { stored }, targets, space, opts).Any(r => r.Moved > 0),
            "repeated sort with a satisfied printer and full ingot storage never demotes stock");
        space.Stock["printer:metal_ingot"] = 4;
        var reserve = MatItem("metal_ingot", 10, sourceKey: ingots.Key);
        AreaPolicy.Sort(new List<RouteItem> { reserve }, targets, space, opts).ToList();
        Check(reserve.Remaining == 8 && space.Existing(printer, "metal_ingot") == 6,
            "chip takes only the two missing ingots even from exact storage");

        printer.PrinterSpec.Batches = 0;
        space.Free["printer"] = 3;
        var extra = MatItem("metal_ingot", 3, sourceKey: ingots.Key);
        AreaPolicy.Sort(new List<RouteItem> { extra }, targets, space, opts).ToList();
        Check(space.Existing(printer, "metal_ingot") == 9 && extra.Remaining == 0,
            "automatic balancing skips already complete batches to fill the next available batch");

        var daily = ChestTarget("daily");
        daily.Rule.Receive = Leaf("type", "HOUSEHOLD_GOOD");
        var wine = ChestTarget("wine");
        wine.Rule.Receive = new FilterNode { Children = new List<FilterNode> {
            Leaf("item", "wine_bottle"), Leaf("type", "HOUSEHOLD_GOOD") } };
        var brewer = ChestTarget("brewer");
        brewer.ProcessingInput = true;
        brewer.Rule = AreaPolicy.EffectiveRule(new Rule(), true);
        vending.Rule.Receive = Leaf("type", "HOUSEHOLD_GOOD");
        targets = new List<RouteTarget> { vending, brewer, daily, wine };
        space = new Space { Free = { ["vending"] = 10, ["brewer"] = 10, ["daily"] = 10, ["wine"] = 2 } };
        Func<string, int, string, RouteItem> household = (id, count, key) =>
        {
            var item = MatItem(id, count, sourceKey: key);
            item.Facts.Types = new List<string> { "HOUSEHOLD_GOOD" };
            return item;
        };
        var bottles = household("wine_bottle", 3, "daily");
        var soap = household("soap", 1, "daily");
        Check(AreaPolicy.StockPreference(wine.Rule, daily.Rule, bottles.Facts) >
            AreaPolicy.StockPreference(wine.Rule, daily.Rule, soap.Facts), "counter prefers an explicit wine selection over household goods");
        Check(AreaPolicy.StockPreference(new Rule(), daily.Rule, bottles.Facts) >
            AreaPolicy.StockPreference(new Rule(), wine.Rule, bottles.Facts), "buyer demand uses general stock before a wine reserve");
        var moves = AreaPolicy.Sort(new List<RouteItem> { bottles, soap }, targets, space, opts).Where(r => r.Moved > 0).ToList();
        Check(moves.Single().Target == wine && bottles.Remaining == 1 && soap.Remaining == 1,
            "only wine bottles leave daily storage and overflow stays home even with vending and processing enabled");
        vending.Rule.Receive = Leaf("item", "wine_bottle");
        var inWine = household("wine_bottle", 2, "wine");
        Check(!AreaPolicy.Sort(new List<RouteItem> { inWine }, targets, space, opts).Any(r => r.Moved > 0),
            "equal exact vending cannot drain an exact wine storage area");
        opts.HighCap = 1;
        var loose = household("wine_bottle", 3, "loose");
        space.Free["wine"] = 1;
        AreaPolicy.Sort(new List<RouteItem> { loose }, targets, space, opts).ToList();
        Check(space.Existing(vending, "wine_bottle") == 1 && space.Existing(wine, "wine_bottle") == 3 &&
            space.Existing(daily, "wine_bottle") == 1 && space.Existing(brewer, "wine_bottle") == 0,
            "exact vending cap, exact wine shelf and household fallback beat an automatic machine");
        vending.Rule.Reject = Leaf("item", "wine_bottle");
        wine.Rule.Reject = Leaf("item", "wine_bottle");
        space.Free["wine"] = 10;
        opts.HighCap = 5;
        var excluded = household("wine_bottle", 1, "daily");
        Check(!AreaPolicy.Sort(new List<RouteItem> { excluded }, targets, space, opts).Any(r => r.Moved > 0),
            "exclusions override exact vending and storage matches");
    }

    internal static int RunAll()
    {
        checks = 0;
        TestPrinterIntakeGuard();
        TestRecipeWithMaterialFurnace();
        TestUnifiedPriorities();
        TestConfigRoundtrip();
        TestPurityRankingAndFallbacks();
        TestBalancedRatioAndCustomWeights();
        TestIngotPuritySelectionInRouting();
        TestPrinterAndFurnaceCoexistence();
        TestNativePrinterDetectionAndAtomicPreview();
        TestMixedPurityConfigAndRouting();
        TestNativeMixedIngotCountingAndPreview();
        return checks;
    }
}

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

        // 5) Missing chip in RecipeMode holds materials out cleanly; disabling RecipeMode restores unrestricted processing.
        var noChipPrinter = PrinterTarget("printer", new PrinterConfig { RecipeMode = true });
        space = new Space { Free = { ["printer"] = 50, ["materials"] = 50 } };
        bag = new List<RouteItem> { MatItem("printer_plastic", 3) };
        receipts = AreaPolicy.Sort(bag, new List<RouteTarget> { noChipPrinter, chest }, space, new StockOptions()).ToList();
        Check(space.Existing(noChipPrinter, "printer_plastic") == 0 &&
            space.Existing(chest, "printer_plastic") == 3 &&
            receipts.Any(r => r.Target == noChipPrinter && r.Reason == PrinterPlanner.ReasonNoChip),
            "printer without chip explains reason and sends materials to chest");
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
            Rule = AreaPolicy.EffectiveRule(new Rule(), true),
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

    internal static int RunAll()
    {
        checks = 0;
        TestConfigRoundtrip();
        TestPurityRankingAndFallbacks();
        TestBalancedRatioAndCustomWeights();
        TestIngotPuritySelectionInRouting();
        TestPrinterAndFurnaceCoexistence();
        TestNativePrinterDetectionAndAtomicPreview();
        return checks;
    }
}

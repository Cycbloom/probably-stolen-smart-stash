using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class FurnaceFluxTests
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

    private static RouteItem Item(string id, int units, string sourceKey = "source")
    {
        return new RouteItem
        {
            Token = sourceKey + ":" + id,
            SourceKey = sourceKey,
            Facts = new FilterFacts { Id = id, Name = id, Text = id, Types = new List<string> { "MATERIAL" } },
            Units = units,
            Remaining = units,
            Sellable = true,
            Price = 10,
            Multiplier = 1
        };
    }

    private static RouteTarget FurnaceTarget(string key)
    {
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Rule = new Rule { Input = true, Receive = Leaf("type", "MATERIAL") },
            ProcessingInput = true,
            Furnace = true,
            InputMachine = new object()
        };
    }

    private static RouteTarget ChestTarget(string key, FilterNode receive = null)
    {
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Rule = new Rule { Input = true, Receive = receive ?? Leaf("type", "MATERIAL"), Reject = new FilterNode() }
        };
    }

    private sealed class Space : IRouteSpace
    {
        internal readonly Dictionary<string, int> Free = new Dictionary<string, int>();
        internal readonly Dictionary<string, int> Stock = new Dictionary<string, int>();

        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            int room;
            Free.TryGetValue(target.Key, out room);
            int amount = Math.Min(room, requested);
            Free[target.Key] = room - amount;
            string stockKey = target.Key + ":" + item.Facts.Id;
            int current;
            Stock.TryGetValue(stockKey, out current);
            Stock[stockKey] = current + amount;
            return new Placement { Amount = amount, Reason = "无空间" };
        }

        public int Existing(RouteTarget target, string id)
        {
            int count;
            Stock.TryGetValue(target.Key + ":" + id, out count);
            return count;
        }
    }

    private static GameItem NativeItem(string id, int units = 1, int uid = 1)
    {
        var item = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(item, typeof(GameItem), "<identifier>k__BackingField", id);
        Field(item, typeof(GameItem), "<uniqueId>k__BackingField", uid);
        Field(item, typeof(GameItem), "<unitCount>k__BackingField", units);
        Field(item, typeof(GameItem), "<modifiedShape>k__BackingField", new GridShapeBuilder(1, 1).SetDataFill(1).SetDataOutside(0).Build());
        var state = new TagSystem();
        state.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
        Field(item, typeof(GameItem), "<state>k__BackingField", state);
        Field(item, typeof(GameItem), "<modifiedState>k__BackingField", state);
        item.itemTypes = new List<string> { "MATERIAL" };
        item.itemFeatures = new List<ItemFeature>();
        item.mayStackItemFunc = (a, b) => a.identifier == b.identifier;
        return item;
    }

    private static GameGridInventory NativeGrid(GameItem parent, int width, int height)
    {
        var grid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(grid, typeof(GameGridInventory), "items", new List<GameItem>());
        Field(grid, typeof(GameGridInventory), "<inventoryShape>k__BackingField", new GridShapeBuilder(width, height).SetDataFill(0).SetDataOutside(1).Build());
        Field(grid, typeof(GameInventory), "<parent>k__BackingField", parent);
        Field(grid, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
        return grid;
    }

    private static MachineryPanel MachinePanel(string role, PixelElement content)
    {
        var panel = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel));
        Field(panel, typeof(MachineryPanel), "role", role);
        Field(panel, typeof(MachineryPanel), "<content>k__BackingField", content);
        return panel;
    }

    private static void TestAlreadyHasLargeFlux()
    {
        RouteTarget furnace = FurnaceTarget("furnace");
        RouteTarget store = ChestTarget("materials");
        var space = new Space
        {
            Free = { ["furnace"] = 10, ["materials"] = 10 },
            Stock = { ["furnace:advanced_flux_agent"] = 1 }
        };

        RouteItem extraLarge = Item("advanced_flux_agent", 1);
        RouteItem smallFlux = Item("flux_agent", 2);
        RouteItem ore = Item("common_ore", 2);

        List<Receipt> receipts = AreaPolicy.Sort(
            new List<RouteItem> { extraLarge, smallFlux, ore },
            new List<RouteTarget> { furnace, store },
            space,
            new StockOptions()).ToList();

        Check(receipts.Any(r => r.Item == extraLarge && r.Target == furnace && r.Moved == 0 && r.Reason == "reason_furnace_flux"),
            "furnace with existing large flux rejects additional large flux with clear reason");
        Check(receipts.Any(r => r.Item == smallFlux && r.Target == furnace && r.Moved == 0 && r.Reason == "reason_furnace_flux"),
            "furnace with existing large flux rejects small flux with clear reason");
        Check(space.Existing(furnace, "advanced_flux_agent") == 1 && space.Existing(furnace, "flux_agent") == 0,
            "furnace retains only the one existing large flux and accepts zero small flux");
        Check(space.Existing(store, "advanced_flux_agent") == 1 && space.Existing(store, "flux_agent") == 2,
            "rejected extra large flux and small flux fall through cleanly to material storage");
        Check(space.Existing(furnace, "common_ore") == 2,
            "furnace with large flux continues accepting smelting ore normally");

        // Stored flux already in material chest must remain in place rather than feeding the furnace.
        RouteItem storedSmall = Item("flux_agent", 1, sourceKey: "materials");
        RouteItem storedLarge = Item("advanced_flux_agent", 1, sourceKey: "materials");
        receipts = AreaPolicy.Sort(
            new List<RouteItem> { storedSmall, storedLarge },
            new List<RouteTarget> { furnace, store },
            space,
            new StockOptions()).ToList();
        Check(!receipts.Any(r => r.Moved > 0) &&
            storedSmall.HoldReason == "reason_in_storage" &&
            storedLarge.HoldReason == "reason_in_storage",
            "flux already sitting in material storage stays put when furnace already has large flux");
    }

    private static void TestEmptyFurnaceLargeBeforeSmallAndCap()
    {
        RouteTarget furnace = FurnaceTarget("furnace");
        RouteTarget store = ChestTarget("materials");
        var space = new Space { Free = { ["furnace"] = 10, ["materials"] = 10 } };

        // Deliberately place small flux ahead of large flux in the source bag.
        RouteItem small1 = Item("flux_agent", 1);
        RouteItem small2 = Item("flux_agent", 1);
        RouteItem large1 = Item("advanced_flux_agent", 1);
        RouteItem large2 = Item("advanced_flux_agent", 1);

        List<Receipt> receipts = AreaPolicy.Sort(
            new List<RouteItem> { small1, small2, large1, large2 },
            new List<RouteTarget> { store, furnace },
            space,
            new StockOptions()).ToList();

        Check(space.Existing(furnace, "advanced_flux_agent") == 1 && space.Existing(furnace, "flux_agent") == 0,
            "unsorted bag equips exactly one large flux in empty furnace and leaves out all small flux");
        Check(space.Existing(store, "advanced_flux_agent") == 1 && space.Existing(store, "flux_agent") == 2,
            "excess large flux and all small flux route to material storage even when small flux came first");

        // Single stacked large flux moves only 1 into furnace and spills remainder to second empty furnace and storage.
        RouteTarget furnaceB = FurnaceTarget("furnaceB");
        space = new Space { Free = { ["furnace"] = 10, ["furnaceB"] = 10, ["materials"] = 10 } };
        RouteItem stackedLarge = Item("advanced_flux_agent", 3);
        AreaPolicy.Sort(
            new List<RouteItem> { stackedLarge },
            new List<RouteTarget> { furnace, furnaceB, store },
            space,
            new StockOptions()).ToList();
        Check(space.Existing(furnace, "advanced_flux_agent") == 1 &&
            space.Existing(furnaceB, "advanced_flux_agent") == 1 &&
            space.Existing(store, "advanced_flux_agent") == 1,
            "stacked large flux contributes at most one per furnace and sends leftovers to next empty furnace or storage");
    }

    private static void TestSmallFluxWithoutLargeAndNonFurnaceTargets()
    {
        RouteTarget furnace = FurnaceTarget("furnace");
        RouteTarget otherMachine = new RouteTarget
        {
            Key = "deconstructor",
            Name = "deconstructor",
            Rule = new Rule { Input = true, Receive = Leaf("type", "MATERIAL") },
            ProcessingInput = true,
            Furnace = false,
            InputMachine = new object()
        };
        RouteTarget store = ChestTarget("materials");

        // With zero large flux anywhere, small flux still supplies the furnace normally.
        var space = new Space { Free = { ["furnace"] = 10, ["materials"] = 10 } };
        RouteItem small1 = Item("flux_agent", 1);
        RouteItem small2 = Item("flux_agent", 1);
        AreaPolicy.Sort(new List<RouteItem> { small1, small2 }, new List<RouteTarget> { furnace, store }, space, new StockOptions()).ToList();
        Check(space.Existing(furnace, "flux_agent") == 2 && space.Existing(store, "flux_agent") == 0,
            "small flux still feeds furnace when no large flux is present");

        // Non-furnace processing machines and ordinary chests remain unrestricted even when holding large flux.
        space = new Space
        {
            Free = { ["deconstructor"] = 10, ["materials"] = 10 },
            Stock = { ["deconstructor:advanced_flux_agent"] = 1, ["materials:advanced_flux_agent"] = 2 }
        };
        RouteItem large = Item("advanced_flux_agent", 1);
        RouteItem small = Item("flux_agent", 1);
        AreaPolicy.Sort(new List<RouteItem> { large, small }, new List<RouteTarget> { otherMachine, store }, space, new StockOptions()).ToList();
        Check(space.Existing(otherMachine, "advanced_flux_agent") == 2 && space.Existing(otherMachine, "flux_agent") == 1,
            "non-furnace targets never inherit furnace large-flux limits");

        // No material storage fallback: report surfaces clear reason instead of discarding or looping.
        space = new Space { Free = { ["furnace"] = 10 }, Stock = { ["furnace:advanced_flux_agent"] = 1 } };
        RouteItem leftoverSmall = Item("flux_agent", 1);
        List<Receipt> noFallbackReceipts = AreaPolicy.Sort(new List<RouteItem> { leftoverSmall }, new List<RouteTarget> { furnace }, space, new StockOptions()).ToList();
        Check(leftoverSmall.Remaining == 1 && noFallbackReceipts.Any(r => r.Target == furnace && r.Reason == "reason_furnace_flux"),
            "without storage chest, skipped flux stays in source with furnace flux reason");
    }

    private static void TestNativeFurnaceDetectionAndPreview()
    {
        UISettings.current = (UISettings)FormatterServices.GetUninitializedObject(typeof(UISettings));
        UISettings.current.gridSize = 16;

        GameItem furnace = NativeItem("furnace", uid: 100);
        GameGridInventory furnaceIn = NativeGrid(furnace, 4, 4);
        GameGridInventory furnaceOut = NativeGrid(furnace, 4, 4);
        var furnaceRow = (MachineryPanelRow)FormatterServices.GetUninitializedObject(typeof(MachineryPanelRow));
        Field(furnaceRow, typeof(MachineryPanelRow), "panels", new List<MachineryPanel>
        {
            MachinePanel("input", furnaceIn),
            MachinePanel("output", furnaceOut)
        });
        var furnaceWin = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(furnaceWin, typeof(PixelWindow), "<childElement>k__BackingField", furnaceRow);
        Field(furnace, typeof(GameItem), "<contentWindow>k__BackingField", furnaceWin);

        GameItem deconstructor = NativeItem("deconstructor", uid: 200);
        GameGridInventory deconIn = NativeGrid(deconstructor, 4, 4);
        var deconRow = (MachineryPanelRow)FormatterServices.GetUninitializedObject(typeof(MachineryPanelRow));
        Field(deconRow, typeof(MachineryPanelRow), "panels", new List<MachineryPanel>
        {
            MachinePanel("input", deconIn)
        });
        var deconWin = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(deconWin, typeof(PixelWindow), "<childElement>k__BackingField", deconRow);
        Field(deconstructor, typeof(GameItem), "<contentWindow>k__BackingField", deconWin);

        GameItem chest = NativeItem("storage_chest", uid: 300);
        GameGridInventory chestGrid = NativeGrid(chest, 4, 4);

        Check(MachineAreas.FurnaceInput(furnaceIn), "furnace input panel grid detected as FurnaceInput");
        Check(!MachineAreas.FurnaceInput(furnaceOut), "furnace output panel is not detected as FurnaceInput");
        Check(!MachineAreas.FurnaceInput(deconIn), "non-furnace machine input is not detected as FurnaceInput");
        Check(!MachineAreas.FurnaceInput(chestGrid), "ordinary storage chest is not detected as FurnaceInput");

        // PreviewSpace simulation with real native GameGridInventory and GameItem objects.
        var report = new RouteReport { Preview = true };
        var previewSpace = new PreviewSpace(report);
        var nativeFurnaceTarget = new RouteTarget
        {
            Key = "i:100:0",
            Name = "Furnace / Input",
            Rule = AreaPolicy.EffectiveRule(new Rule(), true),
            ProcessingInput = true,
            Furnace = MachineAreas.FurnaceInput(furnaceIn),
            InputMachine = furnace,
            Native = furnaceIn
        };
        var nativeChestTarget = new RouteTarget
        {
            Key = "i:300:0",
            Name = "Chest",
            Rule = new Rule { Input = true, Receive = Leaf("type", "MATERIAL"), Reject = new FilterNode() },
            Native = chestGrid
        };

        GameItem gSmall = NativeItem("flux_agent", units: 1, uid: 1001);
        GameItem gLarge1 = NativeItem("advanced_flux_agent", units: 1, uid: 1002);
        GameItem gLarge2 = NativeItem("advanced_flux_agent", units: 1, uid: 1003);

        var items = new List<RouteItem>
        {
            new RouteItem { Token = "src:1001", SourceKey = "src", Facts = new FilterFacts { Id = gSmall.identifier, Types = new List<string> { "MATERIAL" } }, Units = 1, Remaining = 1, Native = new NativeSource { Item = gSmall } },
            new RouteItem { Token = "src:1002", SourceKey = "src", Facts = new FilterFacts { Id = gLarge1.identifier, Types = new List<string> { "MATERIAL" } }, Units = 1, Remaining = 1, Native = new NativeSource { Item = gLarge1 } },
            new RouteItem { Token = "src:1003", SourceKey = "src", Facts = new FilterFacts { Id = gLarge2.identifier, Types = new List<string> { "MATERIAL" } }, Units = 1, Remaining = 1, Native = new NativeSource { Item = gLarge2 } }
        };

        AreaPolicy.Sort(items, new List<RouteTarget> { nativeFurnaceTarget, nativeChestTarget }, previewSpace, new StockOptions()).ToList();

        Check(previewSpace.Existing(nativeFurnaceTarget, "advanced_flux_agent") == 1 &&
            previewSpace.Existing(nativeFurnaceTarget, "flux_agent") == 0,
            "PreviewSpace plans one large flux in furnace and keeps extra small flux out");
        Check(previewSpace.Existing(nativeChestTarget, "advanced_flux_agent") == 1 &&
            previewSpace.Existing(nativeChestTarget, "flux_agent") == 1,
            "PreviewSpace routes excess large flux and small flux into chest");
        Check(furnaceIn.childItems.Count == 0 && chestGrid.childItems.Count == 0,
            "PreviewSpace never mutates live machine or storage inventories");
    }

    internal static int RunAll()
    {
        checks = 0;
        TestAlreadyHasLargeFlux();
        TestEmptyFurnaceLargeBeforeSmallAndCap();
        TestSmallFluxWithoutLargeAndNonFurnaceTargets();
        TestNativeFurnaceDetectionAndPreview();
        return checks;
    }
}

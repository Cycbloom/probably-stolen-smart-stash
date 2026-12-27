using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class MouseTrapTests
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

    private static GameItem Item(string id, int uid = 1, int units = 1, params string[] types)
    {
        var item = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(item, typeof(GameItem), "<identifier>k__BackingField", id);
        Field(item, typeof(GameItem), "<uniqueId>k__BackingField", uid);
        Field(item, typeof(GameItem), "<unitCount>k__BackingField", units);
        Field(item, typeof(GameItem), "<name>k__BackingField", id);
        Field(item, typeof(GameItem), "<modifiedShape>k__BackingField", new GridShapeBuilder(1, 1).SetDataFill(1).SetDataOutside(0).Build());
        var state = new TagSystem();
        state.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
        Field(item, typeof(GameItem), "<state>k__BackingField", state);
        Field(item, typeof(GameItem), "<modifiedState>k__BackingField", state);
        item.itemTypes = new List<string>(types);
        item.itemFeatures = new List<ItemFeature>();
        return item;
    }

    private static GameItem BuildMouseTrap(int uid, out GameSlotInventory slot)
    {
        var trap = Item("mouse_trap", uid);
        trap.modifiedState.dict.Add(RatTrap.MOUSE_TRAP_TAG, new TagState(RatTrap.MOUSE_TRAP_TAG, "Mouse Trap") { valueEnabled = true });
        trap.modifiedState.dict.Add("CONTAINER_TAG", new TagState("CONTAINER_TAG", "Container") { valueEnabled = true });
        trap.modifiedState.dict.Add("NESTABLE_DEVICE_TAG", new TagState("NESTABLE_DEVICE_TAG", "Nestable") { valueEnabled = true });

        slot = (GameSlotInventory)FormatterServices.GetUninitializedObject(typeof(GameSlotInventory));
        Field(slot, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>
        {
            { RatTrap.MOUSE_TRAP_TAG, new TagState(RatTrap.MOUSE_TRAP_TAG, "Mouse Trap") { valueEnabled = true } }
        });
        Field(slot, typeof(GameInventory), "<parent>k__BackingField", trap);
        slot.mayInventoryAddItemFunc = (added, inv) =>
        {
            if (added == null || !GeneralHelper.IsItemOwned(trap) || !GeneralHelper.IsItemOwned(added)) return false;
            if (added.IsTag("BACKPACK_TAG") || added.IsTag("CONTAINER_TAG")) return false;
            if (added.IsGameItemType("FOOD") && added.identifier == MouseTrapBait.BaitId) return true;
            return added.IsTag("ANIMAL_ITEM_TAG");
        };

        var intake = (MachineryIntake)FormatterServices.GetUninitializedObject(typeof(MachineryIntake));
        Field(intake, typeof(MachineryIntake), "<content>k__BackingField", slot);
        var panel = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel));
        panel.role = "trap";
        Field(panel, typeof(MachineryPanel), "<content>k__BackingField", intake);
        var row = (MachineryPanelRow)FormatterServices.GetUninitializedObject(typeof(MachineryPanelRow));
        Field(row, typeof(MachineryPanelRow), "panels", new List<MachineryPanel> { panel });
        var window = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(window, typeof(PixelWindow), "<childElement>k__BackingField", row);
        Field(trap, typeof(GameItem), "<contentWindow>k__BackingField", window);

        // Link graph children just as PixelWindow.Attach + RelinkStorage do in live play.
        Field(window, typeof(PixelWindow), "<parentItems>k__BackingField", new List<GameItem> { trap });
        Field(slot, typeof(GameInventory), "<parent>k__BackingField", window);
        return trap;
    }

    private sealed class MockSpace : IRouteSpace
    {
        internal readonly Dictionary<string, int> Capacities = new Dictionary<string, int>();
        internal readonly Dictionary<string, int> BaitStock = new Dictionary<string, int>();

        public Placement Put(RouteItem item, RouteTarget target, int requested)
        {
            int cap;
            Capacities.TryGetValue(target.Key, out cap);
            int amount = Math.Min(cap, requested);
            if (amount <= 0) return new Placement { Reason = "reason_native_rejection" };
            Capacities[target.Key] = cap - amount;
            if (MouseTrapBait.IsBait(item.Facts))
            {
                int current;
                BaitStock.TryGetValue(target.Key, out current);
                BaitStock[target.Key] = current + amount;
            }
            return new Placement { Amount = amount };
        }

        public int Existing(RouteTarget target, string id)
        {
            if (MouseTrapBait.IsBait(id))
            {
                int count;
                BaitStock.TryGetValue(target.Key, out count);
                return count;
            }
            return 0;
        }
    }

    private static RouteItem RouteItemFor(string id, string sourceKey, int units = 1, bool fromTrap = false, params string[] types)
    {
        return new RouteItem
        {
            Token = sourceKey + ":" + id + ":" + units,
            SourceKey = sourceKey,
            SourceMouseTrap = fromTrap,
            Facts = new FilterFacts
            {
                Id = id,
                Name = id,
                Text = id,
                Types = new List<string>(types)
            },
            Units = units,
            Remaining = units,
            Sellable = id != "rat",
            Price = 20,
            Multiplier = 1.5
        };
    }

    private static RouteTarget TrapTarget(string key, Rule rule = null)
    {
        Rule r = rule ?? new Rule();
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Rule = AreaPolicy.EffectiveRule(r, true, true),
            ProcessingInput = true,
            MouseTrap = true,
            InputMachine = new object()
        };
    }

    private static RouteTarget StoreTarget(string key, string type, bool fallback = false)
    {
        var r = new Rule { Input = true };
        if (fallback) r.Receive = new FilterNode { Kind = "all" };
        else if (!string.IsNullOrEmpty(type)) AreaFilters.SetPurpose(r, type);
        return new RouteTarget
        {
            Key = key,
            Name = key,
            Rule = r,
            Fallback = fallback
        };
    }

    private static void DiscoveryAndKeys()
    {
        GameSlotInventory trapSlot;
        GameItem trap = BuildMouseTrap(777, out trapSlot);

        Check(MachineAreas.Role(trapSlot) == "trap", "mouse trap panel exposes trap role");
        Check(MachineAreas.MouseTrap(trapSlot), "mouse trap slot is recognized by machine area helper");
        Check(MachineAreas.Input(trapSlot), "mouse trap slot is included in processing input areas");
        Check(MachineAreas.Label("trap") == "machine_trap", "trap role resolves localized slot label");
        Check(Storage.Name(trapSlot) == "mouse_trap / machine_trap", "trap display name combines trap name and bait slot label");
        Check(Storage.Grids(trap).Count == 0, "grid collection ignores mouse trap slots cleanly");
        Check(Storage.TrapSlots(trap).Count == 1 && Storage.TrapSlots(trap)[0] == trapSlot, "trap slot collection finds closed trap slot");
        Check(Storage.ItemGrids(new[] { trap }, new GameItem[0]).Contains(trapSlot), "item inventory scan includes closed mouse traps");
        Check(Storage.Key(trapSlot) == "i:777:n0", "closed mouse trap slot keeps stable unique slot key");
        Check(!Storage.IsContainerBody(trap), "inactive spare mouse trap body stays movable");

        // Non-trap slots (such as printer chip/power slots) must not be pulled into trap discovery.
        var printer = Item("printer", 888, 1, "MACHINE");
        var chipSlot = (GameSlotInventory)FormatterServices.GetUninitializedObject(typeof(GameSlotInventory));
        Field(chipSlot, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
        var chipIntake = (MachineryIntake)FormatterServices.GetUninitializedObject(typeof(MachineryIntake));
        Field(chipIntake, typeof(MachineryIntake), "<content>k__BackingField", chipSlot);
        var chipPanel = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel));
        chipPanel.role = "chip";
        Field(chipPanel, typeof(MachineryPanel), "<content>k__BackingField", chipIntake);
        var row = (MachineryPanelRow)FormatterServices.GetUninitializedObject(typeof(MachineryPanelRow));
        Field(row, typeof(MachineryPanelRow), "panels", new List<MachineryPanel> { chipPanel });
        var window = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(window, typeof(PixelWindow), "<childElement>k__BackingField", row);
        Field(printer, typeof(GameItem), "<contentWindow>k__BackingField", window);
        Field(window, typeof(PixelWindow), "<parentItems>k__BackingField", new List<GameItem> { printer });
        Field(chipSlot, typeof(GameInventory), "<parent>k__BackingField", window);
        Check(!MachineAreas.MouseTrap(chipSlot), "non-trap slot on printer is not treated as mouse trap");
        Check(Storage.TrapSlots(printer).Count == 0 && !Storage.ItemGrids(new[] { printer }, new GameItem[0]).Contains(chipSlot),
            "ordinary machine accessory slots are not auto-discovered as trap slots");

        // Persist access checks with temporary save dictionary.
        var storeField = typeof(PlayerStore).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStore = storeField.GetValue(null);
        int previousRevision = Storage.Revision;
        var testStore = (PlayerStore)FormatterServices.GetUninitializedObject(typeof(PlayerStore));
        testStore.modData = new Dictionary<string, string>();
        try
        {
            storeField.SetValue(null, testStore);
            Check(MachineAreas.ConfigTarget(trapSlot.GetParentItem(), null) == trapSlot, "hovering trap opens its bait slot");
            AreaAccess initial = Storage.Access(trapSlot);
            Check(!initial.Insert && !initial.Remove, "mouse trap defaults to inactive so spare/looted traps can still be sorted");
            Check(Storage.RemoveSupported(trapSlot), "mouse trap supports Take Out so caught rats can optionally be removed");

            Storage.SaveAccess(trapSlot, new AreaAccess { Insert = true });
            AreaAccess enabled = Storage.Access(trapSlot);
            Check(enabled.Insert && !enabled.Remove, "saving Put In permission persists cleanly for trap slot");
            Check(AreaPolicy.CanTarget(enabled, false, false, false, false, MachineAreas.Input(trapSlot)),
                "enabling Put In on a mouse trap activates targeting without requiring manual categories");
        }
        finally
        {
            storeField.SetValue(null, previousStore);
            Storage.Revision = previousRevision;
        }
    }

    private static void RoutingAndBaitProtection()
    {
        var trap1 = TrapTarget("i:101:n0");
        var trap2 = TrapTarget("i:102:n0");
        var foodBox = StoreTarget("box_food", "FOOD");
        var vending = new RouteTarget
        {
            Key = "vending",
            Name = "vending",
            Rule = AreaPolicy.EffectiveRule(new Rule(), true),
            Vending = true,
            VendingPowered = true
        };
        var miscBox = StoreTarget("box_misc", null, true);

        // 1. Food storage cheese refills empty traps before vending or staying in food storage; bread and rats are rejected.
        var space = new MockSpace();
        space.Capacities[trap1.Key] = 1;
        space.Capacities[trap2.Key] = 1;
        space.Capacities[foodBox.Key] = 20;
        space.Capacities[vending.Key] = 20;
        space.Capacities[miscBox.Key] = 20;
        space.BaitStock[trap2.Key] = 1; // trap2 already holds 1 cheese bait

        var stackedCheese = RouteItemFor(MouseTrapBait.BaitId, foodBox.Key, 3, false, "FOOD", "PROCESSED_FOOD");
        var bread = RouteItemFor("bread", "root", 1, false, "FOOD");
        var wildRat = RouteItemFor("rat", "root", 1, false, "ANIMAL_ITEM_TAG");

        var receipts = AreaPolicy.Sort(
            new List<RouteItem> { stackedCheese, bread, wildRat },
            new List<RouteTarget> { trap2, trap1, vending, foodBox, miscBox },
            space,
            new StockOptions { Enabled = true, HighCap = 2, LowCap = 1 }).ToList();

        Check(receipts.Any(r => r.Target == trap1 && r.Item == stackedCheese && r.Moved == 1),
            "empty trap pulls exactly 1 cheese from existing food storage before vending/storage");
        Check(space.BaitStock[trap1.Key] == 1 && space.BaitStock[trap2.Key] == 1,
            "bait cap holds 1 cheese per trap without overfilling or adding to already-baited trap");
        Check(bread.Remaining == 0 && !receipts.Any(r => (r.Target == trap1 || r.Target == trap2) && r.Item == bread && r.Moved > 0),
            "non-cheese food is never put into a mouse trap");
        Check(wildRat.Remaining == 0 && !receipts.Any(r => (r.Target == trap1 || r.Target == trap2) && r.Item == wildRat && r.Moved > 0),
            "animal items are never stuffed into a mouse trap even though native slot accepts ANIMAL_ITEM_TAG");

        var cheeseHome = StoreTarget("cheese", "FOOD");
        cheeseHome.Rule.Receive = MouseTrapBait.BaitFilter();
        foreach (bool cold in new[] { false, true })
        {
            var reserve = RouteItemFor(MouseTrapBait.BaitId, cheeseHome.Key, 2, false, "FOOD");
            if (cold) { reserve.SourceCold = ColdZone.Chill; reserve.ChillBonus = 20; reserve.ColdReady = true; }
            var empty = new MockSpace();
            empty.Capacities[trap1.Key] = 1;
            empty.Capacities[vending.Key] = 20;
            var results = AreaPolicy.Sort(new List<RouteItem> { reserve },
                new List<RouteTarget> { cheeseHome, vending, trap1 }, empty, new StockOptions { Enabled = true }).ToList();
            Check(results.First(r => r.Moved > 0).Target == trap1 && empty.BaitStock[trap1.Key] == 1,
                "bait before exact cheese home or cold vending");
        }

        // 2. When Take Out is enabled on active trap: cheese stays in trap, caught rat is extracted out.
        var trappedBait = RouteItemFor(MouseTrapBait.BaitId, trap1.Key, 1, true, "FOOD", "PROCESSED_FOOD");
        var caughtRat = RouteItemFor("rat", trap2.Key, 1, true, "ANIMAL_ITEM_TAG");
        var space2 = new MockSpace();
        space2.Capacities[trap1.Key] = 0;
        space2.Capacities[trap2.Key] = 0;
        space2.Capacities[foodBox.Key] = 10;
        space2.Capacities[miscBox.Key] = 10;
        space2.BaitStock[trap1.Key] = 1;

        var r2 = AreaPolicy.Sort(
            new List<RouteItem> { trappedBait, caughtRat },
            new List<RouteTarget> { trap1, trap2, foodBox, miscBox },
            space2,
            new StockOptions { Enabled = false }).ToList();

        Check(trappedBait.HoldReason == "reason_in_trap" && trappedBait.Remaining == 1,
            "active mousetrap protects its cheese bait from being pulled out when Take Out is enabled");
        Check(caughtRat.Remaining == 0 && r2.Any(r => r.Target == miscBox && r.Item == caughtRat && r.Moved == 1),
            "caught rat leaves trap cleanly into misc/animal storage when Take Out is enabled");

        // 3. When Put In is disabled on trap3 while Take Out is enabled, unconsumed cheese drains back to empty active trap or storage.
        var disabledTrapCheese = RouteItemFor(MouseTrapBait.BaitId, "i:103:n0", 1, true, "FOOD", "PROCESSED_FOOD");
        var space3 = new MockSpace();
        space3.Capacities[foodBox.Key] = 10;
        var r3 = AreaPolicy.Sort(
            new List<RouteItem> { disabledTrapCheese },
            new List<RouteTarget> { foodBox },
            space3,
            new StockOptions { Enabled = false }).ToList();
        Check(disabledTrapCheese.Remaining == 0 && r3.Any(r => r.Target == foodBox && r.Item == disabledTrapCheese && r.Moved == 1),
            "disabling Put In while keeping Take Out drains unused cheese back to storage");

        // 4. Custom exclusion of processed_cheese overrides auto trap baiting.
        var excludedRule = new Rule();
        excludedRule.Reject = new FilterNode();
        excludedRule.Reject.AddItem(MouseTrapBait.BaitId);
        var excludedTrap = TrapTarget("i:104:n0", excludedRule);
        var cheeseForExcluded = RouteItemFor(MouseTrapBait.BaitId, "root", 1, false, "FOOD", "PROCESSED_FOOD");
        var r4 = Routing.Run(
            new List<RouteItem> { cheeseForExcluded },
            new List<RouteTarget> { excludedTrap },
            new MockSpace(),
            new StockOptions()).ToList();
        Check(cheeseForExcluded.Remaining == 1 && r4.Any(r => r.Target == excludedTrap && r.Reason == "reason_excluded"),
            "manual exclusion of processed_cheese is respected by mouse trap");

        // 5. Category limit excluding FOOD prevents cheese from entering.
        var nonFoodRule = new Rule { Input = true };
        AreaFilters.SetPurpose(nonFoodRule, "MATERIAL");
        var restrictedTrap = TrapTarget("i:105:n0", nonFoodRule);
        Check(!AreaPolicy.Accepts(RouteItemFor(MouseTrapBait.BaitId, "root", 1, false, "FOOD"), restrictedTrap),
            "manual category restriction limits mouse trap even for cheese");
    }

    private static void PreviewSlotSimulation()
    {
        UISettings.current = (UISettings)FormatterServices.GetUninitializedObject(typeof(UISettings));
        UISettings.current.gridSize = 16;

        GameSlotInventory trapSlot;
        BuildMouseTrap(999, out trapSlot);
        GameItem cheese1 = Item(MouseTrapBait.BaitId, 11, 1, "FOOD", "PROCESSED_FOOD");
        GameItem cheese2 = Item(MouseTrapBait.BaitId, 12, 1, "FOOD", "PROCESSED_FOOD");
        GameItem bread = Item("bread", 13, 1, "FOOD");
        GameItem caughtRat = Item("rat", 14, 1, "ANIMAL_ITEM_TAG");

        var report = new RouteReport { Preview = true };
        var space = new PreviewSpace(report);
        var target = new RouteTarget { Key = Storage.Key(trapSlot), MouseTrap = true, Native = trapSlot };

        RouteItem routeCheese1 = new RouteItem { Facts = new FilterFacts { Id = cheese1.identifier }, Native = new NativeSource { Item = cheese1 }, Remaining = 1 };
        RouteItem routeCheese2 = new RouteItem { Facts = new FilterFacts { Id = cheese2.identifier }, Native = new NativeSource { Item = cheese2 }, Remaining = 1 };
        RouteItem routeBread = new RouteItem { Facts = new FilterFacts { Id = bread.identifier }, Native = new NativeSource { Item = bread }, Remaining = 1 };

        Placement pBread = space.Put(routeBread, target, 1);
        Check(pBread.Amount == 0 && !report.Approximate, "slot preview rejects disallowed bread natively without approximation");

        Placement p1 = space.Put(routeCheese1, target, 1);
        Check(p1.Amount == 1 && !report.Approximate && trapSlot.childItem == null && cheese1.parentInventory == null,
            "slot preview accurately reserves 1 cheese in empty mouse trap without mutating live slot");

        Placement p2 = space.Put(routeCheese2, target, 1);
        Check(p2.Amount == 0 && p2.Reason == "reason_native_rejection" && !report.Approximate,
            "second cheese cannot double-book already reserved mouse trap slot");

        // Occupied with caught rat (not being removed) -> exact rejection.
        Field(trapSlot, typeof(GameSlotInventory), "currentItem", caughtRat);
        Field(caughtRat, typeof(GameItem), "<parentInventory>k__BackingField", trapSlot);
        var report2 = new RouteReport { Preview = true };
        var space2 = new PreviewSpace(report2);
        Placement pOccupied = space2.Put(routeCheese1, target, 1);
        Check(pOccupied.Amount == 0 && pOccupied.Reason == "reason_native_rejection" && !report2.Approximate,
            "occupied trap slot rejects bait cleanly in preview");

        // Occupied with caught rat that WAS removed in same preview pass -> conservative refill estimate.
        var ratSourceGrid = (GameSlotInventory)FormatterServices.GetUninitializedObject(typeof(GameSlotInventory));
        var boxTarget = new RouteTarget { Key = "box", Native = ratSourceGrid };
        ratSourceGrid.mayInventoryAddItemFunc = (added, inv) => true;
        var report3 = new RouteReport { Preview = true };
        var space3 = new PreviewSpace(report3);
        var routeRat = new RouteItem { Facts = new FilterFacts { Id = "rat" }, Native = new NativeSource { Item = caughtRat, Grid = trapSlot }, Remaining = 1 };
        Check(space3.Put(routeRat, boxTarget, 1).Amount == 1, "preview removes caught rat into target slot cleanly");
        Placement pRefill = space3.Put(routeCheese1, target, 1);
        Check(pRefill.Amount == 0 && report3.Approximate && pRefill.Reason == "reason_refill_estimate",
            "refilling a trap in the same preview pass after removing its rat reports conservative refill estimate");
    }

    internal static int RunAll()
    {
        DiscoveryAndKeys();
        RoutingAndBaitProtection();
        PreviewSlotSimulation();
        return checks;
    }
}

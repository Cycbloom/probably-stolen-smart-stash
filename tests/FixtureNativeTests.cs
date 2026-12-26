using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class FixtureNativeTests
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static void Field(object instance, Type owner, string name, object value)
    { owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(instance, value); }
    private static GameItem Item(string id, int uid)
    {
        var item = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Field(item, typeof(GameItem), "<identifier>k__BackingField", id); Field(item, typeof(GameItem), "<uniqueId>k__BackingField", uid);
        var state = new TagSystem(); state.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
        Field(item, typeof(GameItem), "<state>k__BackingField", state); Field(item, typeof(GameItem), "<modifiedState>k__BackingField", state);
        item.itemTypes = new List<string>(); item.itemFeatures = new List<ItemFeature>(); return item;
    }
    private static GameGridInventory Body(GameItem owner)
    {
        var grid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(grid, typeof(GameInventory), "<parent>k__BackingField", owner);
        var window = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(window, typeof(PixelWindow), "<childElement>k__BackingField", grid);
        Field(owner, typeof(GameItem), "<contentWindow>k__BackingField", window); return grid;
    }
    private static ModConfig HotkeyConfig(Dictionary<string, string> values)
    {
        var config = (ModConfig)Activator.CreateInstance(typeof(ModConfig), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { Core.Id }, null);
        Field(config, typeof(ModConfig), "rawValues", values);
        return config;
    }

    private static void HotkeyBindings()
    {
        const string prefix = Core.Id + ":";
        try
        {
            Settings.RegisterHotkeys(HotkeyConfig(new Dictionary<string, string>()));
            Check(GameOptionRegistry.Find(prefix + "stash_key")?.getKey() == UnityEngine.KeyCode.Tab &&
                GameOptionRegistry.Find(prefix + "config_key")?.getKey() == UnityEngine.KeyCode.BackQuote &&
                GameOptionRegistry.Find(prefix + "counter_key")?.getKey() == UnityEngine.KeyCode.R,
                "all three shortcuts register independently in the native bindings menu");

            ModHelper.RemoveGameOptions(Core.Id);
            var saved = new Dictionary<string, string> { ["keybind"] = "F6", ["configkey"] = "F7", ["counter_keybind"] = "F8" };
            var config = HotkeyConfig(saved);
            Settings.RegisterHotkeys(config);
            Check(GameOptionRegistry.Find(prefix + "stash_key")?.getKey() == UnityEngine.KeyCode.F6 &&
                GameOptionRegistry.Find(prefix + "config_key")?.getKey() == UnityEngine.KeyCode.F7 &&
                GameOptionRegistry.Find(prefix + "counter_key")?.getKey() == UnityEngine.KeyCode.F8,
                "registering the updated mod uses each previous config key instead of replacing stored bindings");
            Check(GameOptionRegistry.Find(prefix + "stash_key").setKey != null &&
                GameOptionRegistry.Find(prefix + "config_key").setKey != null &&
                GameOptionRegistry.Find(prefix + "counter_key").setKey != null,
                "each native binding has an independent save callback");
        }
        finally { ModHelper.RemoveGameOptions(Core.Id); }
    }

    internal static int RunAll()
    {
        HotkeyBindings();
        var bottle = Item(SharedStockExclusions.WineBottleId, 4200);
        bottle.modifiedState.dict.Add("WINE_CONTAINER_TAG", new TagState("WINE_CONTAINER_TAG", "Wine bottle") { valueEnabled = true });
        var wineState = new TagState("WINE_CONTAINER_STATE", "Wine state");
        bottle.modifiedState.dict.Add("WINE_CONTAINER_STATE", wineState);
        var bottleFacts = new FilterFacts { Id = bottle.identifier };
        var sharedExclusions = new HashSet<string>(SharedStockExclusions.ReadConfigured(null).Keys);
        var counterRule = new Rule();
        foreach (int state in new[] { 0, 1, 2 })
        {
            wineState.SetInt(state);
            bool finished = SharedStockExclusions.IsFinishedBottle(bottle);
            Check(finished == (state == 2) &&
                CounterStocking.AllowsStock(counterRule, bottleFacts, sharedExclusions, finished) == (state == 2),
                "shared wine bottle exclusions follow the native state for wine state " + state);
        }
        var savedExclusions = SharedStockExclusions.ReadConfigured(null);
        string finishedKey = SharedStockExclusions.ExclusionKey(bottle);
        Check(finishedKey != bottle.identifier && !savedExclusions.ContainsKey(finishedKey),
            "picking finished wine selects a distinct exclusion that starts off");
        savedExclusions[finishedKey] = "";
        var restoredExclusions = SharedStockExclusions.ReadConfigured(SharedStockExclusions.SerializeConfigured(savedExclusions));
        Check(restoredExclusions.ContainsKey(bottle.identifier) && restoredExclusions.ContainsKey(finishedKey) &&
            !CounterStocking.AllowsStock(counterRule, bottleFacts, new HashSet<string>(restoredExclusions.Keys), true),
            "a manually picked finished wine exclusion persists alongside the unfinished bottle exclusion");
        restoredExclusions.Remove(bottle.identifier);
        var finishedOnly = new HashSet<string>(restoredExclusions.Keys);
        for (int state = 0; state <= 1; state++)
        {
            wineState.SetInt(state);
            Check(SharedStockExclusions.ExclusionKey(bottle) == bottle.identifier &&
                CounterStocking.AllowsStock(counterRule, bottleFacts, finishedOnly, SharedStockExclusions.IsFinishedBottle(bottle)),
                "an exclusion for finished wine leaves the unfermented or fermenting bottle eligible");
        }
        wineState.SetInt(2);
        restoredExclusions.Remove(finishedKey);
        Check(CounterStocking.AllowsStock(counterRule, bottleFacts, new HashSet<string>(restoredExclusions.Keys), true),
            "removing the finished wine exclusion makes it eligible again");

        AreaFilters.SetPurpose(counterRule, "FOOD");
        Check(!CounterStocking.AllowsStock(counterRule, bottleFacts, sharedExclusions, SharedStockExclusions.IsFinishedBottle(bottle)),
            "a finished bottle still has to match the counter's saved allow list");

        var bag = Item("backpack_super_large", 3935); var inside = Body(bag);
        bag.modifiedState.dict.Add("BACKPACK_TAG", new TagState("BACKPACK_TAG", "Backpack") { valueEnabled = true });
        string before = Storage.Key(inside);
        var hook = Item("backpack_wall_hook", 4000);
        hook.modifiedState.dict.Add("BACKPACK_WALL_HOOK_TAG", new TagState("BACKPACK_WALL_HOOK_TAG", "Hook") { valueEnabled = true });
        hook.mayInventoryRemoveItemFunc = (item, inventory) => false;
        var slot = (GameSlotInventory)FormatterServices.GetUninitializedObject(typeof(GameSlotInventory)); slot.identifier = "backpackRackInv";
        Field(slot, typeof(GameInventory), "<parent>k__BackingField", hook); Field(slot, typeof(GameSlotInventory), "currentItem", bag);
        Field(bag, typeof(GameItem), "<parentInventory>k__BackingField", slot);
        Check(Storage.Key(inside) == before && before == "i:3935:0", "mounting a real bag in a fixture slot preserves its own area key instead of adopting hook identity");
        Check(Storage.Accessible(inside, false) && Storage.RemoveSupported(inside), "owned hung backpack contents remain eligible for removal even though hook body cannot be removed");
        // Native UncheckedAccept on a stealUI slot locks the old standalone window.
        // The storage remains exposed through the slot's public graph children.
        slot.stealUI = true; Field(slot, typeof(GameSlotInventory), "stolenUI", inside); bag.contentWindow.isLocked = true;
        Check(Storage.Accessible(inside, false) && Storage.Accessible(inside, true), "borrowed backpack UI lock does not block contents in either direction");
        Field(slot, typeof(GameSlotInventory), "stolenUI", null);
        Check(!Storage.Accessible(inside, false), "stealUI flag alone cannot bypass a window lock without the actual embedded content reference");
        Field(slot, typeof(GameSlotInventory), "stolenUI", inside);
        Field(slot, typeof(GameSlotInventory), "currentItem", hook);
        Check(!Storage.Accessible(inside, false), "stale slot content link cannot bypass a window lock after changing its mounted item");
        Field(slot, typeof(GameSlotInventory), "currentItem", bag);
        var backpackTag = bag.modifiedState.dict["BACKPACK_TAG"]; bag.modifiedState.dict.Remove("BACKPACK_TAG");
        Check(!Storage.Accessible(inside, false), "non-backpack locked window does not receive the embedding exception");
        bag.modifiedState.dict.Add("BACKPACK_TAG", backpackTag);
        slot.stealUI = false;
        Check(!Storage.Accessible(inside, false), "non-embedding slot never bypasses standalone window lock"); slot.stealUI = true;
        bag.modifiedState.dict.Add("LOCKED_CONTAINER_TAG", new TagState("LOCKED_CONTAINER_TAG", "Card lock") { valueEnabled = true });
        bag.modifiedState.dict.Add("LOCK_STATUS", new TagState("LOCK_STATUS", "Locked") { valueBool = true });
        Check(!Storage.Accessible(inside, false), "real card lock still denies access even when content is embedded");
        bag.modifiedState.dict.Remove("LOCKED_CONTAINER_TAG"); bag.modifiedState.dict.Remove("LOCK_STATUS");
        bag.modifiedState.dict.Add("LOCK_TYPE", new TagState("LOCK_TYPE", "Mechanical lock").SetString("LOCK_TYPE_MECHANICAL"));
        Check(!Storage.Accessible(inside, false), "secured container lock is not mistaken for a presentation-only backpack lock"); bag.modifiedState.dict.Remove("LOCK_TYPE");
        inside.overrideLockRemove = true;
        Check(!Storage.Accessible(inside, false), "embedded presentation does not override actual source inventory lock"); inside.overrideLockRemove = false;
        inside.overrideLockInsert = true;
        Check(!Storage.Accessible(inside, true), "embedded presentation does not override actual destination inventory lock"); inside.overrideLockInsert = false;
        var hookWindow = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow)); hookWindow.isLocked = true;
        Field(hook, typeof(GameItem), "<contentWindow>k__BackingField", hookWindow);
        Check(!Storage.Accessible(inside, false), "real outer container window lock remains enforced above embedded backpack");
        hookWindow.isLocked = false;
        hook.modifiedState.dict.Remove("IS_OWNED_TAG");
        Check(!Storage.Accessible(inside, false), "embedding never bypasses outer ownership");
        hook.modifiedState.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
        bag.contentWindow.isLocked = false; slot.stealUI = false; Field(slot, typeof(GameSlotInventory), "stolenUI", null);
        Check(Storage.ItemGrids(new GameItem[0], new[] { bag }).Contains(inside), "owned-item query discovers fixture backpack when absent from ordinary item enumeration");
        Check(Storage.ItemGrids(new[] { bag }, new[] { bag, bag }).Count(g => g == inside) == 1, "same backpack from both native item queries is gathered exactly once");
        inside.overrideLockRemove = true;
        Check(!Storage.Accessible(inside, false), "fixture compatibility never overrides actual bag removal lock"); inside.overrideLockRemove = false;
        var storeField = typeof(PlayerStore).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStore = storeField.GetValue(null); int previousRevision = Storage.Revision;
        var testStore = (PlayerStore)FormatterServices.GetUninitializedObject(typeof(PlayerStore)); testStore.modData = new Dictionary<string, string>();
        try
        {
            storeField.SetValue(null, testStore);
            Check(Settings.CounterCrimeLimit == 0, "new and existing saves default to excluding risky stock");
            Settings.CounterCrimeLimit = 125;
            Check(Settings.CounterCrimeLimit == 125 && ModHelper.GetModDataInt(Core.Id, "counter_crime_limit", -1) == 125,
                "crime limit is stored in the current save under the mod ID");
            Settings.CounterCrimeLimit = -1;
            Check(Settings.CounterCrimeLimit == 0, "negative crime limits are clamped to zero");
            Check(Settings.CounterRoundDownAuto && Settings.CounterRoundDownLimit == 10, "new saves use automatic round-down");
            ModHelper.SetModDataInt(Core.Id, Settings.LegacyCounterRoundDownKey, -1);
            Check(Settings.CounterRoundDownAuto && Settings.CounterRoundDownLimit == 10, "legacy automatic setting maps to the enabled switch");
            ModHelper.SetModDataInt(Core.Id, Settings.LegacyCounterRoundDownKey, 75);
            Check(!Settings.CounterRoundDownAuto && Settings.CounterRoundDownLimit == 75, "legacy custom cap maps to manual mode and retains the amount");
            ModHelper.SetModDataInt(Core.Id, Settings.LegacyCounterRoundDownKey, 0);
            Check(!Settings.CounterRoundDownAuto && Settings.CounterRoundDownLimit == 0, "legacy zero still disables round-down");
            Settings.CounterRoundDownLimit = 75;
            Settings.CounterRoundDownAuto = true;
            Check(Settings.CounterRoundDownAuto && Settings.CounterRoundDownLimit == 75 &&
                ModHelper.GetModDataInt(Core.Id, Settings.CounterRoundDownKey, -1) == 75,
                "automatic mode preserves independently saved manual credits");
            Settings.CounterRoundDownAuto = false;
            Check(!Settings.CounterRoundDownAuto && Settings.CounterRoundDownLimit == 75 && Settings.CounterCrimeLimit == 0,
                "turning automatic mode off restores the manual limit without affecting crime settings");
            Storage.SaveAccess(inside, new AreaAccess { Remove = true });
            Check(Storage.Access(inside).Remove && !Storage.Access(inside).Insert, "hung bag keeps independent remove-only choice");
            Field(bag, typeof(GameItem), "<parentInventory>k__BackingField", null);
            Check(Storage.Access(inside).Remove && Storage.Key(inside) == before, "taking bag down retains same saved removal setting");
            Storage.SaveAccess(inside, new AreaAccess());
            Field(bag, typeof(GameItem), "<parentInventory>k__BackingField", slot);
            Check(!Storage.Access(inside).Remove, "hanging bag again never re-enables explicitly disabled removal");

            var lottery = Item("lottery_ticket", 5001);
            lottery.itemTypes.Add("DOCUMENT");
            lottery.modifiedState.dict.Add("LOTTERY", new TagState("LOTTERY", "Lottery") { valueEnabled = true });
            lottery.modifiedState.dict.Add("CONTRABAND", new TagState("CONTRABAND", "Cleared") { valueEnabled = false });
            var extractedTags = CategoryGroups.ItemTags(lottery);
            Check(extractedTags.Contains("DOCUMENT") && extractedTags.Contains("LOTTERY") && !extractedTags.Contains("CONTRABAND"),
                "item tag extraction combines itemTypes and active state tags while ignoring disabled tags");

            var pawned = Item("bread", 5002);
            pawned.itemTypes.Add("FOOD");
            pawned.modifiedState.dict.Add("PAWN_TICKET_ID", new TagState("PAWN_TICKET_ID", "Pawned") { valueString = "ticket-1" });
            Check(CategoryGroups.ItemTags(pawned).Contains("PAWN_TICKET_ID"),
                "pawned tag is extracted even when stored as a string state entry");

            var sceneField = typeof(EmporiumEntry).GetField("<Instance>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
            var previousScene = sceneField.GetValue(null);
            var scene = (EmporiumEntry)FormatterServices.GetUninitializedObject(typeof(EmporiumEntry));
            // Stub a live managed scene identity; the fixture never enters Unity.
            Field(scene, typeof(UnityEngine.Object), "m_CachedPtr", new IntPtr(1));
            var counter = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
            Field(scene, typeof(EmporiumEntry), "<backInvinvElement>k__BackingField", counter);
            sceneField.SetValue(null, scene);
            try
            {
                Check(Storage.IsSalesCounter(counter) && !Storage.IsSalesCounter(inside) && Storage.Key(counter) == "r:backInv",
                    "only the exact native back-counter grid has counter permissions");
                Check(Storage.Access(counter).Insert && !Storage.Access(counter).Remove,
                    "counter stocking defaults on independently of sorting out");
                Storage.SaveAccess(counter, new AreaAccess { Remove = true });
                Check(Storage.Access(counter).Remove && !Storage.Access(counter).Insert && Storage.RemoveSupported(counter),
                    "saved counter permissions can pause stocking while allowing Tab to take goods");

                Storage.SaveAccess(counter, new AreaAccess { Insert = true, Remove = true });
                Storage.SaveAccess(inside, new AreaAccess { Remove = true });
                var put = new LiveSpace().Put(new RouteItem { Native = new NativeSource { Grid = inside } },
                    new RouteTarget { Native = counter }, 1);
                Check(put.Amount == 0 && put.Reason == "reason_permission",
                    "the live sorting transfer refuses to place goods into the sales counter");

                ModHelper.SetModData(Core.Id, "counter_stock_category_preferences", Codec.List(new[] { "4:category_documents" }));
                ModHelper.SetModData(Core.Id, "counter_stock_tag_preferences", "");
                ModHelper.SetModData(Core.Id, "counter_stock_item_preferences", Codec.List(new[] { "4:battery", "3:flashlight" }));
                var rule = Storage.Read(counter);
                var juice = new FilterFacts { Id = "juice", Types = new List<string> { "BREVAGE" } };
                var tool = new FilterFacts { Id = "flashlight", Types = new List<string> { "TOOL" } };
                var excluded = new FilterFacts { Id = "battery", Types = new List<string> { "ENERGY_CELL" } };
                Check(!CounterStocking.HasSelection(rule) && CounterStocking.AllowsStock(rule, juice) &&
                    CounterStocking.AllowsStock(rule, tool), "the first counter read leaves the allow list empty");
                Check(AreaFilters.Simple(rule.Negative) != null && rule.Negative.Children.Count == 1 &&
                    !CounterStocking.AllowsStock(rule, excluded),
                    "an empty allow list still honors explicitly migrated exclusions");
                Check(CounterStocking.AllowsStock(rule, new FilterFacts { Id = "other_cell", Types = new List<string> { "ENERGY_CELL" } }),
                    "the counter does not create a default category exclusion");

                rule.Input = false;
                rule.Reject.Children.Clear();
                Storage.Save(counter, rule);
                var cleared = Storage.Read(counter);
                Check(!CounterStocking.HasSelection(cleared) && CounterStocking.AllowsStock(cleared, tool) &&
                    cleared.Negative.Children.Count == 0, "a saved empty selection retains the demand-based rule and removed exclusions stay removed");
                AreaFilters.ToggleType(cleared, "TOOL");
                Storage.Save(counter, cleared);
                Check(CategoryGroups.Selected(Storage.Read(counter)).SetEquals(new[] { "TOOL" }),
                    "a custom counter selection keeps its exact tags on reload");
                ModHelper.SetModDataBool(Core.Id, "counter_area_exclusions_v1", false);
                ModHelper.SetModData(Core.Id, "counter_stock_tag_preferences", Codec.List(new[] { "4:ENERGY_CELL", "2:TOOL" }));
                Check(Storage.Read(counter).Negative.Children.Any(c => c.Kind == "type" && c.Value == "ENERGY_CELL") &&
                    !Storage.Read(counter).Negative.Children.Any(c => c.Kind == "type" && (c.Value == "TOOL" || c.Value == "DOCUMENT")),
                    "the latest explicit tag exclusions take precedence over old categories");
            }
            finally { sceneField.SetValue(null, previousScene); }
        }
        finally { storeField.SetValue(null, previousStore); Storage.Revision = previousRevision; }
        var report = new RouteReport();
        Check(Runner.AreaStatus(report, before).Contains("run_area_missing"), "area feedback distinguishes missing discovery from transfer refusal");
        report.ScannedKeys.Add(before);
        Check(Runner.AreaStatus(report, before).Contains("run_area_not_source"), "area feedback distinguishes action/source gate");
        report.SourceKeys.Add(before);
        var itemRoute = new RouteItem { SourceKey = before, Remaining = 2 }; report.Items.Add(itemRoute);
        var target = new RouteTarget(); report.Receipts.Add(new Receipt { Item = itemRoute, Target = target, Reason = "reason_native_rejection" });
        Check(Runner.AreaStatus(report, before).Contains("reason_native_rejection"), "native rejection is visible in area settings instead of a silent zero");
        itemRoute.HoldReason = "reason_pinned";
        Check(Runner.AreaStatus(report, before).Contains("reason_pinned"), "protection reason takes precedence in area feedback");
        return checks;
    }
}

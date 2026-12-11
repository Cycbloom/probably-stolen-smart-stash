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
    internal static int RunAll()
    {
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
            Storage.SaveAccess(inside, new AreaAccess { Remove = true });
            Check(Storage.Access(inside).Remove && !Storage.Access(inside).Insert, "hung bag keeps independent remove-only choice");
            Field(bag, typeof(GameItem), "<parentInventory>k__BackingField", null);
            Check(Storage.Access(inside).Remove && Storage.Key(inside) == before, "taking bag down retains same saved removal setting");
            Storage.SaveAccess(inside, new AreaAccess());
            Field(bag, typeof(GameItem), "<parentInventory>k__BackingField", slot);
            Check(!Storage.Access(inside).Remove, "hanging bag again never re-enables explicitly disabled removal");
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

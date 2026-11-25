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
        Check(Runner.AreaStatus(report, before).Contains("未从店内物品列表"), "area feedback distinguishes missing discovery from transfer refusal");
        report.ScannedKeys.Add(before);
        Check(Runner.AreaStatus(report, before).Contains("未作为拿出来源"), "area feedback distinguishes action/source gate");
        report.SourceKeys.Add(before);
        var itemRoute = new RouteItem { SourceKey = before, Remaining = 2 }; report.Items.Add(itemRoute);
        var target = new RouteTarget(); report.Receipts.Add(new Receipt { Item = itemRoute, Target = target, Reason = "空间不足、形状放不下或原生条件拒收" });
        Check(Runner.AreaStatus(report, before).Contains("原生条件拒收"), "native rejection is visible in area settings instead of a silent zero");
        itemRoute.HoldReason = "物品已固定";
        Check(Runner.AreaStatus(report, before).Contains("物品已固定"), "protection reason takes precedence in area feedback");
        return checks;
    }
}

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class SpecialNativeTests
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static void Set(object instance, string name, object value)
    { typeof(GameItem).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(instance, value); }
    private static void Field(object instance, Type owner, string name, object value)
    { owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(instance, value); }
    private static GameItem Item(string id, params string[] types)
    {
        var item = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Set(item, "<identifier>k__BackingField", id);
        var state = new TagSystem(); state.dict.Add("IS_OWNED_TAG", new TagState("IS_OWNED_TAG", "Owned") { valueEnabled = true });
        Set(item, "<state>k__BackingField", state); Set(item, "<modifiedState>k__BackingField", state);
        item.itemTypes = new List<string>(types); item.itemFeatures = new List<ItemFeature>();
        return item;
    }
    private static ItemFeature Feature(string id, int bonus)
    {
        var feature = (ItemFeature)FormatterServices.GetUninitializedObject(typeof(ItemFeature));
        feature.identifier = id; feature.useCondition = false; feature.SetPreExposedValueMod(bonus, true);
        return feature;
    }
    internal static int RunAll()
    {
        var drink = Item("juice", "BREVAGE");
        Check(Fridge.Bonus(drink, ColdZone.Chill) == 20 && Fridge.Bonus(drink, ColdZone.Freeze) == 20, "native cycle chills beverage in either zone without extra freezer bonus");
        Check(!Fridge.Ready(drink, ColdZone.Chill), "eligibility alone is not finished processing");
        drink.modifiedState.dict.Add("CHILLED_KEPT_COLD_TAG", new TagState("CHILLED_KEPT_COLD_TAG", "Cold marker") { valueEnabled = true });
        Check(!Fridge.Ready(drink, ColdZone.Chill), "maintenance marker without value feature does not count as finished");
        var coldFeature = Feature("chilled", 20); drink.itemFeatures.Add(coldFeature);
        Check(Fridge.Ready(drink, ColdZone.Chill) && Fridge.Ready(drink, ColdZone.Freeze) && Fridge.Ready(drink, ColdZone.None), "active chilled value feature is recognized in fridge or on counter");
        coldFeature.isDisabled = true;
        Check(!Fridge.Ready(drink, ColdZone.Chill), "disabled value feature is not ready");
        drink.itemFeatures.Clear(); drink.modifiedState.dict.Remove("CHILLED_KEPT_COLD_TAG");
        Check(!Fridge.Ready(drink, ColdZone.Chill), "expired or removed feature returns to pending state");
        var spirit = Item("nudka"); spirit.itemFeatures.Add(Feature("chilled", 20));
        Check(Fridge.Ready(spirit, ColdZone.Chill) && !Fridge.Ready(spirit, ColdZone.Freeze), "chilled spirit in freezer still waits for stronger ice-cold feature");
        spirit.itemFeatures.Clear(); spirit.itemFeatures.Add(Feature("iceCold", 25));
        Check(Fridge.Ready(spirit, ColdZone.Freeze), "ice-cold spirit is finished in freezer");
        var dessert = Item("beis_icecream"); dessert.itemFeatures.Add(Feature("frozen", 25));
        Check(Fridge.Ready(dessert, ColdZone.Freeze) && !Fridge.Ready(dessert, ColdZone.Chill), "frozen dessert is only recognized for proper processing zone");
        Check(Fridge.Bonus(Item("ration", "WATER_RATION"), ColdZone.Chill) == 20, "native eligibility chills water ration");
        Check(Fridge.Bonus(Item("bottled_water_premium"), ColdZone.Chill) == 20, "native premium water exception retained");
        Check(Fridge.Bonus(Item("beis_icecream"), ColdZone.Freeze) == 25 && Fridge.Bonus(Item("beis_icecream"), ColdZone.Chill) == 0, "native exact icecream exception only freezes");
        Check(Fridge.Bonus(Item("nudka"), ColdZone.Chill) == 20 && Fridge.Bonus(Item("nudka"), ColdZone.Freeze) == 25, "native spirit has different bonuses in two zones");
        Check(Fridge.Bonus(Item("bread", "FOOD"), ColdZone.Chill) == 0 && Fridge.Bonus(Item("bread", "FOOD"), ColdZone.Freeze) == 0, "ordinary food never inferred eligible from broad food tag");
        Check(Fridge.Bonus(Item("wine_bottle", "BREVAGE"), ColdZone.Chill) == 0, "native excluded wine bottle stays excluded");
        Check(Fridge.Bonus(Item("machine", "MACHINE", "BREVAGE"), ColdZone.Chill) == 0, "native machine rejection takes precedence over beverage tag");
        drink.modifiedState.dict.Remove("IS_OWNED_TAG");
        Check(Fridge.Bonus(drink, ColdZone.Chill) == 0, "native ownership gate remains active");
        Check(drink.itemFeatures.Count == 0 && drink.modifiedState.dict.Count == 0, "classification never applies features or modifies state");
        // A managed graph using the game's legacy machine layout, without constructing any UI.
        var machine = Item("fridge", "MACHINE");
        machine.modifiedState.dict.Add("FRIDGE_TAG", new TagState("FRIDGE_TAG", "Fridge") { valueEnabled = true });
        var chill = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        var freeze = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(chill, typeof(GameInventory), "<parent>k__BackingField", machine);
        Field(freeze, typeof(GameInventory), "<parent>k__BackingField", machine);
        var layout = (GridPixelElement)FormatterServices.GetUninitializedObject(typeof(GridPixelElement)); Field(layout, typeof(GridPixelElement), "gridWidth", 3);
        Field(layout, typeof(GridPixelElement), "childElements", new PixelElement[] { null, null, null, null, chill, freeze });
        var window = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(window, typeof(PixelWindow), "<childElement>k__BackingField", layout); Set(machine, "<contentWindow>k__BackingField", window);
        Check(Fridge.Zone(chill) == ColdZone.Chill && Fridge.Zone(freeze) == ColdZone.Freeze, "native inventory references distinguish fridge zones without stored index guesses");
        Check(VendingMachineHelper.GetVendingInventory(machine) == chill && Vending.Machine(chill) == null, "fridge first grid is not misidentified as vending despite identical native body position");
        machine.modifiedState.dict.Remove("FRIDGE_TAG");
        machine.modifiedState.dict.Add("VENDING_MACHINE_TAG", new TagState("VENDING_MACHINE_TAG", "Vending") { valueEnabled = true });
        Check(Vending.Machine(chill) == machine && Vending.Machine(freeze) == null && Fridge.Zone(chill) == ColdZone.None, "vending requires correct tag and stock grid, not another compartment");
        Check(!Vending.Powered(chill), "native power query rejects vending with no battery slot without consuming power");
        return checks;
    }
}

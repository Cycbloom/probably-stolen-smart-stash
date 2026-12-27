using System;
using System.Collections.Generic;
using System.Linq;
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
        SupplyCrates();
        FeedTests();
        LabelTests();
        checks += FurnaceFluxTests.RunAll();
        checks += PrinterPolicyTests.RunAll();
        checks += MouseTrapTests.RunAll();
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
        Check(!machine.IsTag("VENDING_MACHINE_TAG") && Vending.Machine(chill, machine) == machine && Vending.Machine(freeze, machine) == null, "installed native vending stock is recognized without unused vending tag, other compartment is rejected");
        machine.modifiedState.dict.Add("VENDING_MACHINE_TAG", new TagState("VENDING_MACHINE_TAG", "Vending") { valueEnabled = true });
        Check(Vending.Machine(chill, null) == null && Fridge.Zone(chill) == ColdZone.None, "tag alone cannot identify an uninstalled machine or confuse it with fridge");
        Check(!Vending.Powered(chill), "native power query rejects vending with no battery slot without consuming power");
        var storeField = typeof(PlayerStore).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStore = storeField.GetValue(null); int previousRevision = Storage.Revision;
        var testStore = (PlayerStore)FormatterServices.GetUninitializedObject(typeof(PlayerStore)); testStore.modData = new Dictionary<string, string>();
        chill.identifier = "smartstash-test-vending";
        try
        {
            storeField.SetValue(null, testStore);
            Storage.SaveAccess(chill, new AreaAccess { Insert = true });
            var enabled = Storage.Access(chill);
            Check(enabled.Insert && !enabled.Remove, "native mod-data write/read persists allow-insert independently");
            Check(AreaPolicy.CanTarget(enabled, false, false, Vending.Machine(chill, machine) != null, true), "enabled vending becomes an automatic restock target without ordinary category configuration");
            Storage.SaveAccess(chill, new AreaAccess());
            var disabled = Storage.Access(chill);
            Check(!disabled.Insert && !disabled.Remove && !AreaPolicy.CanTarget(disabled, false, false, true, true), "disabling restock persists and removes vending target");
            Storage.SaveAccess(chill, new AreaAccess { Insert = true });
            Check(Storage.Access(chill).Insert && testStore.modData.Count == 1, "re-enabling same vending area updates stable action key rather than creating another record");

            var rule = new Rule();
            AreaFilters.SetPurpose(rule, "FOOD");
            rule.Reject = new FilterNode();
            rule.Reject.AddItem("custom_item");
            string key = Storage.Key(chill);
            int previousEntries = testStore.modData.Count;
            var previewRule = new Rule();
            Vending.SeedExclusions(chill, key, previewRule, preview: true);
            Check(testStore.modData.Count == previousEntries &&
                previewRule.Negative.Matches(new FilterFacts { Id = "gamblers_coin" }),
                "vending preview applies defaults without writing to the save");
            Vending.SeedExclusions(chill, key, rule);
            var persisted = Storage.Read(chill);
            var coin = new FilterFacts { Id = "gamblers_coin" };
            var lottery = new FilterFacts { Id = "lottery_ticket", Types = new List<string> { "LOTTERY" } };
            var document = new FilterFacts { Id = "manual", Types = new List<string> { "DOCUMENT" } };
            Check(persisted.Input && persisted.Positive.Matches(new FilterFacts { Types = new List<string> { "FOOD" } }) &&
                persisted.Negative.Matches(new FilterFacts { Id = "custom_item" }),
                "vending defaults preserve existing selected categories and exclusions");
            Check(persisted.Negative.Matches(coin) && persisted.Negative.Matches(lottery) && persisted.Negative.Matches(document),
                "vending defaults exclude the gambler's coin, lottery and documents");
            Check(new[] { "lottery_ticket_old", "scratcher", "scratcher_stack" }
                .All(id => persisted.Negative.Matches(new FilterFacts { Id = id })),
                "old tickets and scratchers stay excluded even without the lottery or document categories");
            var card = new FilterFacts { Id = "card", Types = new List<string> { "ACCESS_CARD" } };
            var tool = Item("standard_tool", "TOOL");
            var toolTypes = new List<string> { "TOOL" };
            Vending.AddStockTags(tool, toolTypes);
            Check(!persisted.Negative.Matches(new FilterFacts { Id = tool.identifier, Types = toolTypes }),
                "ordinary tools remain eligible for vending under the new defaults");
            tool.modifiedState.dict.Add("HYPERTECH_CHARGE_RATE_TAG", new TagState("HYPERTECH_CHARGE_RATE_TAG", "Charge rate") { valueEnabled = true });
            Vending.AddStockTags(tool, toolTypes);
            Check(persisted.Negative.Matches(card) && persisted.Negative.Matches(new FilterFacts { Id = tool.identifier, Types = toolTypes }) &&
                SharedStockExclusions.TradeSupplies.All(id => persisted.Negative.Matches(new FilterFacts { Id = id })),
                "vending defaults exclude access cards, hypertech equipment, the bioreactor, and all trade perfumes");

            persisted.Reject.Children.RemoveAll(n => n.Value == "gamblers_coin");
            Storage.Save(chill, persisted);
            persisted = Storage.Read(chill);
            Vending.SeedExclusions(chill, key, persisted);
            Check(!persisted.Negative.Matches(coin) && persisted.Negative.Matches(lottery),
                "removing a default exclusion stays effective after reading the same vending rule again");

            ModHelper.SetModDataBool(Core.Id, "vending_exclusions_v2:" + key, false);
            Vending.SeedExclusions(chill, key, persisted);
            Check(!persisted.Negative.Matches(coin) && persisted.Negative.Matches(card),
                "upgrading an old vending rule does not restore earlier defaults the player removed");
        }
        finally { storeField.SetValue(null, previousStore); Storage.Revision = previousRevision; }
        Check(Storage.IsContainerBody(Item("bag", "STORAGE")) && Storage.IsContainerBody(Item("machine", "MACHINE")), "container infrastructure remains protected even when its actions are disabled");
        Check(!Storage.IsContainerBody(Item("gun", "WEAPON")), "unselected weapon attachment slots do not protect all weapon bodies");
        var furnace = Item("furnace", "MACHINE");
        var panels = new List<MachineryPanel>();
        var inventories = new List<GameGridInventory>();
        foreach (string role in new[] { "module", "input", "output", "ingredients" })
        {
            var inventory = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
            Field(inventory, typeof(GameInventory), "<parent>k__BackingField", furnace);
            Field(inventory, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
            var intake = (MachineryIntake)FormatterServices.GetUninitializedObject(typeof(MachineryIntake));
            Field(intake, typeof(MachineryIntake), "<content>k__BackingField", inventory);
            var panel = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel)); panel.role = role;
            Field(panel, typeof(MachineryPanel), "<content>k__BackingField", intake);
            panels.Add(panel); inventories.Add(inventory);
        }
        var machineRow = (MachineryPanelRow)FormatterServices.GetUninitializedObject(typeof(MachineryPanelRow));
        Field(machineRow, typeof(MachineryPanelRow), "panels", panels);
        var furnaceWindow = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(furnaceWindow, typeof(PixelWindow), "<childElement>k__BackingField", machineRow); Set(furnace, "<contentWindow>k__BackingField", furnaceWindow);
        Check(MachineAreas.Input(inventories[1]) && MachineAreas.Output(inventories[2]) && !MachineAreas.Output(inventories[0]), "native panel roles distinguish wrapped furnace input, output, and module inventories");
        Check(!inventories[2].IsInsertLocked() && Storage.RemoveSupported(inventories[2]), "unlocked furnace output still supports removal by native output role");
        Check(!Storage.RemoveSupported(inventories[1]) && !Storage.RemoveSupported(inventories[0]), "machine input and module bays do not gain removal permission from output support");
        furnace.itemTypes.Clear(); furnace.itemTypes.Add("HOUSEHOLD_GOOD");
        Check(MachineAreas.Input(inventories[3]) && MachineAreas.Label(MachineAreas.Role(inventories[3])) == "machine_ingredients", "native ingredients role is processing even when owner is a household wine bottle rather than MACHINE");
        Check(!Storage.RemoveSupported(inventories[3]) && !Storage.RemoveSupported(inventories[1]), "household processing containers cannot have their working ingredients drained");
        Check(!MachineAreas.Input(inventories[0]) && !MachineAreas.Input(inventories[2]), "processing recognition leaves module and output bays out of refill priority");
        panels[1].role = "storage";
        Set(furnace, "<identifier>k__BackingField", PackingMachine.ItemId);
        Check(PackingMachine.Section(inventories[1]) == "storage" && PackingMachine.Section(inventories[2]) == "output",
            "Artisan Workshop's native machinery row separates its storage-role input from its output");
        Check(inventories.All(PackingMachine.Contains), "ordinary routing ignores every compartment of an Artisan packing machine");
        Set(furnace, "<identifier>k__BackingField", "unrelated_machine");
        Check(!inventories.Any(PackingMachine.Contains) && PackingMachine.Section(inventories[1]) == "",
            "a different machine with the same panel role does not activate Artisan compatibility");
        var menu = (GridPixelElement)FormatterServices.GetUninitializedObject(typeof(GridPixelElement));
        Field(menu, typeof(GridPixelElement), "gridWidth", 1); Field(menu, typeof(GridPixelElement), "gridHeight", 3);
        var originalRows = new PixelElement[] {
            (RichTextElement)FormatterServices.GetUninitializedObject(typeof(RichTextElement)),
            (RichTextElement)FormatterServices.GetUninitializedObject(typeof(RichTextElement)),
            (RichTextElement)FormatterServices.GetUninitializedObject(typeof(RichTextElement)) };
        Field(menu, typeof(GridPixelElement), "childElements", originalRows);
        Field(menu, typeof(GridPixelElement), "childInners", new TreeNodeRender[3]);
        Field(menu, typeof(GridPixelElement), "childMinimumSize", new (int, int)[] { (90, 20), (90, 20), (90, 20) });
        var originalRoot = menu;
        for (int open = 0; open < 3; open++)
        {
            Check(MenuRows.Grow(menu) == 3 && menu.gridHeight == 4 && object.ReferenceEquals(originalRoot, menu), "menu extension preserves exact root identity on repeated opens");
            Check(menu.GetElement(0, 0) == originalRows[0] && menu.GetElement(0, 1) == originalRows[1] && menu.GetElement(0, 2) == originalRows[2] && menu.GetElement(0, 3) == null, "native and companion menu rows retain exact references and new slot is empty");
            MenuRows.TrimLast(menu);
            Check(menu.gridHeight == 3 && menu.GetElement(0, 2) == originalRows[2], "menu cleanup removes only appended slot without duplicate rows");
        }
        return checks;
    }
    private static TagState Tag(GameItem item, string name, int value = 0)
    {
        var tag = new TagState(name, name) { valueEnabled = true, valueInt = value };
        item.modifiedState.dict[name] = tag;
        return tag;
    }
    private static void LabelTests()
    {
        var item = Item("packet_red_cigarette");
        Set(item, "<unitCount>k__BackingField", 1);
        var real = new ItemCondition { identifier = "counterfeitCigarette", compareValue = -50 };
        var genuine = new ItemCondition { identifier = "genuineCigarette", compareValue = 0 };
        var feature = new ItemFeature("CATEGORY_GENUINE_CIGARETTE");
        feature.SetConditions(real, real);
        item.itemFeatures.Add(feature);
        var buyer = (StoreClient)FormatterServices.GetUninitializedObject(typeof(StoreClient));
        using (var off = new CigaretteLabels(false, "FACTION_UPPER_LEVEL"))
        using (var other = new CigaretteLabels(true, "FACTION_LOWER_LEVEL"))
            Check(!off.CanRelabel(item) && !other.CanRelabel(item), "opt out and other factions unaffected");
        using (var labels = new CigaretteLabels(true, "FACTION_UPPER_LEVEL"))
        {
            Check(labels.CanRelabel(item) && CigaretteLabels.Eligible(feature), "upper buyer counterfeit candidate");
            labels.Apply(item, feature, genuine);
            Check(feature.realCondition == real && feature.GetCurrentItemCondition() == genuine &&
                !CigaretteLabels.Eligible(feature), "only public label changes");
            buyer.canClientExposeFeature = (f, c) => true;
            Check(buyer.CanClientExposeThisFeature(feature), "native detection rejects fake label");
            buyer.canClientExposeFeature = (f, c) => false;
            Check(!buyer.CanClientExposeThisFeature(feature), "buyer without detection accepts label");
        }
        Check(feature.GetCurrentItemCondition() == real, "unselected label restored");
        feature.fakeCondition = genuine;
        feature.SetExposed(true);
        using (var labels = new CigaretteLabels(true, "FACTION_UPPER_LEVEL"))
            labels.Apply(item, feature, genuine);
        Check(feature.IsExposed() && feature.fakeCondition == genuine, "rollback restores exposure and prior label");
        using (var labels = new CigaretteLabels(true, "FACTION_UPPER_LEVEL"))
        {
            labels.Apply(item, feature, genuine);
            labels.Keep(item);
        }
        Check(feature.GetCurrentItemCondition() == genuine && feature.realCondition == real, "successful placement retains only public label");
    }
    private static void FeedTests()
    {
        var brewer = Item(MachineFeed.Brewer, "MACHINE");
        var bin = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(bin, typeof(GameInventory), "<parent>k__BackingField", brewer);
        Field(bin, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
        var panel = (MachineryPanel)FormatterServices.GetUninitializedObject(typeof(MachineryPanel));
        Field(panel, typeof(MachineryPanel), "<content>k__BackingField", bin);
        var stack = (MachineryStack)FormatterServices.GetUninitializedObject(typeof(MachineryStack));
        Field(stack, typeof(MachineryStack), "children", new List<PixelElement> { panel });
        var window = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
        Field(window, typeof(PixelWindow), "<childElement>k__BackingField", stack);
        Set(brewer, "<contentWindow>k__BackingField", window);
        panel.role = "grape";
        Check(MachineAreas.Input(bin) && MachineFeed.Identify(bin).Kind == "grape", "nested grape intake");
        var water = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(water, typeof(GameInventory), "<parent>k__BackingField", brewer);
        var pair = (MachineryStack)FormatterServices.GetUninitializedObject(typeof(MachineryStack));
        Field(pair, typeof(MachineryStack), "children", new List<PixelElement> { bin, water });
        panel.role = "supplies";
        Field(panel, typeof(MachineryPanel), "<content>k__BackingField", pair);
        Check(MachineFeed.Identify(bin).Kind == "yeast" && MachineFeed.Identify(water).Kind == "water", "paired yeast and liquid supply slots");
        Field(panel, typeof(MachineryPanel), "<content>k__BackingField", bin);
        panel.role = "other";
        Check(!MachineAreas.Input(bin) && !MachineAreas.Output(bin), "internal sorted bins are not routed");
        panel.role = "ferment";
        Check(MachineAreas.Output(bin) && Storage.RemoveSupported(bin), "fermentation bin is a source");
        var berry = Item("berry");
        Tag(berry, "BERRY_TAG");
        var grade = Tag(berry, "BERRY_CONDITION_INT");
        var grape = new MachineFeed("grape", "normal", "small");
        for (int i = -2; i <= 2; i++)
        {
            grade.valueInt = i;
            Check(grape.Matches(berry) == (i >= 0 && i <= 2), "berry quality " + i);
        }
        grade.valueInt = 1;
        grape.Set("normal", false);
        Check(!grape.Matches(berry), "normal fruit disabled");
        grade.valueInt = 2;
        Check(grape.Matches(berry), "small fruit independently enabled");
        var battery = Item("battery");
        Tag(battery, "power_source_item");
        var energy = Tag(battery, "power_source_item_energy", 49);
        Tag(battery, "power_source_item_max_energy", 50);
        var target = new RouteTarget { Feed = new MachineFeed("charge") };
        var route = new RouteItem { Native = new NativeSource { Item = battery } };
        Check(AreaPolicy.StateMatches(route, target), "partially charged battery accepted");
        energy.valueInt++;
        Check(!AreaPolicy.StateMatches(route, target), "recheck charged battery before move");
        var pack = new MachineFeed("pack", "common_ore");
        Check(pack.Matches(Item("common_ore")) && !pack.Matches(Item("scrap_metal")), "pack accepts one kind");
        var ruins = Item("broken");
        Tag(ruins, "RUINED_MACHINE_V2_TAG");
        var size = Tag(ruins, "RUINED_MACHINE_SIZE_INT", 2);
        var dismantle = new MachineFeed("ruins", "size0", "medium1", "medium2", "size2");
        Check(dismantle.Matches(ruins), "large ruins");
        dismantle.Set("size2", false);
        Check(!dismantle.Matches(ruins), "large ruins disabled");
        size.valueInt = 0;
        Check(dismantle.Matches(ruins), "small ruins enabled");
        size.valueInt = 1;
        dismantle.Set("medium1", false);
        Set(ruins, "<spritePath>k__BackingField", "ruined_machine_medium1");
        Check(!dismantle.Matches(ruins), "first medium shape disabled");
        Set(ruins, "<spritePath>k__BackingField", "ruined_machine_medium2");
        Check(dismantle.Matches(ruins), "second medium shape enabled");
        var bottle = Item("wine_bottle");
        Tag(bottle, "WINE_CONTAINER_TAG");
        var wine = Tag(bottle, "WINE_CONTAINER_STATE");
        var empty = new MachineFeed("bottle");
        Check(empty.Matches(bottle) && !MachineFeed.CanTake(bin, bottle), "empty bottle accepted only on input");
        wine.valueInt = 1;
        Check(!empty.Matches(bottle) && MachineFeed.CanTake(bin, bottle), "fermenting bottle leaves brewer only");
        wine.valueInt = 2;
        Check(!empty.Matches(bottle) && MachineFeed.CanTake(bin, bottle), "finished wine leaves brewer only");
        Set(brewer, "<identifier>k__BackingField", "furnace");
        panel.role = "input";
        var furnace = MachineFeed.Identify(bin);
        var ore = Item("common_ore");
        Check(furnace.Matches(ore) && !furnace.Matches(berry), "furnace raw material list");
        furnace.Set("common_ore", false);
        Check(!furnace.Matches(ore), "ore disabled");
        var view = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Field(view, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
        view.EnableTag("artisan_workshop_pack_grid");
        Set(ore, "<parentInventory>k__BackingField", view);
        Field(view, typeof(GameGridInventory), "items", new List<GameItem> { ore });
        Check(Storage.Key(view) == "r:workshop_pack:common_ore" && !Storage.RemoveSupported(view), "detached workshop pack key and direction");
        var refill = MachineFeed.Identify(view);
        var incoming = new RouteItem { Native = new NativeSource { Item = ore }, Facts = new FilterFacts { Id = "common_ore" } };
        var packTarget = new RouteTarget { Feed = refill, ProcessingInput = true, Rule = AreaPolicy.EffectiveRule(new Rule(), true) };
        var home = new RouteTarget { Rule = new Rule { Receive = new FilterNode { Kind = "item", Value = "common_ore" } } };
        Check(AreaPolicy.Priority(packTarget, incoming) > AreaPolicy.Priority(home, incoming), "refill outranks exact storage");
        packTarget.Rule.Reject = new FilterNode { Kind = "item", Value = "common_ore" };
        Check(AreaPolicy.Priority(packTarget, incoming) < 0, "explicit exclusions still prevent refill");
        Check(refill.Matches(Item("common_ore")) && !refill.Matches(berry), "only matching units refill opened pack");
        Set(berry, "<parentInventory>k__BackingField", view);
        Field(view, typeof(GameGridInventory), "items", new List<GameItem> { ore, berry });
        Check(Storage.Key(view) == null && MachineFeed.Identify(view) == null, "mixed packs fail closed");
    }
    private static void SupplyCrates()
    {
        var crate = Item("supply-crate", "SUPPLY_CRATE");
        crate.modifiedState.dict.Add(LockHelper.LOCKED_CONTAINER_TAG, new TagState(LockHelper.LOCKED_CONTAINER_TAG, "Locked container") { valueEnabled = true });
        var locked = new TagState(LockHelper.LOCK_STATUS, "Locked") { valueBool = true };
        crate.modifiedState.dict.Add(LockHelper.LOCK_STATUS, locked);
        var card = new TagState(LockHelper.LOCK_ID, "Card").SetString(LockHelper.LOCK_ID_SEC);
        crate.modifiedState.dict.Add(LockHelper.LOCK_ID, card);
        var grid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory)); grid.identifier = "test-crate";
        Field(grid, typeof(GameInventory), "<parent>k__BackingField", crate);
        Field(grid, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
        var window = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow)); window.isLocked = true;
        Field(window, typeof(PixelWindow), "<childElement>k__BackingField", grid); Set(crate, "<contentWindow>k__BackingField", window);
        var storeField = typeof(PlayerStore).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic);
        var previousStore = storeField.GetValue(null); int previousRevision = Storage.Revision;
        var testStore = (PlayerStore)FormatterServices.GetUninitializedObject(typeof(PlayerStore)); testStore.modData = new Dictionary<string, string>();
        try
        {
            storeField.SetValue(null, testStore);
            Check(!Storage.OpenedSupplyCrate(grid) && !Storage.Access(grid).Remove, "sealed card crate does not default to removal");
            locked.valueBool = false; crate.itemTypes.Clear();
            Check(!Storage.OpenedSupplyCrate(grid), "unlocked tag cannot bypass a still locked native window");
            window.isLocked = false;
            Tag(crate, "LOU_TOY_BOX_TAG");
            Check(!Storage.Access(grid).Remove && !Storage.Accessible(grid, true), "Lou box locked despite open crate");
            Storage.SaveAccess(grid, new AreaAccess { Insert = true, Remove = true });
            Check(!Storage.Access(grid).Insert && !Storage.Access(grid).Remove, "Lou box overrides old permissions");
            crate.modifiedState.dict.Remove("LOU_TOY_BOX_TAG");
            testStore.modData.Clear();
            var initial = Storage.Access(grid);
            Check(Storage.OpenedSupplyCrate(grid) && initial.Remove && !initial.Insert && testStore.modData.Count == 0, "opened crate remains recognized after native supply type removal and defaults to take-only without writing a choice");
            Check(Storage.RemoveSupported(grid) && Storage.Accessible(grid, false) && Storage.IsContainerBody(crate), "opened crate can supply loot while its own container body stays protected");
            Storage.SaveAccess(grid, new AreaAccess());
            Check(!Storage.Access(grid).Remove && !Storage.Access(grid).Insert, "manual take-off choice overrides opened crate preset on reread");
            Storage.SaveAccess(grid, new AreaAccess { Insert = true });
            Check(Storage.Access(grid).Insert && !Storage.Access(grid).Remove, "opened crate still supports independent manual insert and remove choices");
            locked.valueBool = true;
            Check(!Storage.OpenedSupplyCrate(grid) && !Storage.Accessible(grid, false), "relocked crate cannot be accessed despite a saved action choice");
            locked.valueBool = false; card.SetString("PACKAGED_AMMO");
            Check(!Storage.OpenedSupplyCrate(grid), "other lock containers are not mistaken for card-unlocked supply crates");
            card.SetString(LockHelper.LOCK_ID_MED);
            Check(Storage.OpenedSupplyCrate(grid), "medical identification card crate is recognized after opening too");

            var stolenCrate = Item("pristine_metal_case");
            stolenCrate.modifiedState.dict.Add(LockHelper.LOCKED_CONTAINER_TAG, new TagState(LockHelper.LOCKED_CONTAINER_TAG, "Locked container") { valueEnabled = true });
            var stolenLocked = new TagState(LockHelper.LOCK_STATUS, "Locked") { valueBool = true };
            stolenCrate.modifiedState.dict.Add(LockHelper.LOCK_STATUS, stolenLocked);
            stolenCrate.modifiedState.dict.Add(LockHelper.LOCK_ID, new TagState(LockHelper.LOCK_ID, "Card").SetString("LOCK_ID_STOLEN"));
            var stolenGrid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
            stolenGrid.identifier = "test-stolen-case";
            Field(stolenGrid, typeof(GameInventory), "<parent>k__BackingField", stolenCrate);
            Field(stolenGrid, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
            var stolenWin = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
            stolenWin.isLocked = true;
            Field(stolenWin, typeof(PixelWindow), "<childElement>k__BackingField", stolenGrid);
            Set(stolenCrate, "<contentWindow>k__BackingField", stolenWin);

            int modDataBeforeStolen = testStore.modData.Count;
            Check(!Storage.OpenedSupplyCrate(stolenGrid) && !Storage.Access(stolenGrid).Remove, "sealed scavenging metal case does not default to removal");
            stolenLocked.valueBool = false; stolenWin.isLocked = false;
            var stolenInitial = Storage.Access(stolenGrid);
            Check(Storage.OpenedSupplyCrate(stolenGrid) && stolenInitial.Remove && !stolenInitial.Insert && testStore.modData.Count == modDataBeforeStolen,
                "unlocked scavenging metal case (LOCK_ID_STOLEN) defaults to take-only without writing a choice");
            Storage.SaveAccess(stolenGrid, new AreaAccess());
            Check(!Storage.Access(stolenGrid).Remove && !Storage.Access(stolenGrid).Insert, "manual choice overrides LOCK_ID_STOLEN crate preset");

            var woodenCrate = Item("battered_wooden_crate", "SUPPLY_CRATE");
            var woodenGrid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
            woodenGrid.identifier = "test-wooden-crate";
            Field(woodenGrid, typeof(GameInventory), "<parent>k__BackingField", woodenCrate);
            Field(woodenGrid, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
            var woodenWin = (PixelWindow)FormatterServices.GetUninitializedObject(typeof(PixelWindow));
            woodenWin.isLocked = true;
            Field(woodenWin, typeof(PixelWindow), "<childElement>k__BackingField", woodenGrid);
            Set(woodenCrate, "<contentWindow>k__BackingField", woodenWin);
            int modDataBeforeWooden = testStore.modData.Count;
            Check(!Storage.OpenedSupplyCrate(woodenGrid) && !Storage.Access(woodenGrid).Remove, "locked-window SUPPLY_CRATE without LOCKED_CONTAINER_TAG stays inaccessible");
            woodenWin.isLocked = false;
            var woodenInitial = Storage.Access(woodenGrid);
            Check(Storage.OpenedSupplyCrate(woodenGrid) && woodenInitial.Remove && !woodenInitial.Insert && testStore.modData.Count == modDataBeforeWooden,
                "unlocked scavenging wooden crate (SUPPLY_CRATE without lock tag) defaults to take-only without writing a choice");
            Check(Storage.IsContainerBody(woodenCrate), "unlocked scavenging wooden crate body remains protected");

            var ordinary = Item("ordinary-box", "STORAGE"); Field(grid, typeof(GameInventory), "<parent>k__BackingField", ordinary);
            Check(!Storage.OpenedSupplyCrate(grid), "ordinary storage does not inherit supply crate defaults");
        }
        finally { storeField.SetValue(null, previousStore); Storage.Revision = previousRevision; }
    }
}

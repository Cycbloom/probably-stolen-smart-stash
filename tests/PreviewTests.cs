using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using SmartStash;

internal static class PreviewTests
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static void Set(object instance, Type owner, string name, object value)
    { owner.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).SetValue(instance, value); }
    private static GameGridInventory Grid(int width, int height)
    {
        var grid = (GameGridInventory)FormatterServices.GetUninitializedObject(typeof(GameGridInventory));
        Set(grid, typeof(GameGridInventory), "items", new List<GameItem>());
        Set(grid, typeof(GameGridInventory), "<inventoryShape>k__BackingField", new GridShapeBuilder(width, height).SetDataFill(0).SetDataOutside(1).Build());
        Set(grid, typeof(TagSystem), "<dict>k__BackingField", new Dictionary<string, TagState>());
        return grid;
    }
    private static GameItem Item(string id, int units, int width = 1, int height = 1)
    {
        var item = (GameItem)FormatterServices.GetUninitializedObject(typeof(GameItemElement));
        Set(item, typeof(GameItem), "<identifier>k__BackingField", id);
        Set(item, typeof(GameItem), "<unitCount>k__BackingField", units);
        Set(item, typeof(GameItem), "<modifiedShape>k__BackingField", new GridShapeBuilder(width, height).SetDataFill(1).SetDataOutside(0).Build());
        Set(item, typeof(GameItem), "<modifiedState>k__BackingField", new TagSystem());
        Set(item, typeof(GameItem), "<state>k__BackingField", new TagSystem());
        item.mayStackItemFunc = (a, b) => a.identifier == b.identifier;
        return item;
    }
    private static RouteItem Route(GameItem item)
    { return new RouteItem { Facts = new FilterFacts { Id = item.identifier }, Native = new NativeSource { Item = item }, Remaining = item.unitCount }; }
    private static RouteTarget Target(GameGridInventory grid)
    { return new RouteTarget { Key = "target", Native = grid }; }
    internal static int RunAll()
    {
        // Only a managed grid-size field is read by the native query; no UI is constructed.
        UISettings.current = (UISettings)FormatterServices.GetUninitializedObject(typeof(UISettings));
        UISettings.current.gridSize = 16;
        var grid = Grid(2, 1); var report = new RouteReport { Preview = true }; var p = new PreviewSpace(report); var target = Target(grid);
        GameItem a = Item("a", 1), b = Item("b", 1), c = Item("c", 1);
        Check(p.Put(Route(a), target, 1).Amount == 1, "first virtual cell reserved");
        Check(p.Put(Route(b), target, 1).Amount == 1, "second item uses different virtual cell");
        Check(p.Put(Route(c), target, 1).Amount == 0, "batch preview cannot reuse already reserved space");
        Check(grid.childItems.Count == 0 && a.unitCount == 1 && b.unitCount == 1 && a.parentInventory == null, "preview never attaches or changes real items");
        grid = Grid(1, 2); p = new PreviewSpace(new RouteReport());
        Check(p.Put(Route(Item("wide", 1, 2, 1)), Target(grid), 1).Amount == 1, "native rotated shape fit supported");
        grid = Grid(1, 1); p = new PreviewSpace(new RouteReport());
        Check(p.Put(Route(Item("oversize", 1, 2, 2)), Target(grid), 1).Amount == 0, "oversized item rejected");
        grid = Grid(1, 1); grid.maxSlotAmountItemFunc = (item, g, slot) => 5; p = new PreviewSpace(new RouteReport()); target = Target(grid);
        GameItem first = Item("stack", 3), second = Item("stack", 4);
        Check(p.Put(Route(first), target, 3).Amount == 3, "new virtual stack quantity");
        Check(p.Put(Route(second), target, 4).Amount == 2, "compatible next source fills reserved stack only to native cap");
        Check(p.Put(Route(second), target, 2).Amount == 0, "full virtual stack cannot overfill");
        Check(p.Existing(target, "stack") == 5, "vending count includes all virtual additions");
        Check(first.unitCount == 3 && second.unitCount == 4 && grid.childItems.Count == 0, "stack simulation preserves native quantities");
        grid = Grid(1, 1); grid.maxSlotAmountItemFunc = (item, g, slot) => 5;
        var existing = Item("stack", 2);
        Set(existing, typeof(GameItem), "<parentInventory>k__BackingField", grid);
        Set(grid, typeof(GameGridInventory), "items", new List<GameItem> { existing });
        p = new PreviewSpace(new RouteReport()); target = Target(grid);
        Check(p.Put(Route(Item("stack", 4)), target, 4).Amount == 3, "existing stack capacity shared by whole batch");
        Check(p.Put(Route(Item("stack", 1)), target, 1).Amount == 0, "existing stack cannot be reserved twice");
        Check(existing.unitCount == 2 && grid.childItems[0] == existing && existing.parentInventory == grid, "existing stack quantity and parent preserved");
        grid = Grid(2, 1); var occupied = Item("occupied", 1);
        Set(occupied, typeof(GameItem), "<parentInventory>k__BackingField", grid);
        Set(grid, typeof(GameGridInventory), "items", new List<GameItem> { occupied });
        p = new PreviewSpace(new RouteReport()); target = Target(grid);
        Check(p.Put(Route(Item("new", 1)), target, 1).Amount == 1, "native existing shape blocks its own cell");
        Check(p.Put(Route(Item("another", 1)), target, 1).Amount == 0, "native and planned occupancy combine");
        Check(grid.childItems.Count == 1 && grid.childItems[0] == occupied && occupied.modifiedShape.minX == 0, "existing item order and placement unchanged");
        grid = Grid(1, 1); grid.maxSlotAmountItemFunc = (item, g, slot) => 5; grid.maxSlotAddItemFunc = (item, g, slot) => 1;
        p = new PreviewSpace(new RouteReport()); target = Target(grid); var gradual = Item("gradual", 5);
        int total = 0; for (int i = 0; i < 6; i++) total += p.Put(Route(gradual), target, 5).Amount;
        Check(total == 5 && p.Existing(target, "gradual") == 5, "per-transfer add limit does not incorrectly shrink total stack capacity");
        var sourceGrid = Grid(1, 1); sourceGrid.maxSlotAmountItemFunc = (item, g, slot) => 5;
        sourceGrid.minSlotAmountItemFunc = (item, g, slot) => 2; sourceGrid.maxSlotRemoveItemFunc = (item, g, slot) => 1;
        var reserve = Item("reserve", 5);
        Set(reserve, typeof(GameItem), "<parentInventory>k__BackingField", sourceGrid);
        Set(sourceGrid, typeof(GameGridInventory), "items", new List<GameItem> { reserve });
        grid = Grid(5, 1); p = new PreviewSpace(new RouteReport()); target = Target(grid);
        total = 0; for (int i = 0; i < 6; i++) total += p.Put(Route(reserve), target, 5).Amount;
        Check(total == 3, "whole batch retains native source minimum despite per-transfer remove limit");
        Check(reserve.unitCount == 5 && reserve.parentInventory == sourceGrid, "native retained source stays untouched by preview");
        sourceGrid = Grid(1, 1); var completed = Item("completed", 1);
        Set(completed, typeof(GameItem), "<parentInventory>k__BackingField", sourceGrid);
        Set(sourceGrid, typeof(GameGridInventory), "items", new List<GameItem> { completed });
        grid = Grid(1, 1); report = new RouteReport(); p = new PreviewSpace(report);
        var saleTarget = Target(grid); saleTarget.Key = "vending";
        var coldTarget = Target(sourceGrid); coldTarget.Key = "cold";
        Check(p.Put(Route(completed), saleTarget, 1).Amount == 1 && p.Existing(coldTarget, "completed") == 0, "preview counts exported cold stock as removed without changing native stock");
        var refill = p.Put(Route(Item("raw", 1)), coldTarget, 1);
        Check(refill.Amount == 0 && report.Approximate && refill.Reason == "reason_refill_estimate", "freed-cell refill preview is explicitly conservative instead of claiming exact native occupancy");
        Check(completed.unitCount == 1 && completed.parentInventory == sourceGrid && sourceGrid.childItems.Count == 1, "cold export preview never detaches actual fridge contents");
        return checks;
    }
}

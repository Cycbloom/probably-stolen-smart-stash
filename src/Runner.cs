using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace SmartStash
{
    internal sealed class ItemFacts
    {
        internal readonly List<string> Types;
        internal readonly string Name, Text;
        internal ItemFacts(GameItem item)
        {
            Types = new List<string>(item.GetGameItemType());
            if (item.state != null && item.state.dict != null)
                foreach (string tag in item.state.dict.Keys) if (!Types.Contains(tag)) Types.Add(tag);
            Name = item.GetDisplayName(false) ?? "";
            Text = Name + " " + item.identifier + " " + item.shortDescription + " " + item.longDescription + " " + string.Join(" ", Types.ToArray());
        }
    }
    internal sealed class SourceItem
    {
        internal GameItem Item;
        internal GameInventory Source;
        internal ItemFacts Facts;
        internal int Remaining;
    }
    internal sealed class Target
    {
        internal GameInventory Grid;
        internal Rule Rule;
        internal bool Matches(SourceItem s) { return Rule.Matches(s.Facts.Types, s.Facts.Name, s.Facts.Text); }
    }
    internal sealed class Move
    {
        internal Target Target;
        internal SourceItem Source;
        internal int Amount;
    }

    internal static class Runner
    {
        private static IEnumerator<Move> work;
        private static EmporiumEntry owner;
        private static PlayerStore save;
        private static bool storeScene;
        private static int transferred, failures;
        internal static string LastSummary = "尚未执行智能归仓。";
        internal static bool Busy { get { return work != null; } }
        internal static void Cancel()
        {
            if (work != null) work.Dispose();
            work = null; owner = null; save = null;
        }
        internal static void Start()
        {
            if (Busy || EmporiumEntry.Instance == null || PlayerStore.Instance == null || Editor.IsOpen) return;
            if (Core.LegacyRunning)
            {
                Editor.Notice("请先停用原版「一键归仓」及其排除、售货机伴随补丁，再使用智能归仓。"); return;
            }
            Storage.Migrate(); Settings.LoadStock();
            owner = EmporiumEntry.Instance; save = PlayerStore.Instance; storeScene = Storage.InStore;
            transferred = failures = 0;
            work = Execute().GetEnumerator();
        }
        internal static void Tick()
        {
            if (!Busy) return;
            if (owner != EmporiumEntry.Instance || save != PlayerStore.Instance || storeScene != Storage.InStore || TransitUI.IsOpen)
            { Cancel(); Core.Log("场景或存档变化，归仓已停止。"); return; }
            var timer = Stopwatch.StartNew();
            int steps = 0;
            do
            {
                if (!work.MoveNext())
                {
                    LastSummary = "归仓完成：搬运 " + transferred + " 件，未能放入 " + failures + " 次。";
                    Cancel(); Core.Log(LastSummary); return;
                }
                Move move = work.Current;
                if (move != null) Transfer(move);
                steps++;
            } while (steps < 24 && timer.Elapsed.TotalMilliseconds < 3);
        }
        private static IEnumerable<Move> Execute()
        {
            List<GameInventory> grids = Storage.Collect();
            List<Target> targets = new List<Target>();
            List<GameInventory> outputs = new List<GameInventory>();
            foreach (GameInventory grid in grids)
            {
                Rule r = Storage.Read(grid);
                if (r.Input && Storage.Accessible(grid, true)) targets.Add(new Target { Grid = grid, Rule = r });
                if (r.Output && Storage.Accessible(grid, false)) outputs.Add(grid);
                yield return null;
            }
            // Freeze source membership before moving: a newly received item never becomes a new source this run.
            List<SourceItem> items = new List<SourceItem>();
            HashSet<GameItem> seen = new HashSet<GameItem>();
            var protectedContainers = new HashSet<GameItem>();
            foreach (GameInventory grid in targets.Select(t => t.Grid).Concat(outputs))
            {
                GameItem parent = grid.GetParentItem(); int depth = 0;
                while (parent != null && depth++ < 64)
                {
                    protectedContainers.Add(parent);
                    parent = parent.parentInventory == null ? null : parent.parentInventory.GetParentItem();
                }
            }
            foreach (GameInventory grid in outputs)
                foreach (GameItem item in grid.childItems.ToArray())
                {
                    if (item != null && item.parentInventory == grid && item.unitCount > 0 && !ItemPinHelper.IsPinned(item)
                        && GeneralHelper.IsItemEffectivelyOwned(item) && !protectedContainers.Contains(item) && seen.Add(item))
                        items.Add(new SourceItem { Item = item, Source = grid, Facts = new ItemFacts(item), Remaining = item.unitCount });
                    yield return null;
                }
            foreach (Target target in targets.OrderByDescending(t => t.Rule.Priority))
            {
                GameItem machine = Vending.Machine(target.Grid);
                if (Settings.VendingEnabled && machine != null)
                {
                    foreach (Move move in Vending.Moves(target, items)) yield return move;
                }
                else
                    foreach (SourceItem source in items)
                    {
                        if (Available(source) && target.Grid != source.Source && target.Matches(source))
                            yield return new Move { Target = target, Source = source, Amount = -1 };
                        else yield return null;
                    }
            }
        }
        internal static bool Available(SourceItem s)
        {
            return s.Remaining > 0 && s.Item != null && s.Item.unitCount > 0 && s.Item.parentInventory == s.Source &&
                !ItemPinHelper.IsPinned(s.Item) && GeneralHelper.IsItemEffectivelyOwned(s.Item) && Storage.Accessible(s.Source, false);
        }
        private static void Transfer(Move move)
        {
            SourceItem s = move.Source;
            GameInventory to = move.Target.Grid;
            if (!Available(s) || to == s.Source || !Storage.Accessible(to, true)) return;
            // Never place a container in itself or in any of its descendants.
            if (GraphUtils.FindParentEquals(to, s.Item)) return;
            int available = Math.Min(s.Remaining, s.Item.unitCount);
            int requested = move.Amount < 0 ? available : Math.Min(move.Amount, available);
            int left = GraphUtils.TryAcceptAll(to, s.Item, requested);
            int moved = Math.Max(0, Math.Min(requested, requested - left));
            s.Remaining -= moved;
            transferred += moved;
            if (moved == 0) failures++;
        }
    }
}

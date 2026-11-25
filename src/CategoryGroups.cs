using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    // UI shortcuts over the game's flat tag list; only leaf tags are persisted.
    internal sealed class CategoryGroup
    {
        internal readonly string Name;
        internal readonly string[] Tags;
        internal CategoryGroup(string name, params string[] tags) { Name = name; Tags = tags; }
    }
    internal static class CategoryGroups
    {
        internal static readonly CategoryGroup[] All = {
            new CategoryGroup("日用品", "HOUSEHOLD_GOOD"),
            new CategoryGroup("储藏容器", "STORAGE"),
            new CategoryGroup("食物饮料", "FOOD", "FRESH_FOOD", "PROCESSED_FOOD", "TREAT", "BREVAGE", "WATER", "WATER_RATION", "ALCOHOL"),
            new CategoryGroup("药品医疗", "MEDICAL", "MEDICAL_TOOL"),
            new CategoryGroup("材料", "MATERIAL", "BASIC_MATERIAL", "REFINED_MATERIAL"),
            new CategoryGroup("工具", "TOOL"),
            new CategoryGroup("武器弹药", "WEAPON", "MELEE_WEAPON", "FIREARM", "AMMUNITION", "MUNITION", "GUN_MOD", "ARMOR"),
            new CategoryGroup("模组", "MODULE", "NODE", "HYDROPONIC_MODULE", "ALARM_MODULE", "PRINTER_MODULE", "EVAPORATOR_MODULE"),
            new CategoryGroup("电池能源", "ENERGY_CELL"),
            new CategoryGroup("文档", "DOCUMENT"),
            new CategoryGroup("门禁卡", "ACCESS_CARD")
        };
        internal static HashSet<string> Selected(Rule rule)
        {
            var root = rule.Input ? AreaFilters.Simple(rule.Positive) : null;
            return new HashSet<string>(root == null ? Enumerable.Empty<string>() : root.Children.Where(c => c.Kind == "type").Select(c => c.Value));
        }
        internal static int Count(Rule rule, CategoryGroup group)
        { var selected = Selected(rule); return group.Tags.Count(selected.Contains); }
        internal static void Toggle(Rule rule, CategoryGroup group)
        {
            bool remove = Count(rule, group) == group.Tags.Length;
            var root = (rule.Input ? AreaFilters.Simple(rule.Positive) : null) ?? new FilterNode();
            root.Kind = "any";
            root.Children.RemoveAll(c => c.Kind == "type" && group.Tags.Contains(c.Value));
            if (!remove) root.Children.AddRange(group.Tags.Select(t => new FilterNode { Kind = "type", Value = t }));
            rule.Receive = root; rule.Input = true; rule.Output = false;
        }
    }
}

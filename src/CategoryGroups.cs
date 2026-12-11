using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    // UI shortcuts over the game's flat tag list; only leaf tags are persisted.
    internal sealed class CategoryGroup
    {
        internal readonly string NameKey;
        internal string Name { get { return Loc.Get(NameKey); } }
        internal readonly string[] Tags;
        internal CategoryGroup(string nameKey, params string[] tags) { NameKey = nameKey; Tags = tags; }
    }
    internal static class CategoryGroups
    {
        internal static readonly CategoryGroup[] All = {
            new CategoryGroup("category_household", "HOUSEHOLD_GOOD"),
            new CategoryGroup("category_storage", "STORAGE"),
            new CategoryGroup("category_food", "FOOD", "FRESH_FOOD", "PROCESSED_FOOD", "TREAT", "BREVAGE", "WATER", "WATER_RATION", "ALCOHOL"),
            new CategoryGroup("category_medical", "MEDICAL", "MEDICAL_TOOL"),
            new CategoryGroup("category_materials", "MATERIAL", "BASIC_MATERIAL", "REFINED_MATERIAL"),
            new CategoryGroup("category_tools", "TOOL"),
            new CategoryGroup("category_weapons", "WEAPON", "MELEE_WEAPON", "FIREARM", "AMMUNITION", "MUNITION", "GUN_MOD", "ARMOR"),
            new CategoryGroup("category_modules", "MODULE", "NODE", "HYDROPONIC_MODULE", "ALARM_MODULE", "PRINTER_MODULE", "EVAPORATOR_MODULE"),
            new CategoryGroup("category_power", "ENERGY_CELL"),
            new CategoryGroup("category_documents", "DOCUMENT"),
            new CategoryGroup("category_cards", "ACCESS_CARD")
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

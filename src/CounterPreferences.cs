
using System;
using System.Collections.Generic;
using System.Linq;

namespace SmartStash
{
    // Translate explicit "Never Stock" choices from the old editor into the counter's exclusions.
    internal static class CounterPreferences
    {
        private const string ItemKey = "counter_stock_item_preferences";
        private const string TagKey = "counter_stock_tag_preferences";
        private const string LegacyCategoryKey = "counter_stock_category_preferences";
        private const string MigrationKey = "counter_area_exclusions_v1";

        internal static void Migrate(GameInventory counter, Rule rule)
        {
            if (ModHelper.GetModDataBool(Core.Id, MigrationKey, false)) return;

            var tags = ModHelper.HasModData(Core.Id, TagKey)
                ? ReadExcluded(TagKey)
                : ReadExcludedCategoryTags();

            var original = rule.Reject;
            if (AreaFilters.MergeExclusions(rule, ReadExcluded(ItemKey), tags))
            {
                if (Rule.Parse(rule.Serialize()) != null) Storage.Save(counter, rule);
                else
                {
                    rule.Reject = original;
                    Core.Warn("The existing counter rule is too large to import legacy exclusions.");
                }
            }
            ModHelper.SetModDataBool(Core.Id, MigrationKey, true);
        }

        private static List<string> ReadExcludedCategoryTags()
        {
            var excluded = ReadExcluded(LegacyCategoryKey);
            return CategoryGroups.All.Where(g => excluded.Contains(g.NameKey)).SelectMany(g => g.Tags).ToList();
        }

        private static List<string> ReadExcluded(string key)
        {
            try
            {
                return Codec.ReadList(ModHelper.GetModData(Core.Id, key, ""))
                    .Where(entry => entry.Length > 2 && entry.StartsWith("4:", StringComparison.Ordinal))
                    .Select(entry => entry.Substring(2)).ToList();
            }
            catch (FormatException)
            {
                Core.Warn("Invalid legacy counter stocking preferences: " + key);
                return new List<string>();
            }
        }

    }
}

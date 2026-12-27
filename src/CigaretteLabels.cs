using System;
using System.Collections.Generic;

namespace SmartStash
{
    // A synchronous stocking pass must evaluate demand, detection, placement and price
    // under the same public label. Only successful moves keep the new label.
    internal sealed class CigaretteLabels : IDisposable
    {
        private readonly Dictionary<GameItem, Action> undo = new Dictionary<GameItem, Action>();
        private readonly bool enabled;
        internal CigaretteLabels(bool enabled, string faction)
        { this.enabled = enabled && faction == "FACTION_UPPER_LEVEL"; }

        internal bool CanRelabel(GameItem item)
        { return enabled && item.identifier == "packet_red_cigarette" && item.unitCount == 1 && !undo.ContainsKey(item); }

        internal void Preview(GameItem item)
        {
            if (!CanRelabel(item)) return;
            var feature = item.FindItemFeatureByCategory("CATEGORY_GENUINE_CIGARETTE");
            if (!Eligible(feature) || !LabelerHelper.IsEditableLabelFeature(feature)) return;
            var genuine = ItemConditionList.conditionLookup[feature.category].Find(c => c.identifier == "genuineCigarette");
            if (genuine == null || EmporiumEntry.Instance.FindItemByUniqueID(feature.parentItemUniqueId) != item) return;
            Apply(item, feature, genuine);
        }

        internal static bool Eligible(ItemFeature feature)
        {
            return feature != null && !feature.isDisabled && feature.useCondition &&
                feature.realCondition?.identifier == "counterfeitCigarette" &&
                feature.GetCurrentItemCondition()?.identifier == "counterfeitCigarette";
        }

        internal void Apply(GameItem item, ItemFeature feature, ItemCondition genuine)
        {
            var previous = feature.fakeCondition;
            bool exposed = feature.IsExposed();
            undo.Add(item, () =>
            {
                feature.fakeCondition = previous;
                feature.SetExposed(exposed);
            });
            // Same operation as LabelerElement. The native action updates value and luxury type.
            feature.fakeCondition = genuine;
            feature.SetExposed(false);
        }

        internal void Keep(GameItem item) { undo.Remove(item); }
        public void Dispose()
        {
            foreach (var restore in undo.Values)
            {
                try { restore(); }
                catch (Exception error) { Core.Warn("Cigarette label restore failed: " + error); }
            }
            undo.Clear();
        }
    }
}

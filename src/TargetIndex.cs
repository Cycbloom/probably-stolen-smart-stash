using System;
using System.Collections.Generic;

namespace SmartStash
{
    // Per-pass prefilter only. Always use the full policy for exclusions, machine
    // constraints, home rank and tie breaks. Keep original target order.
    internal sealed class TargetIndex
    {
        private readonly Dictionary<string, List<int>> ids = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<int>> tags = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        private readonly int[] marks;
        private int generation;

        internal TargetIndex(List<RouteTarget> targets)
        {
            marks = new int[targets.Count];
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                var positive = target.Rule.Positive;
                if (target.Fallback || positive.Not) { marks[i] = -1; continue; }
                if (positive.Kind == "any")
                {
                    foreach (var child in positive.Children)
                        if (!Add(child, i)) { marks[i] = -1; break; }
                }
                else if (!Add(positive, i)) marks[i] = -1;
            }
        }

        private bool Add(FilterNode node, int i)
        {
            if (node.Not || string.IsNullOrEmpty(node.Value)) return false;
            var map = node.Kind == "item" ? ids : node.Kind == "type" ? tags : null;
            if (map == null) return false;
            List<int> indices;
            if (!map.TryGetValue(node.Value, out indices)) map[node.Value] = indices = new List<int>();
            indices.Add(i);
            return true;
        }

        private void Mark(Dictionary<string, List<int>> map, string key)
        {
            List<int> indices;
            if (key == null || !map.TryGetValue(key, out indices)) return;
            foreach (int i in indices) if (marks[i] >= 0) marks[i] = generation;
        }

        internal void Mark(FilterFacts facts)
        {
            generation++;
            Mark(ids, facts.Id);
            if (tags.Count == 0) return;
            foreach (string tag in facts.Types) Mark(tags, tag);
            if (facts.Id == "metal_ingot") Mark(tags, "REFINED_MATERIAL");
        }

        internal bool Possible(int i) { return marks[i] < 0 || marks[i] == generation; }
    }
}

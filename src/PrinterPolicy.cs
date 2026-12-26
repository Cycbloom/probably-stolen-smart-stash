using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SmartStash
{
    internal sealed class PrinterIngredient
    {
        internal string ItemId;
        internal int BaseCount;
        internal bool CountedInUses;
    }

    internal struct BatchPick
    {
        internal RouteItem Item;
        internal int Count;
    }

    internal interface IBatchCheckSpace : IRouteSpace
    {
        int ExistingMaterial(RouteTarget target, string materialId, bool countedInUses);
        bool CanFitBatch(RouteTarget target, IList<BatchPick> picks);
    }

    internal interface IIngotPuritySpace : IBatchCheckSpace
    {
        IDictionary<string, int> ExistingIngots(RouteTarget target);
    }

    internal static class IngotPurityPolicy
    {
        internal const string MetalIngotId = "metal_ingot";
        internal const string VeryLow = "INGOT_PURITY_VERY_LOW";
        internal const string Low = "INGOT_PURITY_LOW";
        internal const string Fair = "INGOT_PURITY_FAIR";
        internal const string High = "INGOT_PURITY_HIGH";
        internal const string VeryHigh = "INGOT_PURITY_VERY_HIGH";
        internal const string Perfect = "INGOT_PURITY_PERFECT";

        internal const string FallbackDowngradeThenUpgrade = "downgrade_then_upgrade";
        internal const string FallbackDowngradeOnly = "downgrade_only";
        internal const string FallbackUpgradeThenDowngrade = "upgrade_then_downgrade";
        internal const string FallbackExactOnly = "exact_only";

        internal static readonly string[] OrderedTiers =
        {
            VeryLow, Low, Fair, High, VeryHigh, Perfect
        };

        internal static readonly string[] FallbackModes =
        {
            FallbackDowngradeThenUpgrade,
            FallbackDowngradeOnly,
            FallbackUpgradeThenDowngrade,
            FallbackExactOnly
        };

        internal static int LevelOf(string purityId)
        {
            switch (purityId)
            {
                case VeryLow: return 5;
                case Low: return 6;
                case Fair: return 7;
                case High: return 8;
                case VeryHigh: return 9;
                case Perfect: return 10;
                default: return 0;
            }
        }

        internal static string NormalizePurity(string purityId)
        {
            return LevelOf(purityId) > 0 ? purityId : "";
        }

        internal static string NormalizeFallback(string mode)
        {
            return Array.IndexOf(FallbackModes, mode) >= 0 ? mode : FallbackDowngradeThenUpgrade;
        }

        internal static string NextFallback(string mode)
        {
            int idx = Array.IndexOf(FallbackModes, NormalizeFallback(mode));
            return FallbackModes[(idx + 1) % FallbackModes.Length];
        }

        /// <summary>
        /// Returns preference rank (>= 0, lower is better) or -1 when excluded by the configured fallback policy.
        /// </summary>
        internal static int Rank(string itemPurity, string preferredPurity, string fallbackMode)
        {
            string target = NormalizePurity(preferredPurity);
            if (target.Length == 0) return 0;

            int targetLevel = LevelOf(target);
            int itemLevel = LevelOf(itemPurity);
            string mode = NormalizeFallback(fallbackMode);

            if (itemLevel == targetLevel) return 0;

            if (mode == FallbackExactOnly) return -1;

            if (mode == FallbackDowngradeOnly)
            {
                if (itemLevel <= 0 || itemLevel > targetLevel) return -1;
                return targetLevel - itemLevel;
            }

            if (mode == FallbackUpgradeThenDowngrade)
            {
                if (itemLevel <= 0) return 100;
                if (itemLevel > targetLevel) return itemLevel - targetLevel;
                return 10 + (targetLevel - itemLevel);
            }

            // Default: downgrade_then_upgrade ("退而求其次": step down first, use higher purity only if nothing lower remains).
            if (itemLevel <= 0) return 100;
            if (itemLevel < targetLevel) return targetLevel - itemLevel;
            return 10 + (itemLevel - targetLevel);
        }
    }

    internal sealed class PrinterConfig
    {
        internal const int MaxBatches = 20;
        internal const int MaxWeight = 20;

        internal bool RecipeMode = true;
        internal int Batches;
        internal string IngotPurity = "";
        internal string IngotFallback = IngotPurityPolicy.FallbackDowngradeThenUpgrade;
        internal Dictionary<string, Dictionary<string, int>> Ratios = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        internal Dictionary<string, Dictionary<string, int>> IngotMixes = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);

        internal PrinterConfig Clone()
        {
            var copy = new PrinterConfig
            {
                RecipeMode = RecipeMode,
                Batches = ClampInt(Batches, 0, MaxBatches),
                IngotPurity = IngotPurityPolicy.NormalizePurity(IngotPurity),
                IngotFallback = IngotPurityPolicy.NormalizeFallback(IngotFallback)
            };
            foreach (var recipe in Ratios)
                copy.Ratios[recipe.Key] = new Dictionary<string, int>(recipe.Value, StringComparer.Ordinal);
            foreach (var mix in IngotMixes)
                copy.IngotMixes[mix.Key] = new Dictionary<string, int>(mix.Value, StringComparer.Ordinal);
            return copy;
        }

        internal int GetIngotMix(string recipeKey, string purityId)
        {
            Dictionary<string, int> mix;
            int count;
            if (string.IsNullOrEmpty(recipeKey) || IngotPurityPolicy.LevelOf(purityId) <= 0 ||
                !IngotMixes.TryGetValue(recipeKey, out mix) || !mix.TryGetValue(purityId, out count))
                return 0;
            return ClampInt(count, 0, MaxWeight);
        }

        internal int TotalIngotMix(string recipeKey)
        {
            if (string.IsNullOrEmpty(recipeKey)) return 0;
            int sum = 0;
            for (int i = 0; i < IngotPurityPolicy.OrderedTiers.Length; i++)
                sum += GetIngotMix(recipeKey, IngotPurityPolicy.OrderedTiers[i]);
            return sum;
        }

        internal bool HasCustomMix(string recipeKey)
        {
            return TotalIngotMix(recipeKey) > 0;
        }

        internal bool HasAnyCustomMix()
        {
            foreach (var pair in IngotMixes)
                if (TotalIngotMix(pair.Key) > 0) return true;
            return false;
        }

        internal void SetIngotMix(string recipeKey, string purityId, int count, int maxTotal = MaxWeight)
        {
            if (string.IsNullOrEmpty(recipeKey) || IngotPurityPolicy.LevelOf(purityId) <= 0) return;
            int cap = ClampInt(maxTotal, 0, MaxWeight);
            int currentTier = GetIngotMix(recipeKey, purityId);
            int otherTotal = Math.Max(0, TotalIngotMix(recipeKey) - currentTier);
            int room = Math.Max(0, cap - otherTotal);
            int next = ClampInt(count, 0, room);

            Dictionary<string, int> mix;
            if (!IngotMixes.TryGetValue(recipeKey, out mix))
            {
                if (next <= 0) return;
                IngotMixes[recipeKey] = mix = new Dictionary<string, int>(StringComparer.Ordinal);
            }
            if (next <= 0) mix.Remove(purityId);
            else mix[purityId] = next;
            if (mix.Count == 0) IngotMixes.Remove(recipeKey);
        }

        internal void TrimIngotMix(string recipeKey, int maxTotal)
        {
            if (string.IsNullOrEmpty(recipeKey)) return;
            int cap = ClampInt(maxTotal, 0, MaxWeight);
            int total = TotalIngotMix(recipeKey);
            if (total <= cap) return;
            int excess = total - cap;
            for (int i = 0; i < IngotPurityPolicy.OrderedTiers.Length && excess > 0; i++)
            {
                string tier = IngotPurityPolicy.OrderedTiers[i];
                int cur = GetIngotMix(recipeKey, tier);
                if (cur <= 0) continue;
                int drop = Math.Min(cur, excess);
                SetIngotMix(recipeKey, tier, cur - drop, cap + excess);
                excess -= drop;
            }
        }

        internal void ClearIngotMix(string recipeKey)
        {
            if (!string.IsNullOrEmpty(recipeKey)) IngotMixes.Remove(recipeKey);
        }

        internal List<string> EffectiveIngotSlots(string recipeKey, int ingotWeight)
        {
            if (ingotWeight <= 0 || !HasCustomMix(recipeKey)) return null;
            var slots = new List<string>(ingotWeight);
            for (int i = IngotPurityPolicy.OrderedTiers.Length - 1; i >= 0 && slots.Count < ingotWeight; i--)
            {
                string tier = IngotPurityPolicy.OrderedTiers[i];
                int count = GetIngotMix(recipeKey, tier);
                for (int k = 0; k < count && slots.Count < ingotWeight; k++)
                    slots.Add(tier);
            }
            string remainderPurity = IngotPurityPolicy.NormalizePurity(IngotPurity);
            while (slots.Count < ingotWeight)
                slots.Add(remainderPurity);
            return slots;
        }

        internal int EffectiveWeight(string recipeKey, string itemId, int baseCount)
        {
            Dictionary<string, int> overrides;
            int custom;
            if (!string.IsNullOrEmpty(recipeKey) &&
                Ratios.TryGetValue(recipeKey, out overrides) &&
                overrides.TryGetValue(itemId, out custom))
            {
                return ClampInt(custom, 0, MaxWeight);
            }
            return Math.Max(0, baseCount);
        }

        internal void SetWeight(string recipeKey, string itemId, int weight)
        {
            if (string.IsNullOrEmpty(recipeKey) || string.IsNullOrEmpty(itemId)) return;
            Dictionary<string, int> overrides;
            if (!Ratios.TryGetValue(recipeKey, out overrides))
                Ratios[recipeKey] = overrides = new Dictionary<string, int>(StringComparer.Ordinal);
            overrides[itemId] = ClampInt(weight, 0, MaxWeight);
        }

        internal bool HasCustomRatio(string recipeKey, IList<PrinterIngredient> recipe)
        {
            Dictionary<string, int> overrides;
            if (string.IsNullOrEmpty(recipeKey) || recipe == null || !Ratios.TryGetValue(recipeKey, out overrides))
                return false;
            for (int i = 0; i < recipe.Count; i++)
            {
                PrinterIngredient ing = recipe[i];
                int custom;
                if (overrides.TryGetValue(ing.ItemId, out custom) && ClampInt(custom, 0, MaxWeight) != ing.BaseCount)
                    return true;
            }
            return false;
        }

        internal void ResetRecipe(string recipeKey)
        {
            if (!string.IsNullOrEmpty(recipeKey)) Ratios.Remove(recipeKey);
        }

        internal string Serialize()
        {
            var ratioTokens = EncodeNestedIntMap(Ratios, true);
            var mixTokens = EncodeNestedIntMap(IngotMixes, false);
            return string.Join("~", new[]
            {
                "v1",
                RecipeMode ? "1" : "0",
                ClampInt(Batches, 0, MaxBatches).ToString(CultureInfo.InvariantCulture),
                IngotPurityPolicy.NormalizePurity(IngotPurity),
                IngotPurityPolicy.NormalizeFallback(IngotFallback),
                string.Join(",", ratioTokens.ToArray()),
                string.Join(",", mixTokens.ToArray())
            });
        }

        private static List<string> EncodeNestedIntMap(Dictionary<string, Dictionary<string, int>> map, bool includeZero)
        {
            var tokens = new List<string>();
            foreach (var pair in map.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (pair.Value == null || pair.Value.Count == 0) continue;
                var items = pair.Value.OrderBy(k => k.Key, StringComparer.Ordinal)
                    .Where(k => includeZero || k.Value > 0)
                    .Select(k => Codec.Encode(k.Key) + ":" + ClampInt(k.Value, 0, MaxWeight).ToString(CultureInfo.InvariantCulture))
                    .ToArray();
                if (items.Length > 0) tokens.Add(Codec.Encode(pair.Key) + "|" + string.Join(";", items));
            }
            return tokens;
        }

        internal static PrinterConfig Parse(string raw)
        {
            var config = new PrinterConfig();
            if (string.IsNullOrEmpty(raw)) return config;
            string[] parts = raw.Split('~');
            if ((parts.Length != 6 && parts.Length != 7) || parts[0] != "v1") return config;
            try
            {
                config.RecipeMode = parts[1] != "0";
                int batches;
                if (int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out batches))
                    config.Batches = ClampInt(batches, 0, MaxBatches);
                config.IngotPurity = IngotPurityPolicy.NormalizePurity(parts[3]);
                config.IngotFallback = IngotPurityPolicy.NormalizeFallback(parts[4]);

                ParseNestedIntMap(parts[5], config.Ratios, id => !string.IsNullOrEmpty(id));
                if (parts.Length >= 7)
                    ParseNestedIntMap(parts[6], config.IngotMixes, id => IngotPurityPolicy.LevelOf(id) > 0);
            }
            catch (FormatException)
            {
                return new PrinterConfig();
            }
            return config;
        }

        private static void ParseNestedIntMap(string raw, Dictionary<string, Dictionary<string, int>> dest, Func<string, bool> validKey)
        {
            if (string.IsNullOrEmpty(raw)) return;
            foreach (string entry in raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int sep = entry.IndexOf('|');
                if (sep <= 0)
                {
                    int colonLimit = entry.IndexOf(':');
                    if (colonLimit <= 0) continue;
                    for (int k = 4; k < colonLimit; k += 4)
                    {
                        if (entry[k] == '=') { sep = k; break; }
                    }
                }
                if (sep <= 0) continue;
                string rKey = Codec.Decode(entry.Substring(0, sep));
                string body = entry.Substring(sep + 1);
                var dict = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (string itemTok in body.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    int colon = itemTok.IndexOf(':');
                    if (colon <= 0) continue;
                    string itemId = Codec.Decode(itemTok.Substring(0, colon));
                    int w;
                    if (validKey(itemId) &&
                        int.TryParse(itemTok.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out w))
                        dict[itemId] = ClampInt(w, 0, MaxWeight);
                }
                if (dict.Count > 0) dest[rKey] = dict;
            }
        }

        internal static int ClampInt(int value, int min, int max)
        {
            return value < min ? min : value > max ? max : value;
        }
    }

    internal static class PrinterPlanner
    {
        internal const string ReasonNoChip = "reason_printer_no_chip";
        internal const string ReasonRatio = "reason_printer_ratio";
        internal const string ReasonPurity = "reason_ingot_purity";

        private sealed class ActiveIngredient
        {
            internal PrinterIngredient Source;
            internal int Weight;
            internal int Existing;
            internal List<string> IngotSlots;
            internal List<CandidateEntry> Candidates = new List<CandidateEntry>();
        }

        private sealed class CandidateEntry
        {
            internal RouteItem Item;
            internal int Rank;
            internal int Order;
        }

        internal static bool HasPolicy(RouteTarget target)
        {
            if (target == null || !target.Printer || target.PrinterSpec == null) return false;
            return target.PrinterSpec.RecipeMode ||
                !string.IsNullOrEmpty(IngotPurityPolicy.NormalizePurity(target.PrinterSpec.IngotPurity)) ||
                target.PrinterSpec.HasAnyCustomMix();
        }

        internal static string ItemMaterialId(RouteItem item)
        {
            if (item == null || item.Facts == null) return "";
            return !string.IsNullOrEmpty(item.MaterialId) ? item.MaterialId : (item.Facts.Id ?? "");
        }

        internal static int UnitsForIngredient(RouteItem item, PrinterIngredient ing, int itemUnits = 1)
        {
            if (item == null || ing == null) return 0;
            if (ing.CountedInUses) return item.UsesRemaining > 0 ? item.UsesRemaining : itemUnits;
            if (item.IsCompacted) return item.MaterialUnits * itemUnits;
            return itemUnits;
        }

        internal static int ExistingUnits(IRouteSpace space, RouteTarget target, PrinterIngredient ing)
        {
            if (target == null || ing == null) return 0;
            var matSpace = space as IBatchCheckSpace;
            if (matSpace != null) return matSpace.ExistingMaterial(target, ing.ItemId, ing.CountedInUses);
            if (target.PrinterExistingMaterial != null) return target.PrinterExistingMaterial(ing.ItemId, ing.CountedInUses);
            return space == null ? 0 : space.Existing(target, ing.ItemId);
        }

        private static Dictionary<string, int> ReadExistingIngots(IRouteSpace space, RouteTarget target)
        {
            var puritySpace = space as IIngotPuritySpace;
            if (puritySpace != null)
            {
                IDictionary<string, int> map = puritySpace.ExistingIngots(target);
                return map == null ? new Dictionary<string, int>(StringComparer.Ordinal) : new Dictionary<string, int>(map, StringComparer.Ordinal);
            }
            if (target != null && target.PrinterExistingIngots != null)
            {
                Dictionary<string, int> map = target.PrinterExistingIngots();
                return map ?? new Dictionary<string, int>(StringComparer.Ordinal);
            }
            return null;
        }

        private static bool TryCheckBatchFit(IRouteSpace space, RouteTarget target, IList<BatchPick> picks)
        {
            var checker = space as IBatchCheckSpace;
            if (checker != null) return checker.CanFitBatch(target, picks);
            if (target != null && target.PrinterCanFitBatch != null) return target.PrinterCanFitBatch(picks);
            return true;
        }

        private static void EnsureItemsPrepared(List<RouteItem> items, List<RouteTarget> printerTargets)
        {
            Action<RouteItem> prep = null;
            for (int i = 0; i < printerTargets.Count; i++)
            {
                if (printerTargets[i].PrinterPrepareItem != null) { prep = printerTargets[i].PrinterPrepareItem; break; }
            }
            if (prep == null) return;
            for (int i = 0; i < items.Count; i++) prep(items[i]);
        }

        private static bool HasHigherSpecificityCompetitor(RouteItem item, RouteTarget current, List<RouteTarget> allProcessing)
        {
            if (allProcessing == null) return false;
            int ownSpec = AreaPolicy.Specificity(current.Rule.Positive, item.Facts);
            for (int i = 0; i < allProcessing.Count; i++)
            {
                RouteTarget other = allProcessing[i];
                if (other == current || other.Printer) continue;
                if (!AreaPolicy.Accepts(item, other)) continue;
                if (AreaPolicy.Specificity(other.Rule.Positive, item.Facts) > ownSpec) return true;
            }
            return false;
        }

        internal static IEnumerable<Receipt> SortProcessing(List<RouteItem> items, List<RouteTarget> processing, IRouteSpace space, StockOptions options)
        {
            if (processing == null || processing.Count == 0) yield break;

            bool anyPrinterPolicy = processing.Any(HasPolicy);
            if (!anyPrinterPolicy)
            {
                bool hasFurnace = processing.Any(a => a.Furnace);
                foreach (var item in FurnaceFlux.OrderForProcessing(items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)), hasFurnace))
                    foreach (var receipt in Routing.Run(new List<RouteItem> { item }, AreaPolicy.Destinations(item, processing, space), space, options, false))
                        yield return receipt;
                yield break;
            }

            // 1. Let furnace large flux settle on non-printer targets before printer runs consume shared storage space or items.
            var remainingTargets = processing.Where(t => !HasPolicy(t)).ToList();
            if (remainingTargets.Any(a => a.Furnace))
            {
                foreach (var flux in items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason) &&
                    i.Facts != null && FurnaceFlux.IsLarge(i.Facts.Id)).ToList())
                {
                    foreach (var receipt in Routing.Run(new List<RouteItem> { flux }, AreaPolicy.Destinations(flux, remainingTargets, space), space, options, false))
                        yield return receipt;
                }
            }

            // 2. Run policy-managed 3D printer targets first with exact purity ordering and bounded batch ratios.
            var printerTargets = processing.Where(HasPolicy)
                .OrderByDescending(t => AreaPolicy.Specificity(t.Rule.Positive, new FilterFacts()))
                .ThenBy(t => t.Key, StringComparer.Ordinal).ToList();
            EnsureItemsPrepared(items, printerTargets);

            foreach (RouteTarget printer in printerTargets)
            {
                foreach (var receipt in RunSinglePrinter(items, printer, processing, space))
                    yield return receipt;
            }

            // 3. Route remaining items to non-printer or unconfigured processing inputs (e.g., furnace, deconstructor, brewer).
            if (remainingTargets.Count > 0)
            {
                bool hasFurnace = remainingTargets.Any(a => a.Furnace);
                foreach (var item in FurnaceFlux.OrderForProcessing(items.Where(i => i.Remaining > 0 && string.IsNullOrEmpty(i.HoldReason)), hasFurnace))
                    foreach (var receipt in Routing.Run(new List<RouteItem> { item }, AreaPolicy.Destinations(item, remainingTargets, space), space, options, false))
                        yield return receipt;
            }
        }

        private static IEnumerable<Receipt> RunSinglePrinter(
            List<RouteItem> items,
            RouteTarget target,
            List<RouteTarget> allProcessing,
            IRouteSpace space)
        {
            PrinterConfig spec = target.PrinterSpec;
            var candidates = new List<CandidateEntry>();
            for (int i = 0; i < items.Count; i++)
            {
                RouteItem item = items[i];
                if (item.Remaining <= 0 || !string.IsNullOrEmpty(item.HoldReason)) continue;
                // Recipe mode selects exact material IDs below. Comparing only the printer's
                // optional area filter would let a broad machine category veto those picks.
                if (!spec.RecipeMode && HasHigherSpecificityCompetitor(item, target, allProcessing)) continue;

                string preReject = item.SourceKey == target.Key ? "reason_same_area" :
                    target.Rule.Negative.Matches(item.Facts) ? "reason_excluded" :
                    !AreaPolicy.Accepts(item, target) ? "reason_mismatch" : null;
                if (preReject != null)
                {
                    if (item.SourceKey == target.Key) item.HoldReason = "reason_sorted";
                    yield return new Receipt { Item = item, Target = target, Reason = preReject };
                    continue;
                }
                candidates.Add(new CandidateEntry { Item = item, Order = i });
            }

            if (candidates.Count == 0) yield break;

            if (!spec.RecipeMode)
            {
                foreach (var receipt in RunLegacyWithPurity(candidates, target, spec, space))
                    yield return receipt;
                yield break;
            }

            IList<PrinterIngredient> recipe = target.PrinterRecipe;
            if (recipe == null || recipe.Count == 0)
            {
                foreach (var c in candidates)
                    yield return new Receipt { Item = c.Item, Target = target, Reason = ReasonNoChip };
                yield break;
            }

            var active = new List<ActiveIngredient>();
            var activeById = new Dictionary<string, ActiveIngredient>(StringComparer.Ordinal);
            for (int i = 0; i < recipe.Count; i++)
            {
                PrinterIngredient ing = recipe[i];
                int weight = spec.EffectiveWeight(target.PrinterRecipeKey, ing.ItemId, ing.BaseCount);
                if (weight <= 0) continue;
                List<string> ingotSlots = ing.ItemId == IngotPurityPolicy.MetalIngotId
                    ? spec.EffectiveIngotSlots(target.PrinterRecipeKey, weight)
                    : null;
                var entry = new ActiveIngredient
                {
                    Source = ing,
                    Weight = weight,
                    Existing = ExistingUnits(space, target, ing),
                    IngotSlots = ingotSlots
                };
                active.Add(entry);
                activeById[ing.ItemId] = entry;
            }

            if (active.Count == 0)
            {
                foreach (var c in candidates)
                    yield return new Receipt { Item = c.Item, Target = target, Reason = ReasonRatio };
                yield break;
            }

            foreach (CandidateEntry entry in candidates)
            {
                string matId = ItemMaterialId(entry.Item);
                ActiveIngredient bucket;
                if (!activeById.TryGetValue(matId, out bucket))
                {
                    yield return new Receipt { Item = entry.Item, Target = target, Reason = ReasonRatio };
                    continue;
                }
                if (matId == IngotPurityPolicy.MetalIngotId)
                {
                    if (bucket.IngotSlots != null)
                    {
                        bool anyEligible = false;
                        for (int s = 0; s < bucket.IngotSlots.Count; s++)
                        {
                            if (IngotPurityPolicy.Rank(entry.Item.IngotPurity, bucket.IngotSlots[s], spec.IngotFallback) >= 0)
                            {
                                anyEligible = true;
                                break;
                            }
                        }
                        if (!anyEligible)
                        {
                            yield return new Receipt { Item = entry.Item, Target = target, Reason = ReasonPurity };
                            continue;
                        }
                        entry.Rank = -IngotPurityPolicy.LevelOf(entry.Item.IngotPurity);
                    }
                    else
                    {
                        int rank = IngotPurityPolicy.Rank(entry.Item.IngotPurity, spec.IngotPurity, spec.IngotFallback);
                        if (rank < 0)
                        {
                            yield return new Receipt { Item = entry.Item, Target = target, Reason = ReasonPurity };
                            continue;
                        }
                        entry.Rank = rank;
                    }
                }
                bucket.Candidates.Add(entry);
            }

            foreach (ActiveIngredient bucket in active)
            {
                bucket.Candidates.Sort((a, b) =>
                {
                    int cmp = a.Rank.CompareTo(b.Rank);
                    if (cmp != 0) return cmp;
                    if (bucket.Source.ItemId == IngotPurityPolicy.MetalIngotId)
                    {
                        int disc = b.Item.IngotDiscovered.CompareTo(a.Item.IngotDiscovered);
                        if (disc != 0) return disc;
                    }
                    int compact = a.Item.IsCompacted.CompareTo(b.Item.IsCompacted);
                    return compact != 0 ? compact : a.Order.CompareTo(b.Order);
                });
            }

            Dictionary<string, int> liveIngotCounts = ReadExistingIngots(space, target);
            bool hasIngotQuery = liveIngotCounts != null;
            if (liveIngotCounts == null) liveIngotCounts = new Dictionary<string, int>(StringComparer.Ordinal);

            int maxBatches = spec.Batches;
            if (maxBatches <= 0)
            {
                maxBatches = int.MaxValue;
                foreach (ActiveIngredient bucket in active)
                {
                    int availableUnits = bucket.Existing;
                    foreach (CandidateEntry c in bucket.Candidates)
                        availableUnits += UnitsForIngredient(c.Item, bucket.Source, c.Item.Remaining);
                    int possible = availableUnits / bucket.Weight;
                    if (possible < maxBatches) maxBatches = possible;
                }
            }

            bool autoBalance = spec.Batches <= 0;
            for (int batch = 1; batch <= maxBatches; batch++)
            {
                var picks = new List<BatchPick>();
                var addedUnitsByBucket = new Dictionary<ActiveIngredient, int>();
                bool complete = true;

                foreach (ActiveIngredient bucket in active)
                {
                    int targetTotal = batch * bucket.Weight;
                    int missing = Math.Max(0, targetTotal - bucket.Existing);
                    if (missing == 0) continue;

                    int gathered = 0;
                    if (bucket.IngotSlots != null)
                    {
                        gathered = PickMixedIngots(bucket, spec, liveIngotCounts, batch, missing, picks);
                    }
                    else
                    {
                        foreach (CandidateEntry c in bucket.Candidates)
                        {
                            if (c.Item.Remaining <= 0 || gathered >= missing) continue;
                            if (bucket.Source.CountedInUses)
                            {
                                int addUses = Math.Max(1, c.Item.UsesRemaining);
                                picks.Add(new BatchPick { Item = c.Item, Count = 1 });
                                gathered += addUses;
                            }
                            else if (c.Item.IsCompacted)
                            {
                                int unitVal = c.Item.MaterialUnits;
                                if (unitVal > 0 && gathered + unitVal <= missing)
                                {
                                    picks.Add(new BatchPick { Item = c.Item, Count = 1 });
                                    gathered += unitVal;
                                }
                            }
                            else
                            {
                                int take = Math.Min(c.Item.Remaining, missing - gathered);
                                if (take > 0)
                                {
                                    picks.Add(new BatchPick { Item = c.Item, Count = take });
                                    gathered += take;
                                }
                            }
                        }
                    }

                    addedUnitsByBucket[bucket] = gathered;
                    if (gathered < missing) complete = false;
                }

                if (picks.Count == 0)
                {
                    if (autoBalance) break;
                    continue;
                }
                if (autoBalance && !complete) break;
                if (autoBalance && !TryCheckBatchFit(space, target, picks)) break;

                bool batchFailed = false;
                foreach (BatchPick pick in picks)
                {
                    int remainingToMove = Math.Min(pick.Count, pick.Item.Remaining);
                    while (remainingToMove > 0)
                    {
                        Placement p = space.Put(pick.Item, target, remainingToMove);
                        int moved = Math.Max(0, Math.Min(remainingToMove, p.Amount));
                        pick.Item.Remaining -= moved;
                        remainingToMove -= moved;
                        if (moved > 0 && !hasIngotQuery && ItemMaterialId(pick.Item) == IngotPurityPolicy.MetalIngotId)
                        {
                            string pKey = pick.Item.IngotPurity ?? "";
                            int cur;
                            liveIngotCounts.TryGetValue(pKey, out cur);
                            liveIngotCounts[pKey] = cur + moved;
                        }
                        yield return new Receipt { Item = pick.Item, Target = target, Moved = moved, Reason = moved > 0 ? "reason_placed" : p.Reason };
                        if (moved == 0) { batchFailed = true; break; }
                    }
                    if (batchFailed && autoBalance) break;
                }

                foreach (ActiveIngredient bucket in active)
                    bucket.Existing = ExistingUnits(space, target, bucket.Source);
                if (hasIngotQuery)
                    liveIngotCounts = ReadExistingIngots(space, target) ?? new Dictionary<string, int>(StringComparer.Ordinal);

                if (batchFailed) break;
            }

            foreach (ActiveIngredient bucket in active)
            {
                foreach (CandidateEntry c in bucket.Candidates)
                {
                    if (c.Item.Remaining > 0)
                        yield return new Receipt { Item = c.Item, Target = target, Reason = ReasonRatio };
                }
            }
        }

        private static int PickMixedIngots(
            ActiveIngredient bucket,
            PrinterConfig spec,
            Dictionary<string, int> existingIngots,
            int batch,
            int missing,
            List<BatchPick> picks)
        {
            var desiredCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < bucket.IngotSlots.Count; i++)
            {
                string slot = bucket.IngotSlots[i];
                if (string.IsNullOrEmpty(slot)) continue;
                int cur;
                desiredCounts.TryGetValue(slot, out cur);
                desiredCounts[slot] = cur + batch;
            }

            var neededSlots = new List<string>(missing);
            for (int i = IngotPurityPolicy.OrderedTiers.Length - 1; i >= 0 && neededSlots.Count < missing; i--)
            {
                string tier = IngotPurityPolicy.OrderedTiers[i];
                int want;
                if (!desiredCounts.TryGetValue(tier, out want) || want <= 0) continue;
                int have = 0;
                if (existingIngots != null) existingIngots.TryGetValue(tier, out have);
                int unmet = Math.Max(0, want - have);
                for (int k = 0; k < unmet && neededSlots.Count < missing; k++)
                    neededSlots.Add(tier);
            }
            string fallbackTier = IngotPurityPolicy.NormalizePurity(spec.IngotPurity);
            while (neededSlots.Count < missing)
                neededSlots.Add(fallbackTier);

            var plannedUse = new Dictionary<CandidateEntry, int>();
            var chosen = new CandidateEntry[neededSlots.Count];

            for (int s = 0; s < neededSlots.Count; s++)
            {
                CandidateEntry match = FindBestMixedCandidate(bucket.Candidates, plannedUse, neededSlots[s], spec.IngotFallback, true);
                if (match != null)
                {
                    chosen[s] = match;
                    int u;
                    plannedUse.TryGetValue(match, out u);
                    plannedUse[match] = u + 1;
                }
            }

            for (int s = 0; s < neededSlots.Count; s++)
            {
                if (chosen[s] != null) continue;
                CandidateEntry match = FindBestMixedCandidate(bucket.Candidates, plannedUse, neededSlots[s], spec.IngotFallback, false);
                if (match != null)
                {
                    chosen[s] = match;
                    int u;
                    plannedUse.TryGetValue(match, out u);
                    plannedUse[match] = u + 1;
                }
            }

            int gathered = 0;
            var countsByItem = new Dictionary<CandidateEntry, int>();
            var orderedItems = new List<CandidateEntry>();
            for (int s = 0; s < chosen.Length; s++)
            {
                CandidateEntry c = chosen[s];
                if (c == null) continue;
                if (!countsByItem.ContainsKey(c)) orderedItems.Add(c);
                int cur;
                countsByItem.TryGetValue(c, out cur);
                countsByItem[c] = cur + 1;
                gathered++;
            }
            for (int i = 0; i < orderedItems.Count; i++)
                picks.Add(new BatchPick { Item = orderedItems[i].Item, Count = countsByItem[orderedItems[i]] });

            return gathered;
        }

        private static CandidateEntry FindBestMixedCandidate(
            List<CandidateEntry> candidates,
            Dictionary<CandidateEntry, int> plannedUse,
            string desiredPurity,
            string fallbackMode,
            bool exactOnlyPass)
        {
            CandidateEntry best = null;
            int bestRank = int.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateEntry c = candidates[i];
                int used;
                plannedUse.TryGetValue(c, out used);
                if (c.Item.Remaining - used <= 0 || c.Item.IsCompacted) continue;

                int rank = IngotPurityPolicy.Rank(c.Item.IngotPurity, desiredPurity, fallbackMode);
                if (rank < 0) continue;
                if (exactOnlyPass && rank != 0) continue;

                if (best == null ||
                    rank < bestRank ||
                    (rank == bestRank && c.Item.IngotDiscovered && !best.Item.IngotDiscovered) ||
                    (rank == bestRank && c.Item.IngotDiscovered == best.Item.IngotDiscovered && c.Order < best.Order))
                {
                    best = c;
                    bestRank = rank;
                }
            }
            return best;
        }

        private static IEnumerable<Receipt> RunLegacyWithPurity(
            List<CandidateEntry> candidates,
            RouteTarget target,
            PrinterConfig spec,
            IRouteSpace space)
        {
            var eligible = new List<CandidateEntry>();
            foreach (CandidateEntry entry in candidates)
            {
                if (ItemMaterialId(entry.Item) == IngotPurityPolicy.MetalIngotId)
                {
                    int rank = IngotPurityPolicy.Rank(entry.Item.IngotPurity, spec.IngotPurity, spec.IngotFallback);
                    if (rank < 0)
                    {
                        yield return new Receipt { Item = entry.Item, Target = target, Reason = ReasonPurity };
                        continue;
                    }
                    entry.Rank = rank;
                }
                eligible.Add(entry);
            }

            eligible.Sort((a, b) =>
            {
                int cmp = a.Rank.CompareTo(b.Rank);
                if (cmp != 0) return cmp;
                if (ItemMaterialId(a.Item) == IngotPurityPolicy.MetalIngotId &&
                    ItemMaterialId(b.Item) == IngotPurityPolicy.MetalIngotId)
                {
                    int disc = b.Item.IngotDiscovered.CompareTo(a.Item.IngotDiscovered);
                    if (disc != 0) return disc;
                }
                return a.Order.CompareTo(b.Order);
            });

            foreach (CandidateEntry entry in eligible)
            {
                while (entry.Item.Remaining > 0)
                {
                    Placement p = space.Put(entry.Item, target, entry.Item.Remaining);
                    int moved = Math.Max(0, Math.Min(entry.Item.Remaining, p.Amount));
                    entry.Item.Remaining -= moved;
                    yield return new Receipt { Item = entry.Item, Target = target, Moved = moved, Reason = moved > 0 ? "reason_placed" : p.Reason };
                    if (moved == 0) break;
                }
            }
        }
    }
}

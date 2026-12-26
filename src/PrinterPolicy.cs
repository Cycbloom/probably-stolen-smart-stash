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
            return copy;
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
            var ratioTokens = new List<string>();
            foreach (var pair in Ratios.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (pair.Value == null || pair.Value.Count == 0) continue;
                var items = pair.Value.OrderBy(k => k.Key, StringComparer.Ordinal)
                    .Select(k => Codec.Encode(k.Key) + ":" + ClampInt(k.Value, 0, MaxWeight).ToString(CultureInfo.InvariantCulture))
                    .ToArray();
                ratioTokens.Add(Codec.Encode(pair.Key) + "=" + string.Join(";", items));
            }
            return string.Join("~", new[]
            {
                "v1",
                RecipeMode ? "1" : "0",
                ClampInt(Batches, 0, MaxBatches).ToString(CultureInfo.InvariantCulture),
                IngotPurityPolicy.NormalizePurity(IngotPurity),
                IngotPurityPolicy.NormalizeFallback(IngotFallback),
                string.Join(",", ratioTokens.ToArray())
            });
        }

        internal static PrinterConfig Parse(string raw)
        {
            var config = new PrinterConfig();
            if (string.IsNullOrEmpty(raw)) return config;
            string[] parts = raw.Split('~');
            if (parts.Length != 6 || parts[0] != "v1") return config;
            try
            {
                config.RecipeMode = parts[1] != "0";
                int batches;
                if (int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out batches))
                    config.Batches = ClampInt(batches, 0, MaxBatches);
                config.IngotPurity = IngotPurityPolicy.NormalizePurity(parts[3]);
                config.IngotFallback = IngotPurityPolicy.NormalizeFallback(parts[4]);

                if (!string.IsNullOrEmpty(parts[5]))
                {
                    foreach (string entry in parts[5].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        int eq = entry.IndexOf('=');
                        if (eq <= 0) continue;
                        string rKey = Codec.Decode(entry.Substring(0, eq));
                        string body = entry.Substring(eq + 1);
                        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (string itemTok in body.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            int colon = itemTok.IndexOf(':');
                            if (colon <= 0) continue;
                            string itemId = Codec.Decode(itemTok.Substring(0, colon));
                            int w;
                            if (!string.IsNullOrEmpty(itemId) &&
                                int.TryParse(itemTok.Substring(colon + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out w))
                                dict[itemId] = ClampInt(w, 0, MaxWeight);
                        }
                        if (dict.Count > 0) config.Ratios[rKey] = dict;
                    }
                }
            }
            catch (FormatException)
            {
                return new PrinterConfig();
            }
            return config;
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
            return target.PrinterSpec.RecipeMode || !string.IsNullOrEmpty(IngotPurityPolicy.NormalizePurity(target.PrinterSpec.IngotPurity));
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
                if (HasHigherSpecificityCompetitor(item, target, allProcessing)) continue;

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
                var entry = new ActiveIngredient
                {
                    Source = ing,
                    Weight = weight,
                    Existing = ExistingUnits(space, target, ing)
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
                    int rank = IngotPurityPolicy.Rank(entry.Item.IngotPurity, spec.IngotPurity, spec.IngotFallback);
                    if (rank < 0)
                    {
                        yield return new Receipt { Item = entry.Item, Target = target, Reason = ReasonPurity };
                        continue;
                    }
                    entry.Rank = rank;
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
                        yield return new Receipt { Item = pick.Item, Target = target, Moved = moved, Reason = moved > 0 ? "reason_placed" : p.Reason };
                        if (moved == 0) { batchFailed = true; break; }
                    }
                    if (batchFailed && autoBalance) break;
                }

                foreach (ActiveIngredient bucket in active)
                    bucket.Existing = ExistingUnits(space, target, bucket.Source);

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

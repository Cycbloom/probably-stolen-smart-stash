namespace SmartStash
{
    // Saved action choices override presets, independently of category and legacy in/out flags.
    internal sealed class AreaAccess
    {
        internal bool Insert, Remove;
        internal string Serialize() { return "v1~" + (Insert ? "1" : "0") + "~" + (Remove ? "1" : "0"); }
        internal static AreaAccess Parse(string raw)
        {
            var p = (raw ?? "").Split('~');
            if (p.Length != 3 || p[0] != "v1" || (p[1] != "0" && p[1] != "1") || (p[2] != "0" && p[2] != "1")) return new AreaAccess();
            return new AreaAccess { Insert = p[1] == "1", Remove = p[2] == "1" };
        }
        internal static AreaAccess Initial(bool smartFridge, bool vending, bool output, bool openedSupplyCrate = false)
        { return new AreaAccess { Insert = smartFridge || vending, Remove = !vending && (smartFridge || output || openedSupplyCrate) }; }
        internal static AreaAccess Resolve(string saved, AreaAccess preset)
        {
            if (saved != null) return Parse(saved);
            return new AreaAccess { Insert = preset != null && preset.Insert, Remove = preset != null && preset.Remove };
        }
        internal string Label { get { return Insert ? (Remove ? Loc.Get("access_both") : Loc.Get("access_put_only")) : Remove ? Loc.Get("access_take_only") : Loc.Get("access_off"); } }
    }
}

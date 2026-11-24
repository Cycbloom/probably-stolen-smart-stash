namespace SmartStash
{
    // Explicit user permissions, independent of category filters and legacy in/out flags.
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
        internal string Label { get { return Insert ? (Remove ? "允许放入、拿出" : "只允许放入") : Remove ? "只允许拿出" : "未参与归仓"; } }
    }
}

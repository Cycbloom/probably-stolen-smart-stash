using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace SmartStash
{
    internal static class Codec
    {
        internal static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? "")); }
        internal static string Decode(string value) { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }
        internal static string List(IEnumerable<string> values) { return string.Join(",", values.Select(Encode).ToArray()); }
        internal static List<string> ReadList(string value)
        { return (value ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(Decode).Distinct().ToList(); }
    }
    internal sealed class FilterFacts
    {
        internal string Id = "", Name = "", Text = "";
        internal List<string> Types = new List<string>();
    }
    internal sealed class FilterNode
    {
        // any / all groups, type, exact item ID, exact display name, full-text substring.
        internal string Kind = "any", Value = "";
        internal bool Not;
        internal List<FilterNode> Children = new List<FilterNode>();
        internal bool Group { get { return Kind == "any" || Kind == "all"; } }
        // New picks use the item identifier. Existing name and text rules retain their matching semantics.
        internal bool AddItem(string id)
        {
            if (string.IsNullOrEmpty(id) || Children.Any(child => child.Kind == "item" && child.Value == id))
                return false;
            Children.Add(new FilterNode { Kind = "item", Value = id });
            return true;
        }
        internal bool Matches(FilterFacts f)
        {
            bool result;
            if (Group)
            {
                result = Kind == "all";
                foreach (var child in Children)
                    if (child.Matches(f) != result) { result = !result; break; }
            }
            else if (string.IsNullOrEmpty(Value)) result = false;
            else if (Kind == "type") result = f.Types.Contains(Value) ||
                (Value == "REFINED_MATERIAL" && f.Id == "metal_ingot");
            else if (Kind == "item") result = string.Equals(f.Id, Value, StringComparison.Ordinal);
            else if (Kind == "name") result = string.Equals(f.Name, Value, StringComparison.Ordinal);
            else result = (f.Text ?? "").IndexOf(Value, StringComparison.OrdinalIgnoreCase) >= 0;
            return Not ? !result : result;
        }
        internal bool Uses(string kind)
        {
            if (!Group) return Kind == kind;
            foreach (var child in Children) if (child.Uses(kind)) return true;
            return false;
        }
        internal string Serialize()
        {
            return Kind + (Not ? "!" : "") + ":" + (Group ? Codec.List(Children.Select(c => c.Serialize())) : Codec.Encode(Value));
        }
        internal static FilterNode Parse(string raw) { int count = 0; return Parse(raw, 0, ref count); }
        private static FilterNode Parse(string raw, int depth, ref int count)
        {
            if (depth > 12 || ++count > 256 || raw == null || raw.Length > 65536) throw new FormatException("筛选条件过深或损坏。");
            int colon = raw.IndexOf(':');
            if (colon < 0) throw new FormatException("筛选条件格式错误。");
            string kind = raw.Substring(0, colon);
            bool not = kind.EndsWith("!", StringComparison.Ordinal);
            if (not) kind = kind.Substring(0, kind.Length - 1);
            if (!new[] { "any", "all", "type", "item", "name", "text" }.Contains(kind)) throw new FormatException("未知条件。");
            var result = new FilterNode { Kind = kind, Not = not };
            string data = raw.Substring(colon + 1);
            if (result.Group)
                foreach (string child in Codec.ReadList(data)) result.Children.Add(Parse(child, depth + 1, ref count));
            else result.Value = Codec.Decode(data);
            return result;
        }
        internal static FilterNode Legacy(List<string> types, List<string> keywords, bool allText, bool or, bool empty)
        {
            var root = new FilterNode { Kind = or ? "any" : "all" };
            if (types.Count > 0) root.Children.Add(new FilterNode { Kind = "any", Children = types.Select(t => new FilterNode { Kind = "type", Value = t }).ToList() });
            if (keywords.Count > 0) root.Children.Add(new FilterNode { Kind = "any", Children = keywords.Select(k => new FilterNode { Kind = allText ? "text" : "name", Value = k }).ToList() });
            if (root.Children.Count == 0) root.Kind = empty ? "all" : "any";
            return root;
        }
    }
}

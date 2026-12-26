using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SmartStash
{
    [HarmonyPatch(typeof(TreeNodeRender), nameof(TreeNodeRender.OnPointerClick))]
    internal static class ItemPickInput
    {
        private static readonly List<RaycastResult> Hits = new List<RaycastResult>();

        [HarmonyPrefix]
        private static void BeforeClick(PointerEventData __0)
        {
            if (!Editor.Picking || __0 == null || __0.button != PointerEventData.InputButton.Left) return;

            var item = ClickTarget(ElementAt(__0.pointerPressRaycast.gameObject), ElementAt(__0.pointerCurrentRaycast.gameObject));
            if (item != null) Editor.QueuePick(item, __0.position);
        }

        // A left click must begin and end on the same exposed item.
        internal static GameItem ClickTarget(PixelElement pressed, PixelElement released)
        {
            return ReferenceEquals(pressed, released) ? pressed as GameItem : null;
        }

        internal static GameItem HoveredItem(Vector2 position)
        {
            var events = EventSystem.current;
            if (events == null) return null;

            Hits.Clear();
            events.RaycastAll(new PointerEventData(events) { position = position }, Hits);
            // Controls may have no TreeNodeRender. Never look past the first hit.
            GameItem item = Hits.Count == 0 ? null : ElementAt(Hits[0].gameObject) as GameItem;
            Hits.Clear();
            return item;
        }

        private static PixelElement ElementAt(GameObject target)
        {
            var node = target == null ? null : target.GetComponent<TreeNodeRender>();
            return node == null ? null : node.FindParentElement();
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using MCPForUnity.Editor.Helpers.Internals;
using UnityEngine;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Tools.UiDebug
{
    /// <summary>The boxes of a live screen, and what a layout rarely means to do with them.</summary>
    internal static class UiLayout
    {
        // Under this a rounding is told as a defect.
        private const float Slack = 1f;

        internal sealed class Box
        {
            internal VisualElement Element;
            internal Box Parent;
            internal int Order, Level;
            /// <summary>Where it stands, and what the clips above let through, in the panel.</summary>
            internal Rect World, Seen;
            internal Rect Text;

            internal bool Shows => Seen.width > 0.5f && Seen.height > 0.5f;

            /// <summary>Placed by its parent among its neighbours: laid over them on purpose otherwise.</summary>
            internal bool InFlow
            {
                get
                {
                    var style = Element.resolvedStyle;
                    return style.position != Position.Absolute && style.translate == Vector3.zero && style.scale.value == Vector3.one && style.rotate.angle.value == 0f;
                }
            }

            internal bool Pictured => Element is Image || HasPicture(Element.resolvedStyle.backgroundImage);
            internal bool Opaque => Pictured || Element.generateVisualContent != null || Element.resolvedStyle.backgroundColor.a > 0.9f;

            internal bool Within(Box other)
            {
                for (var box = this; box != null; box = box.Parent)
                    if (box == other)
                        return true;
                return false;
            }
        }

        internal sealed class Problem
        {
            internal string Kind, Message;
            internal Box Box;
            internal Rect At;
        }

        private static bool HasPicture(Background picture) => picture.texture != null || picture.sprite != null || picture.renderTexture != null || picture.vectorImage != null;

        /// <summary>Every displayed element, parents before children.</summary>
        internal static List<Box> Boxes(VisualElement root)
        {
            var boxes = new List<Box>();
            void Walk(VisualElement element, Box parent, int level, Rect clip)
            {
                if (element is UiLayoutView || element.resolvedStyle.display == DisplayStyle.None)
                    return;
                if (element.resolvedStyle.visibility == Visibility.Visible)
                {
                    var world = element.worldBound;
                    parent = new Box { Element = element, Parent = parent, Order = boxes.Count, Level = level++, World = world, Seen = Shared(world, clip), Text = Written(element) };
                    boxes.Add(parent);
                }
                if (UiStyleApi.Clips(element))
                    clip = Shared(clip, element.worldBound);
                for (int i = 0; i < element.hierarchy.childCount; i++)
                    Walk(element.hierarchy[i], parent, level, clip);
            }
            Walk(root, null, 0, root.panel.visualTree.worldBound);
            return boxes;
        }

        internal static List<Problem> Problems(List<Box> boxes)
        {
            var found = new List<Problem>();
            foreach (var family in boxes.Where(x => x.Parent != null && x.InFlow && x.Shows && !Built(x)).GroupBy(x => x.Parent))
            {
                var siblings = family.ToList();
                for (int i = 0; i < siblings.Count; i++)
                    for (int j = i + 1; j < siblings.Count; j++)
                        if (Overlap(siblings[i].Seen, siblings[j].Seen, out var both))
                            found.Add(new Problem { Kind = "overlap", Box = siblings[j], At = both, Message = $"covers {both.width:0} x {both.height:0} of {UiFinder.Label(siblings[i].Element)}" });
            }
            var texts = boxes.Where(x => x.Text.width > 0f && x.Shows).ToList();
            for (int i = 0; i < texts.Count; i++)
                for (int j = i + 1; j < texts.Count; j++)
                    if (!texts[j].Within(texts[i]) && Overlap(Shared(texts[i].Text, texts[i].Seen), Shared(texts[j].Text, texts[j].Seen), out var both) && !Covered(boxes, texts[i], texts[j], both))
                        found.Add(new Problem { Kind = "text-over-text", Box = texts[j], At = both, Message = $"is written over {UiFinder.Label(texts[i].Element)}" });
            foreach (var box in boxes.Where(x => x.Parent != null && !Built(x)))
            {
                string sides = box.InFlow ? Outside(box.World, box.Parent.World) : "";
                if (sides.Length > 0)
                    found.Add(new Problem { Kind = "outside", Box = box, At = box.World, Message = $"goes past {UiFinder.Label(box.Parent.Element)}: {sides}{(UiStyleApi.Clips(box.Parent.Element) ? " (cut)" : "")}" });
                if ((box.World.width < 0.5f || box.World.height < 0.5f) && Holds(box.Element))
                    found.Add(new Problem { Kind = "no-size", Box = box, At = box.World, Message = $"has no size ({box.World.width:0} x {box.World.height:0}) but holds something" });
            }
            return found;
        }

        // The parts a control of Unity's is made of are nobody's to correct.
        private static bool Built(Box box) => box.Element.name != null && box.Element.name.StartsWith("unity-", System.StringComparison.Ordinal);

        // A popup or a card stands between them: the first text is hidden, not written over.
        private static bool Covered(List<Box> boxes, Box under, Box over, Rect at) => boxes.Any(x => x.Order > under.Order && x.Order <= over.Order && x.Opaque &&
            x.Seen.xMin <= at.xMin && x.Seen.yMin <= at.yMin && x.Seen.xMax >= at.xMax && x.Seen.yMax >= at.yMax);

        private static bool Holds(VisualElement element)
        {
            if (element is TextElement words && !string.IsNullOrEmpty(words.text))
                return true;
            for (int i = 0; i < element.hierarchy.childCount; i++)
                if (element.hierarchy[i].resolvedStyle.display != DisplayStyle.None && element.hierarchy[i].layout.width > 0.5f && element.hierarchy[i].layout.height > 0.5f)
                    return true;
            return false;
        }

        private static string Outside(Rect a, Rect b)
        {
            if (b.width < 0.5f || b.height < 0.5f)
                return "";
            var sides = new[] { ("left", b.xMin - a.xMin), ("top", b.yMin - a.yMin), ("right", a.xMax - b.xMax), ("bottom", a.yMax - b.yMax) };
            return string.Join(", ", sides.Where(x => x.Item2 > Slack).Select(x => $"{x.Item2:0} {x.Item1}"));
        }

        /// <summary>What a text covers, not its whole box.</summary>
        private static Rect Written(VisualElement element)
        {
            if (!(element is TextElement words) || string.IsNullOrWhiteSpace(words.text) || words.resolvedStyle.color.a < 0.01f)
                return Rect.zero;
            var room = words.contentRect;
            if (!(room.width > 0f && room.height > 0f))
                return Rect.zero;
            var size = words.MeasureTextSize(words.text, room.width, VisualElement.MeasureMode.AtMost, 0f, VisualElement.MeasureMode.Undefined);
            size = Vector2.Min(size, room.size);
            int anchor = (int)words.resolvedStyle.unityTextAlign;
            var at = new Vector2(room.x + (room.width - size.x) * (anchor % 3) / 2f, room.y + (room.height - size.y) * (anchor / 3) / 2f);
            return words.LocalToWorld(new Rect(at, size));
        }

        private static bool Overlap(Rect a, Rect b, out Rect both)
        {
            both = Shared(a, b);
            return both.width > Slack && both.height > Slack;
        }

        private static Rect Shared(Rect a, Rect b)
        {
            float left = Mathf.Max(a.xMin, b.xMin), top = Mathf.Max(a.yMin, b.yMin), right = Mathf.Min(a.xMax, b.xMax), bottom = Mathf.Min(a.yMax, b.yMax);
            return right > left && bottom > top ? Rect.MinMaxRect(left, top, right, bottom) : Rect.zero;
        }
    }
}

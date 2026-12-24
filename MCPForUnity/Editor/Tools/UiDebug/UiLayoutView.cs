using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Tools.UiDebug
{
    /// <summary>Drawn over a live panel until it is taken away: its boxes, in colours that say how they are laid out. It takes no press.</summary>
    internal sealed class UiLayoutView : VisualElement
    {
        internal static readonly string[] Views = { "wireframe", "levels", "kinds", "spacing", "overlaps" };
        private const long RefreshMs = 250;
        private const float Line = 1f;

        private static readonly Color32[] Palette =
        {
            new Color32(0x4C, 0x78, 0xA8, 255), new Color32(0xF5, 0x85, 0x18, 255), new Color32(0x54, 0xA2, 0x4B, 255), new Color32(0xE4, 0x57, 0x56, 255),
            new Color32(0x72, 0xB7, 0xB2, 255), new Color32(0xB2, 0x79, 0xA2, 255), new Color32(0xEE, 0xCA, 0x3B, 255), new Color32(0x9D, 0x75, 0x5D, 255),
        };
        private static readonly Color32 Margin = new Color32(0xF6, 0xB2, 0x6B, 170), Border = new Color32(0xFF, 0xE0, 0x66, 170), Padding = new Color32(0x93, 0xC4, 0x7D, 170);
        private static readonly Color32 Laid = new Color32(0x3D, 0xA9, 0xFC, 255);
        private static readonly List<UiLayoutView> Shown = new List<UiLayoutView>();

        private readonly List<VisualElement> _roots;
        private readonly string _view;

        /// <summary>What each colour of a view means.</summary>
        internal static Dictionary<string, string> Legend(string view)
        {
            switch (view)
            {
                case "kinds":
                    return new Dictionary<string, string> { ["grey"] = "container", ["blue"] = "text", ["orange"] = "button", ["purple"] = "field, toggle, slider", ["green"] = "picture", ["teal"] = "scroll view", ["yellow"] = "drawn by code" };
                case "spacing":
                    return new Dictionary<string, string> { ["orange"] = "margin", ["yellow"] = "border", ["green"] = "padding" };
                case "overlaps":
                    return new Dictionary<string, string> { ["red"] = "overlap", ["pink"] = "text-over-text", ["orange"] = "outside", ["yellow"] = "no-size", ["blue"] = "placed freely (absolute or moved): not a problem" };
                default:
                    return new Dictionary<string, string> { ["blue, orange, green, red, teal, purple, yellow, brown"] = "level 0 to 7 of nesting, then again" };
            }
        }

        internal static void Show(VisualElement panel, List<VisualElement> roots, string view)
        {
            var drawn = new UiLayoutView(roots, view);
            panel.hierarchy.Add(drawn);
            Shown.Add(drawn);
        }

        internal static int Hide()
        {
            int count = Shown.Count;
            foreach (var view in Shown)
                view.RemoveFromHierarchy();
            Shown.Clear();
            return count;
        }

        private UiLayoutView(List<VisualElement> roots, string view)
        {
            _roots = roots;
            _view = view;
            name = "mcp-layout-view";
            pickingMode = PickingMode.Ignore;
            style.position = Position.Absolute;
            style.left = style.top = style.right = style.bottom = 0;
            // An isolated part hides the rest of the panel, and this is not part of the rest.
            style.visibility = Visibility.Visible;
            generateVisualContent += Draw;
            schedule.Execute(MarkDirtyRepaint).Every(RefreshMs);
        }

        private void Draw(MeshGenerationContext context)
        {
            var boxes = _roots.Where(x => x.panel == panel).SelectMany(UiLayout.Boxes).ToList();
            if (_view == "overlaps")
            {
                foreach (var box in boxes.Where(x => x.Shows && x.Parent != null && !x.InFlow))
                    Outline(context, box.World, Laid);
                foreach (var problem in _roots.Where(x => x.panel == panel).SelectMany(x => UiLayout.Problems(UiLayout.Boxes(x))))
                {
                    var color = ColorOf(problem.Kind);
                    var at = new Rect(problem.At.position, Vector2.Max(problem.At.size, Vector2.one * 3f));
                    Fill(context, at, Faded(color, problem.Kind == "outside" ? (byte)40 : (byte)130));
                    Outline(context, at, color);
                }
                return;
            }
            foreach (var box in boxes.Where(x => x.Shows))
                switch (_view)
                {
                    case "wireframe": Outline(context, box.World, Palette[box.Level % Palette.Length]); break;
                    case "spacing": Spacing(context, box); break;
                    default:
                        var color = _view == "kinds" ? KindOf(box) : Palette[box.Level % Palette.Length];
                        // A layer laid over the screen shows what is under it, as it does for the player.
                        if (box.InFlow || box.Opaque)
                            Fill(context, box.Seen, Faded(color, 150));
                        Outline(context, box.World, new Color32(0, 0, 0, 150));
                        break;
                }
        }

        private static Color32 ColorOf(string problem)
        {
            switch (problem)
            {
                case "overlap": return new Color32(0xFF, 0x3B, 0x30, 255);
                case "text-over-text": return new Color32(0xFF, 0x2D, 0xC8, 255);
                case "outside": return new Color32(0xFF, 0x9F, 0x0A, 255);
                default: return new Color32(0xFF, 0xE6, 0x00, 255);
            }
        }

        private static Color32 KindOf(UiLayout.Box box)
        {
            var element = box.Element;
            if (element is Button) return Palette[1];
            if (element.ClassListContains("unity-base-field")) return Palette[5];
            if (element is TextElement) return Palette[0];
            if (element is ScrollView) return Palette[4];
            if (box.Pictured) return Palette[2];
            return element.generateVisualContent != null ? Palette[6] : new Color32(0x5B, 0x61, 0x6E, 255);
        }

        private void Spacing(MeshGenerationContext context, UiLayout.Box box)
        {
            var s = box.Element.resolvedStyle;
            var edge = new Rect(Vector2.zero, box.Element.layout.size);
            var inside = Shrunk(edge, s.borderLeftWidth, s.borderTopWidth, s.borderRightWidth, s.borderBottomWidth);
            // A negative margin takes no room: overlaps shows what it does.
            Ring(context, box, Shrunk(edge, -Mathf.Max(0f, s.marginLeft), -Mathf.Max(0f, s.marginTop), -Mathf.Max(0f, s.marginRight), -Mathf.Max(0f, s.marginBottom)), edge, Margin);
            Ring(context, box, edge, inside, Border);
            Ring(context, box, inside, Shrunk(inside, s.paddingLeft, s.paddingTop, s.paddingRight, s.paddingBottom), Padding);
        }

        private static Rect Shrunk(Rect rect, float left, float top, float right, float bottom) =>
            Rect.MinMaxRect(rect.xMin + left, rect.yMin + top, Mathf.Max(rect.xMin + left, rect.xMax - right), Mathf.Max(rect.yMin + top, rect.yMax - bottom));

        private void Ring(MeshGenerationContext context, UiLayout.Box box, Rect outer, Rect inner, Color32 color)
        {
            Rect World(float left, float top, float right, float bottom) => box.Element.LocalToWorld(Rect.MinMaxRect(left, top, right, bottom));
            Fill(context, World(outer.xMin, outer.yMin, outer.xMax, inner.yMin), color);
            Fill(context, World(outer.xMin, inner.yMax, outer.xMax, outer.yMax), color);
            Fill(context, World(outer.xMin, inner.yMin, inner.xMin, inner.yMax), color);
            Fill(context, World(inner.xMax, inner.yMin, outer.xMax, inner.yMax), color);
        }

        private void Outline(MeshGenerationContext context, Rect at, Color32 color)
        {
            Fill(context, new Rect(at.xMin, at.yMin, at.width, Line), color);
            Fill(context, new Rect(at.xMin, at.yMax - Line, at.width, Line), color);
            Fill(context, new Rect(at.xMin, at.yMin, Line, at.height), color);
            Fill(context, new Rect(at.xMax - Line, at.yMin, Line, at.height), color);
        }

        private void Fill(MeshGenerationContext context, Rect world, Color32 color)
        {
            if (!(world.width > 0f && world.height > 0f))
                return;
            var at = this.WorldToLocal(world);
            var mesh = context.Allocate(4, 6);
            foreach (var corner in new[] { new Vector2(at.xMin, at.yMin), new Vector2(at.xMax, at.yMin), new Vector2(at.xMax, at.yMax), new Vector2(at.xMin, at.yMax) })
                mesh.SetNextVertex(new Vertex { position = new Vector3(corner.x, corner.y, Vertex.nearZ), tint = color });
            foreach (ushort index in new ushort[] { 0, 1, 2, 2, 3, 0 })
                mesh.SetNextIndex(index);
        }

        private static Color32 Faded(Color32 color, byte alpha) => new Color32(color.r, color.g, color.b, alpha);
    }
}

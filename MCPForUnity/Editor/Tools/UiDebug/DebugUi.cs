using System;
using System.Collections.Generic;
using System.Linq;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Helpers.Internals;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Tools.UiDebug
{
    /// <summary>
    /// UI Toolkit's debugger for an agent: the live tree of a panel, the rules that made an element look as it does with the line
    /// they are written at, why it does not receive a press, and a style tried without changing a file.
    /// </summary>
    [McpForUnityTool("debug_ui", AutoRegister = false, Group = "ui")]
    public static class DebugUi
    {
        private const string Actions = "panels, tree, inspect, why_no_press, try_style, revert_styles";
        private const int DefaultPage = 80, MaxPage = 400, DefaultDepth = 8, LongestText = 60, MostMatches = 10;

        /// <summary>What decides where an element is and whether it shows, given without being asked for.</summary>
        private static readonly string[] MainStyles =
        {
            "display", "visibility", "opacity", "position", "flex-direction", "flex-grow", "flex-shrink", "align-items", "align-self",
            "justify-content", "width", "height", "left", "top", "color", "background-color", "font-size",
        };

        public static object HandleCommand(JObject @params)
        {
            var p = new ToolParams(@params ?? new JObject());
            string action = p.Get("action")?.ToLowerInvariant();
            if (action == "revert_styles")
                return new SuccessResponse($"{StyleTrial.Revert()} tried style(s) put back.");
            var panels = UiFinder.Panels();
            if (action == "panels")
                return new SuccessResponse($"{panels.Count} panel(s) of the game are live.{(Application.isPlaying ? "" : " The game is not playing.")}", new
                {
                    panels = panels.Select(x => new { name = x.Name, order = UiStyleApi.OrderOf(x.Root.panel), size = UiPress.Shape(x.Root.worldBound), elements = Count(x.Root) }),
                });

            string window = p.Get("window"), wanted = p.Get("panel");
            var within = !string.IsNullOrEmpty(window) ? new List<UiFinder.Shown> { UiFinder.Window(window) }.Where(x => x != null).ToList()
                : panels.Where(x => string.IsNullOrEmpty(wanted) || x.Name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (within.Count == 0)
                return new ErrorResponse(window != null ? $"No open editor window is called '{window}'." : "No such panel is live: start Play mode first, or see action=panels.",
                    new { panels = panels.Select(x => x.Name) });

            string selector = p.Get("selector");
            if (action == "tree")
                return Tree(p, within, selector);
            if (action != "inspect" && action != "why_no_press" && action != "try_style")
                return new ErrorResponse($"'action' must be one of: {Actions}.");
            if (string.IsNullOrEmpty(selector))
                return new ErrorResponse("'selector' says which element: #name, .class or Type, one inside another.");
            var found = within.SelectMany(x => UiFinder.Find(x.Root, selector)).ToList();
            int index = p.GetInt("index") ?? 0;
            if (index < 0 || index >= found.Count)
                return new ErrorResponse($"{found.Count} element(s) match '{selector}'.");
            var element = found[index];
            var others = found.Count > 1 ? found.Take(MostMatches).Select(UiFinder.PathOf).ToList() : null;
            switch (action)
            {
                case "inspect": return Inspect(p, element, others);
                case "why_no_press": return WhyNoPress(p, element, panels, others);
                default: return TryStyle(@params, element, others);
            }
        }

        private static int Count(VisualElement element)
        {
            int count = 1;
            for (int i = 0; i < element.hierarchy.childCount; i++)
                count += Count(element.hierarchy[i]);
            return count;
        }

        private static object Tree(ToolParams p, List<UiFinder.Shown> within, string selector)
        {
            int depth = Mathf.Clamp(p.GetInt("depth") ?? DefaultDepth, 1, 100), cursor = Math.Max(0, p.GetInt("cursor") ?? 0);
            int size = Mathf.Clamp(p.GetInt("page_size") ?? DefaultPage, 1, MaxPage);
            var roots = string.IsNullOrEmpty(selector) ? within.Select(x => x.Root).ToList() : within.SelectMany(x => UiFinder.Find(x.Root, selector)).ToList();
            var lines = new List<string>();
            void Walk(VisualElement element, int level)
            {
                lines.Add(new string(' ', level * 2) + Line(element, level + 1 >= depth));
                if (level + 1 < depth)
                    for (int i = 0; i < element.hierarchy.childCount; i++)
                        Walk(element.hierarchy[i], level + 1);
            }
            foreach (var root in roots)
                Walk(root, 0);
            var data = new Dictionary<string, object> { ["tree"] = lines.Skip(cursor).Take(size).ToList(), ["total"] = lines.Count };
            if (cursor + size < lines.Count)
                data["next_cursor"] = cursor + size;
            return new SuccessResponse($"{lines.Count} element(s) to depth {depth}.", data);
        }

        /// <summary>One element on one line: type#name.classes "text" x,y wxh, then only what is unusual about it.</summary>
        private static string Line(VisualElement element, bool isLast)
        {
            var bounds = element.worldBound;
            string text = element is TextElement words && !string.IsNullOrEmpty(words.text) ? $" \"{Cut(words.text)}\"" : "";
            string line = $"{element.GetType().Name}{(string.IsNullOrEmpty(element.name) ? "" : "#" + element.name)}{string.Concat(element.GetClasses().Select(c => "." + c))}{text}" +
                          FormattableString.Invariant($" [{bounds.x:0.#},{bounds.y:0.#} {bounds.width:0.#}x{bounds.height:0.#}]");
            if (element.resolvedStyle.display == DisplayStyle.None) line += " not-displayed";
            if (element.resolvedStyle.visibility == Visibility.Hidden) line += " hidden";
            if (element.resolvedStyle.opacity < 0.01f) line += " transparent";
            if (!element.enabledSelf) line += " disabled";
            if (element.pickingMode == PickingMode.Ignore) line += " ignores-presses";
            return isLast && element.hierarchy.childCount > 0 ? $"{line} (+{Count(element) - 1} inside)" : line;
        }

        private static object Inspect(ToolParams p, VisualElement element, List<string> others)
        {
            string only = p.Get("property");
            bool everything = p.GetBool("all");
            var resolved = new Dictionary<string, string>();
            foreach (var property in typeof(IResolvedStyle).GetProperties())
            {
                string name = StyleTrial.Uss(property.Name);
                if (only != null ? name.StartsWith(only, StringComparison.Ordinal) : everything || Array.IndexOf(MainStyles, name) >= 0)
                    resolved[name] = property.GetValue(element.resolvedStyle)?.ToString();
            }

            var data = new Dictionary<string, object>
            {
                ["path"] = UiFinder.PathOf(element),
                ["type"] = element.GetType().FullName,
                ["classes"] = element.GetClasses().ToList(),
                ["layout"] = new
                {
                    on_screen = UiPress.Shape(element.worldBound), in_parent = UiPress.Shape(element.layout), content = UiPress.Shape(element.contentRect),
                    margin = Sides(element.resolvedStyle.marginTop, element.resolvedStyle.marginRight, element.resolvedStyle.marginBottom, element.resolvedStyle.marginLeft),
                    padding = Sides(element.resolvedStyle.paddingTop, element.resolvedStyle.paddingRight, element.resolvedStyle.paddingBottom, element.resolvedStyle.paddingLeft),
                },
                ["resolved"] = resolved,
                ["on_the_element"] = StyleTrial.Inline(element).Where(x => only == null || x.Key.StartsWith(only, StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value),
            };
            if (others != null)
                data["also_matching"] = others;
            if (UiStyleApi.Refusal is string refusal)
                data["rules"] = refusal;
            else
                data["rules"] = Rules(element, only);
            return new SuccessResponse($"{UiFinder.Label(element)}: rules from the one that wins to the weakest, 'lost' names what a stronger one replaced.", data);
        }

        private static List<object> Rules(VisualElement element, string only)
        {
            var taken = new HashSet<string>(StyleTrial.Inline(element).Keys);
            var shown = new List<object>();
            foreach (var rule in Enumerable.Reverse(UiStyleApi.RulesOf(element)))
            {
                var kept = rule.Properties.Where(x => only == null || x.Name.StartsWith(only, StringComparison.Ordinal)).ToList();
                if (kept.Count == 0)
                    continue;
                var wins = kept.Where(x => !taken.Contains(x.Name)).ToList();
                var lost = kept.Where(x => taken.Contains(x.Name)).Select(x => x.Name).ToList();
                shown.Add(new
                {
                    selector = rule.Selector, file = rule.Line > 0 ? $"{rule.File}:{rule.Line}" : rule.File,
                    sets = wins.LastOfEach(x => x.Name, x => x.Line > 0 ? $"{x.Value} (line {x.Line})" : x.Value),
                    lost = lost.Count == 0 ? null : lost,
                });
                taken.UnionWith(wins.Select(x => x.Name));
            }
            return shown;
        }

        private static Dictionary<string, string> LastOfEach<T>(this IEnumerable<T> items, Func<T, string> key, Func<T, string> value)
        {
            var result = new Dictionary<string, string>();
            foreach (var item in items)
                result[key(item)] = value(item);
            return result;
        }

        private static object WhyNoPress(ToolParams p, VisualElement element, List<UiFinder.Shown> panels, List<string> others)
        {
            Vector2? at = p.GetFloat("x") is float x && p.GetFloat("y") is float y ? new Vector2(x, y) : (Vector2?)null;
            var answer = UiPress.Check(element, at, panels);
            string message = answer.Receives ? $"{UiFinder.Label(element)} does receive a press there." : string.Join(" ", answer.Reasons);
            return new SuccessResponse(message, new
            {
                receives = answer.Receives, reasons = answer.Reasons, point = new { answer.Point.x, answer.Point.y },
                pressed = answer.Hit == null ? null : UiFinder.PathOf(answer.Hit), element = UiFinder.PathOf(element), also_matching = others,
            });
        }

        private static object TryStyle(JObject @params, VisualElement element, List<string> others)
        {
            if (!(@params["styles"] is JObject styles) || !styles.HasValues)
                return new ErrorResponse("'styles' is an object of USS properties, such as {\"width\": \"50%\", \"background-color\": \"#ff0000\"}.");
            var before = UiPress.Shape(element.worldBound);
            var refused = new Dictionary<string, string>();
            foreach (var style in styles.Properties())
                if (StyleTrial.Set(element, style.Name, style.Value.ToString()) is string refusal)
                    refused[style.Name] = refusal;
            if (refused.Count == styles.Count)
                return new ErrorResponse("Nothing was tried.", new { refused });
            return new SuccessResponse($"{styles.Count - refused.Count} style(s) tried on {UiFinder.Label(element)}; the layout follows on the next frame. No file changed: revert_styles puts it back.",
                new { element = UiFinder.PathOf(element), was = before, refused = refused.Count == 0 ? null : refused, tried = StyleTrial.Count, also_matching = others });
        }

        private static string Sides(float top, float right, float bottom, float left) => FormattableString.Invariant($"{top:0.#} {right:0.#} {bottom:0.#} {left:0.#}");

        private static string Cut(string text) => (text.Length <= LongestText ? text : text.Substring(0, LongestText) + "...").Replace("\n", " ");
    }
}

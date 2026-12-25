using System;
using System.Collections.Generic;
using System.Linq;
using MCPForUnity.Editor.Helpers.Internals;
using UnityEditor;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Tools.UiDebug
{
    /// <summary>Finds a panel, then elements in it with a USS-like selector: #name, .class, Type, one inside another.</summary>
    internal static class UiFinder
    {
        internal sealed class Shown
        {
            internal string Name;
            internal VisualElement Root;
            internal bool IsGame;
        }

        internal static List<Shown> Panels()
        {
            var panels = UiStyleApi.PlayerPanels().Select((panel, i) => new Shown
            {
                Name = string.IsNullOrEmpty(panel.visualTree.name) ? $"panel{i}" : panel.visualTree.name, Root = panel.visualTree, IsGame = true,
            }).ToList();
            return panels;
        }

        internal static Shown Window(string title)
        {
            var window = UnityEngine.Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(w =>
                string.Equals(w.titleContent.text, title, StringComparison.OrdinalIgnoreCase) || string.Equals(w.GetType().Name, title, StringComparison.OrdinalIgnoreCase));
            return window == null ? null : new Shown { Name = window.titleContent.text, Root = window.rootVisualElement };
        }

        internal static List<VisualElement> Find(VisualElement root, string selector)
        {
            string[] parts = selector.Split(new[] { ' ', '>' }, StringSplitOptions.RemoveEmptyEntries);
            var found = new List<VisualElement>();
            if (parts.Length == 0)
                return found;
            void Walk(VisualElement element)
            {
                if (Matches(element, parts, parts.Length - 1))
                    found.Add(element);
                for (int i = 0; i < element.hierarchy.childCount; i++)
                    Walk(element.hierarchy[i]);
            }
            Walk(root);
            return found;
        }

        private static bool Matches(VisualElement element, string[] parts, int last)
        {
            if (!Is(element, parts[last]))
                return false;
            if (last == 0)
                return true;
            for (var above = element.hierarchy.parent; above != null; above = above.hierarchy.parent)
                if (Matches(above, parts, last - 1))
                    return true;
            return false;
        }

        /// <summary>One part of a selector: Button#play.cta means all three.</summary>
        internal static bool Is(VisualElement element, string part)
        {
            for (int at = 0; at < part.Length;)
            {
                int end = part.IndexOfAny(new[] { '#', '.' }, at + 1);
                end = end < 0 ? part.Length : end;
                string word = part.Substring(at, end - at);
                bool fits = word[0] == '#' ? element.name == word.Substring(1)
                    : word[0] == '.' ? element.ClassListContains(word.Substring(1))
                    : word == "*" || element.GetType().Name == word;
                if (!fits)
                    return false;
                at = end;
            }
            return true;
        }

        /// <summary>The shortest words that point at an element: its name, or its type and first class.</summary>
        internal static string Label(VisualElement element)
        {
            if (element == null)
                return null;
            if (!string.IsNullOrEmpty(element.name))
                return "#" + element.name;
            string first = element.GetClasses().FirstOrDefault();
            return first == null ? element.GetType().Name : $"{element.GetType().Name}.{first}";
        }

        internal static string PathOf(VisualElement element)
        {
            var path = new List<string>();
            for (var at = element; at != null; at = at.hierarchy.parent)
                path.Insert(0, Label(at));
            return string.Join(" ", path);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using MCPForUnity.Editor.Helpers.Internals;
using UnityEngine;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Tools.UiDebug
{
    /// <summary>Why an element does not receive a press: everything between a finger and it, checked one by one.</summary>
    internal static class UiPress
    {
        internal sealed class Answer
        {
            internal bool Receives;
            internal VisualElement Hit;
            internal Vector2 Point;
            internal readonly List<string> Reasons = new List<string>();
        }

        internal static Answer Check(VisualElement element, Vector2? at, IEnumerable<UiFinder.Shown> panels)
        {
            var bounds = element.worldBound;
            var answer = new Answer { Point = at ?? bounds.center };
            answer.Hit = element.panel.Pick(answer.Point);
            for (var above = element; above != null; above = above.hierarchy.parent)
                Obstacles(above, above == element, answer.Reasons);

            var screen = element.panel.visualTree.worldBound;
            if (float.IsNaN(bounds.width) || bounds.width <= 0 || bounds.height <= 0)
                answer.Reasons.Add($"It has no size: {Shape(bounds)}.");
            else if (!screen.Overlaps(bounds))
                answer.Reasons.Add($"It is off the screen: {Shape(bounds)} in a screen of {Shape(screen)}.");
            else if (Clipper(element, answer.Point) is VisualElement clipper)
                answer.Reasons.Add($"Its middle is cut off by {UiFinder.Label(clipper)}, which hides what overflows: {Shape(clipper.worldBound)}.");

            bool own = answer.Hit != null && (answer.Hit == element || element.Contains(answer.Hit));
            if (answer.Hit != null && !own)
                answer.Reasons.Add(answer.Hit.Contains(element)
                    ? $"The press goes to its parent {UiFinder.Label(answer.Hit)}."
                    : $"{UiFinder.PathOf(answer.Hit)} is in front of it and takes the press. If it only decorates, set picking-mode=\"Ignore\" on it, or move it out of the way.");
            if (own && answer.Hit != element && answer.Reasons.Count == 0 && Takes(answer.Hit))
                answer.Reasons.Add($"Its own child {UiFinder.Label(answer.Hit)} takes the press first.");

            foreach (var other in Above(element.panel, panels))
                if (other.Root.panel.Pick(answer.Point) is VisualElement front && front != other.Root)
                    answer.Reasons.Add($"Another panel, {other.Name}, is drawn in front, and its {UiFinder.PathOf(front)} takes the press.");
            answer.Receives = own && answer.Reasons.Count == 0;
            if (!answer.Receives && answer.Reasons.Count == 0)
                answer.Reasons.Add("Nothing at this point receives a press.");
            return answer;
        }

        private static void Obstacles(VisualElement element, bool itself, List<string> reasons)
        {
            string who = itself ? "It" : $"Its parent {UiFinder.Label(element)}";
            if (element.resolvedStyle.display == DisplayStyle.None)
                reasons.Add($"{who} is not displayed (display: none).");
            if (itself && element.resolvedStyle.visibility == Visibility.Hidden)
                reasons.Add($"{who} is hidden (visibility: hidden).");
            if (!element.enabledSelf)
                reasons.Add($"{who} is disabled (SetEnabled(false)).");
            if (itself && element.pickingMode == PickingMode.Ignore)
                reasons.Add($"{who} ignores presses (picking-mode: Ignore).");
        }

        private static VisualElement Clipper(VisualElement element, Vector2 point)
        {
            for (var above = element.hierarchy.parent; above != null; above = above.hierarchy.parent)
                if (UiStyleApi.Clips(above) && !above.worldBound.Contains(point))
                    return above;
            return null;
        }

        private static bool Takes(VisualElement element) => element is Button || element is BindableElement && element.focusable;

        /// <summary>Panels sorted after this one receive the press first.</summary>
        private static IEnumerable<UiFinder.Shown> Above(IPanel panel, IEnumerable<UiFinder.Shown> panels)
        {
            float own = UiStyleApi.OrderOf(panel);
            return panels.Where(p => p.IsGame && p.Root.panel != panel && UiStyleApi.OrderOf(p.Root.panel) > own);
        }

        internal static string Shape(Rect r) => FormattableString.Invariant($"x {r.x:0.#}, y {r.y:0.#}, {r.width:0.#} x {r.height:0.#}");
    }
}

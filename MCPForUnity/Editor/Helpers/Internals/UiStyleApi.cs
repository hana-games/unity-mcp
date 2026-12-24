using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Helpers.Internals
{
    /// <summary>What UI Toolkit keeps for its own debugger: the panels on screen, and the USS rules an element matches.</summary>
    internal static class UiStyleApi
    {
        private const string Space = "UnityEngine.UIElements.", Module = ", UnityEngine.UIElementsModule";
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private static readonly InternalType Panels = new InternalType(Space + "UIElementsUtility" + Module);
        private static readonly InternalType Extractor = new InternalType(Space + "MatchedRulesExtractor" + Module, "UnityEditor.UIElements.Debugger.MatchedRulesExtractor, UnityEditor.UIElementsModule");
        private static readonly InternalType Record = new InternalType(Space + "StyleSheets.SelectorMatchRecord" + Module);
        private static readonly InternalType Selector = new InternalType(Space + "StyleComplexSelector" + Module);
        private static readonly PropertyInfo Steps = Selector.Property("selectors");
        private static readonly InternalType Step = new InternalType(Space + "StyleSelector" + Module);
        private static readonly PropertyInfo Parts = Step.Property("parts");
        private static readonly PropertyInfo Relation = Step.Property("previousRelationship");
        private static readonly InternalType Part = new InternalType(Space + "StyleSelectorPart" + Module);
        private static readonly PropertyInfo PartValue = Part.Property("value");
        private static readonly PropertyInfo PartType = Part.Property("type");
        private static readonly InternalType Rule = new InternalType(Space + "StyleRule" + Module);
        private static readonly InternalType Property = new InternalType(Space + "StyleProperty" + Module);
        private static readonly InternalType Reader = new InternalType(Space + "StyleSheets.StyleSheetExtensions" + Module);

        private static readonly MethodInfo AllPanels = Panels.Method("GetAllPanels", null, typeof(ContextType));
        private static readonly MethodInfo Find = Extractor.Method("FindMatchingRules", typeof(VisualElement));
        private static readonly MethodInfo Matched = Extractor.Method("GetMatchedRules");
        private static readonly FieldInfo Sheet = Record.Field("sheet");
        private static readonly FieldInfo SheetOrder = Record.Field("styleSheetIndexInStack");
        private static readonly FieldInfo Complex = Record.Field("complexSelector");
        private static readonly PropertyInfo Specificity = Selector.Property("specificity");
        private static readonly PropertyInfo RuleOf = Selector.Property("rule");
        private static readonly FieldInfo OrderInSheet = Selector.OptionalField("orderInStyleSheet");
        private static readonly FieldInfo RuleLine = Rule.Field("line");
        private static readonly PropertyInfo Properties = Rule.Property("properties");
        private static readonly PropertyInfo PropertyName = Property.Property("name");
        private static readonly PropertyInfo PropertyLine = Property.Property("line");
        private static readonly PropertyInfo Values = Property.Property("values");
        private static readonly MethodInfo ReadAsString = Reader.Method("ReadAsString", typeof(StyleSheet), null);

        private static readonly InternalType Elements = new InternalType(Space + "VisualElement" + Module);
        private static readonly MethodInfo Clip = Elements.Method("ShouldClip");
        private static readonly InternalType RuntimePanel = new InternalType(Space + "BaseRuntimePanel" + Module);
        private static readonly PropertyInfo Order = RuntimePanel.Property("sortingPriority");

        internal static string Refusal => new[] { Extractor, Record, Selector, Step, Part, Rule, Property, Reader }.Select(t => t.Refusal).FirstOrDefault(r => r != null);

        internal sealed class MatchedRule
        {
            internal string Selector, File;
            internal int Line, SheetIndex, Order;
            internal IComparable Weight;
            internal List<(string Name, string Value, int Line)> Properties = new List<(string, string, int)>();
        }

        /// <summary>The game's panels, whatever puts them on screen (UIDocument, PanelRenderer, code).</summary>
        internal static List<IPanel> PlayerPanels()
        {
            if (Panels.Refusal != null)
                return MCPForUnity.Runtime.Helpers.UnityFindObjectsCompat.FindAll<UIDocument>()
                    .Select(d => d.rootVisualElement?.panel).Where(p => p != null).Distinct().ToList();
            var found = (IList)Activator.CreateInstance(AllPanels.GetParameters()[0].ParameterType);
            AllPanels.Invoke(null, new object[] { found, ContextType.Player });
            return found.Cast<IPanel>().ToList();
        }

        /// <summary>Whether an element hides what overflows it, wherever that was set.</summary>
        internal static bool Clips(VisualElement element) =>
            Clip != null ? (bool)Clip.Invoke(element, null) : element.style.overflow.value == Overflow.Hidden;

        /// <summary>Of two panels at the same place, the higher one receives the press.</summary>
        internal static float OrderOf(IPanel panel) =>
            Order != null && RuntimePanel.Type.IsInstanceOfType(panel) ? (float)Order.GetValue(panel) : 0;

        /// <summary>The rules an element matches, the one that wins last, each with the file and line it is written at.</summary>
        internal static List<MatchedRule> RulesOf(VisualElement element)
        {
            var constructor = Extractor.Type.GetConstructors(Any).OrderByDescending(c => c.GetParameters().Length).First();
            Func<StyleSheet, string> path = sheet => AssetDatabase.GetAssetPath(sheet);
            object extractor = constructor.Invoke(constructor.GetParameters().Length == 1 ? new object[] { path } : null);
            Find.Invoke(extractor, new object[] { element });

            var rules = new List<MatchedRule>();
            foreach (object matched in (IEnumerable)Matched.Invoke(extractor, null))
            {
                object record = matched.GetType().GetField("matchRecord", Any).GetValue(matched);
                object complex = Complex.GetValue(record), rule = RuleOf.GetValue(complex);
                var sheet = (StyleSheet)Sheet.GetValue(record);
                var shown = new MatchedRule
                {
                    Selector = Written(complex),
                    File = AssetDatabase.GetAssetPath(sheet) is string file && file.Length > 0 ? file : sheet ? sheet.name : null,
                    Line = (int)RuleLine.GetValue(rule),
                    SheetIndex = (int)SheetOrder.GetValue(record),
                    Order = OrderInSheet == null ? 0 : (int)OrderInSheet.GetValue(complex),
                    Weight = Specificity.GetValue(complex) as IComparable,
                };
                foreach (object property in (IEnumerable)Properties.GetValue(rule))
                    shown.Properties.Add(((string)PropertyName.GetValue(property), Text(sheet, property), (int)PropertyLine.GetValue(property)));
                rules.Add(shown);
            }
            return rules.OrderBy(r => r.Weight).ThenBy(r => r.SheetIndex).ThenBy(r => r.Order).ToList();
        }

        /// <summary>The selector as it is written in USS.</summary>
        private static string Written(object complex)
        {
            string text = "";
            foreach (object step in (IEnumerable)Steps.GetValue(complex))
            {
                text += text.Length == 0 ? "" : Relation.GetValue(step).ToString() == "Child" ? " > " : " ";
                foreach (object part in (IEnumerable)Parts.GetValue(step))
                {
                    string value = (string)PartValue.GetValue(part);
                    text += PartType.GetValue(part).ToString() switch
                    {
                        "Class" => "." + value, "ID" => "#" + value, "PseudoClass" => ":" + value, "RecursivePseudoClass" => ":" + value, "Wildcard" => "*", _ => value,
                    };
                }
            }
            return text;
        }

        private static string Text(StyleSheet sheet, object property)
        {
            var parts = new List<string>();
            foreach (object handle in (IEnumerable)Values.GetValue(property))
                parts.Add(ReadAsString.Invoke(null, new[] { sheet, handle }) as string);
            return string.Join(" ", parts);
        }
    }
}

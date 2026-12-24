using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;

namespace MCPForUnity.Editor.Tools.UiDebug
{
    /// <summary>
    /// Tries a style on a live element without touching a file, and puts back what was there. The value is written on the element
    /// itself, where it wins over every rule; a plain USS value of a length, number, colour or word is understood.
    /// </summary>
    internal static class StyleTrial
    {
        private static readonly Dictionary<(VisualElement Element, string Property), object> Before = new Dictionary<(VisualElement, string), object>();
        private static readonly Dictionary<string, PropertyInfo> Properties = typeof(IStyle).GetProperties().Where(p => !p.IsDefined(typeof(ObsoleteAttribute), true)).ToDictionary(p => Uss(p.Name));

        internal static int Count => Before.Count;

        /// <summary>Null when it was set; otherwise why it could not be.</summary>
        internal static string Set(VisualElement element, string property, string value)
        {
            if (!Properties.TryGetValue(property, out var target))
                return $"'{property}' is not a style that can be set on an element. Shorthands are not: write padding-left, not padding.";
            if (!TryRead(target.PropertyType, value.Trim(), out object style))
                return $"'{value}' cannot be tried on {property} ({target.PropertyType.Name}): change the USS file for this one.";
            if (!Before.ContainsKey((element, property)))
                Before[(element, property)] = target.GetValue(element.style);
            target.SetValue(element.style, style);
            return null;
        }

        internal static int Revert()
        {
            int count = Before.Count;
            foreach (var pair in Before)
                Properties[pair.Key.Property].SetValue(pair.Key.Element.style, pair.Value);
            Before.Clear();
            return count;
        }

        /// <summary>What is written on the element itself (UXML style, code, or a trial).</summary>
        internal static Dictionary<string, string> Inline(VisualElement element)
        {
            var found = new Dictionary<string, string>();
            foreach (var pair in Properties)
            {
                object value = pair.Value.GetValue(element.style);
                if (value?.GetType().GetProperty("keyword")?.GetValue(value) is StyleKeyword keyword && keyword != StyleKeyword.Null)
                    found[pair.Key] = value.ToString();
            }
            return found;
        }

        internal static string Uss(string property) =>
            (property.StartsWith("unity", StringComparison.Ordinal) ? "-" : "") + string.Concat(property.Select(c => char.IsUpper(c) ? "-" + char.ToLowerInvariant(c) : c.ToString()));

        internal static bool TryRead(Type type, string text, out object style)
        {
            style = null;
            StyleKeyword? keyword = text == "none" ? StyleKeyword.None : text == "auto" ? StyleKeyword.Auto : text == "initial" ? StyleKeyword.Initial : (StyleKeyword?)null;
            bool isEnum = type.IsGenericType && type.GetGenericTypeDefinition() == typeof(StyleEnum<>);
            if (isEnum && Word(type.GetGenericArguments()[0], text) is object word)
                style = Activator.CreateInstance(type, word);
            else if (keyword != null && type.GetConstructor(new[] { typeof(StyleKeyword) }) != null)
                style = Activator.CreateInstance(type, keyword.Value);
            else if (type == typeof(StyleLength) && Number(text, out float length, out string unit) && (unit == "px" || unit == "" || unit == "%"))
                style = new StyleLength(new Length(length, unit == "%" ? LengthUnit.Percent : LengthUnit.Pixel));
            else if (type == typeof(StyleFloat) && Number(text, out float real, out unit) && (unit == "" || unit == "px"))
                style = new StyleFloat(real);
            else if (type == typeof(StyleInt) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int whole))
                style = new StyleInt(whole);
            else if (type == typeof(StyleColor) && Colour(text, out var colour))
                style = new StyleColor(colour);
            return style != null;
        }

        private static object Word(Type type, string text)
        {
            string name = text.Replace("-", "");
            return Enum.GetNames(type).Where(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)).Select(n => Enum.Parse(type, n)).FirstOrDefault();
        }

        private static bool Number(string text, out float number, out string unit)
        {
            int end = text.Length;
            while (end > 0 && (char.IsLetter(text[end - 1]) || text[end - 1] == '%'))
                end--;
            unit = text.Substring(end).ToLowerInvariant();
            return float.TryParse(text.Substring(0, end), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        private static bool Colour(string text, out Color colour)
        {
            if (ColorUtility.TryParseHtmlString(text, out colour))
                return true;
            int open = text.IndexOf('(');
            if (!text.StartsWith("rgb", StringComparison.OrdinalIgnoreCase) || open < 0 || !text.EndsWith(")"))
                return false;
            var parts = new List<float>();
            foreach (string part in text.Substring(open + 1, text.Length - open - 2).Split(','))
                if (float.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                    parts.Add(value);
            if (parts.Count < 3 || parts.Count > 4)
                return false;
            colour = new Color(parts[0] / 255, parts[1] / 255, parts[2] / 255, parts.Count == 4 ? parts[3] : 1);
            return true;
        }
    }
}

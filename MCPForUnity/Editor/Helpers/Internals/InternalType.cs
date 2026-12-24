using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace MCPForUnity.Editor.Helpers.Internals
{
    /// <summary>
    /// An internal Unity type read by reflection. Every member a tool needs is asked for when the binding is built, so a
    /// Unity version that renamed one gives a refusal naming it, never an answer with silent holes.
    /// </summary>
    internal sealed class InternalType
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private readonly List<string> _missing = new List<string>();

        internal InternalType(params string[] assemblyQualifiedNames)
        {
            Type = assemblyQualifiedNames.Select(name => Type.GetType(name)).FirstOrDefault(type => type != null);
            if (Type == null)
                _missing.Add(assemblyQualifiedNames[0].Split(',')[0]);
        }

        internal Type Type { get; }

        /// <summary>Null when everything asked for was found; otherwise what to tell the agent.</summary>
        internal string Refusal => _missing.Count == 0
            ? null
            : $"Unity {Application.unityVersion} no longer has {string.Join(", ", _missing)}: this action reads an internal Unity API that changed.";

        internal MethodInfo Method(string name, params Type[] parameters) =>
            Need(name, Type?.GetMethods(Any).FirstOrDefault(m => m.Name == name && Accepts(m, parameters)));

        internal PropertyInfo Property(string name) => Need(name, Type?.GetProperty(name, Any));

        /// <summary>The first of several spellings a field had across versions.</summary>
        internal FieldInfo Field(params string[] names) =>
            Need(names[0], names.Select(name => Type?.GetField(name, Any)).FirstOrDefault(field => field != null));

        /// <summary>A field some versions do not have: its absence is not a refusal.</summary>
        internal FieldInfo OptionalField(params string[] names) =>
            names.Select(name => Type?.GetField(name, Any)).FirstOrDefault(field => field != null);

        private static bool Accepts(MethodBase method, Type[] wanted)
        {
            var has = method.GetParameters();
            return has.Length == wanted.Length && !has.Where((p, i) => wanted[i] != null && p.ParameterType != wanted[i]).Any();
        }

        private T Need<T>(string name, T member) where T : class
        {
            if (member == null && Type != null)
                _missing.Add($"{Type.Name}.{name}");
            return member;
        }
    }
}

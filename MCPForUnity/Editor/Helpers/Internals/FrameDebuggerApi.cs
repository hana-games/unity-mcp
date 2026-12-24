using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace MCPForUnity.Editor.Helpers.Internals
{
    /// <summary>Unity's Frame Debugger, which has no public API: everything read from it goes through here.</summary>
    internal static class FrameDebuggerApi
    {
        private const string Space = "UnityEditorInternal.FrameDebuggerInternal.";
        private static readonly InternalType Utility = new InternalType(
            Space + "FrameDebuggerUtility, UnityEditor", "UnityEditorInternal.FrameDebuggerUtility, UnityEditor");
        private static readonly InternalType Data = new InternalType(
            Space + "FrameDebuggerEventData, UnityEditor", "UnityEditorInternal.FrameDebuggerEventData, UnityEditor");
        private static readonly InternalType Event = new InternalType(
            Space + "FrameDebuggerEvent, UnityEditor", "UnityEditorInternal.FrameDebuggerEvent, UnityEditor");

        private static readonly MethodInfo SetEnabledMethod = Utility.Method("SetEnabled", typeof(bool), typeof(int));
        private static readonly MethodInfo GetEvents = Utility.Method("GetFrameEvents");
        private static readonly MethodInfo GetData = Utility.Method("GetFrameEventData", typeof(int), Data.Type);
        private static readonly MethodInfo GetName = Utility.Method("GetFrameEventInfoName", typeof(int));
        private static readonly MethodInfo GetObject = Utility.Method("GetFrameEventObject", typeof(int));
        private static readonly MethodInfo GetCauses = Utility.Method("GetBatchBreakCauseStrings");
        private static readonly PropertyInfo CountProperty = Utility.Property("count");
        private static readonly PropertyInfo LimitProperty = Utility.Property("limit");
        private static readonly FieldInfo EventType = Event.Field("m_Type", "type");
        private static readonly FieldInfo EventIndex = Data.Field("m_FrameEventIndex", "frameEventIndex");
        private static readonly FieldInfo ShaderInfo = Data.Field("m_ShaderInfo", "shaderInfo");

        internal static string Refusal => Utility.Refusal ?? Data.Refusal ?? Event.Refusal;

        internal static int Count => (int)CountProperty.GetValue(null);

        /// <summary>How many events are drawn: the event before the limit is the one the debugger holds the data of.</summary>
        internal static int Limit
        {
            get => (int)LimitProperty.GetValue(null);
            set => LimitProperty.SetValue(null, value);
        }

        /// <summary>The player is the one the profiler is connected to; 0 is the editor itself.</summary>
        internal static void SetEnabled(bool enabled, int player) => SetEnabledMethod.Invoke(null, new object[] { enabled, player });

        internal static string[] BatchBreakCauses => (string[])GetCauses.Invoke(null, null) ?? Array.Empty<string>();

        internal static List<string> EventTypes()
        {
            var types = new List<string>();
            if (GetEvents.Invoke(null, null) is IEnumerable events)
                foreach (object item in events)
                    types.Add(EventType.GetValue(item).ToString());
            return types;
        }

        internal static string NameOf(int index) => (string)GetName.Invoke(null, new object[] { index });

        internal static UnityEngine.Object ObjectOf(int index) => GetObject.Invoke(null, new object[] { index }) as UnityEngine.Object;

        /// <summary>The event's data, or null while the debugger has not drawn up to it yet.</summary>
        internal static EventData Read(int index)
        {
            object data = Activator.CreateInstance(Data.Type);
            return GetData.Invoke(null, new[] { index, data }) is true && (int)EventIndex.GetValue(data) == index ? new EventData(data) : null;
        }

        /// <summary>One event's data. A name Unity does not have on this version reads as null.</summary>
        internal sealed class EventData
        {
            private readonly object _data;

            internal EventData(object data) => _data = data;

            internal string Text(string name) => Get(_data, name) as string;

            internal int Number(string name) => Get(_data, name) is IConvertible value ? Convert.ToInt32(value) : 0;

            internal bool Flag(string name) => Number(name) != 0;

            internal RenderTexture Target => Get(_data, "m_RenderTargetRenderTexture") as RenderTexture;

            internal Mesh Mesh => Get(_data, "m_Mesh") as Mesh;

            /// <summary>A state block (blend, raster, depth, stencil), field by field.</summary>
            internal Dictionary<string, object> State(string name) => Fields(Get(_data, name));

            /// <summary>What the shader was given: keywords, textures, floats, vectors...</summary>
            internal List<Dictionary<string, object>> Shader(string list)
            {
                var values = new List<Dictionary<string, object>>();
                if (Get(ShaderInfo.GetValue(_data), list) is IEnumerable items)
                    foreach (object item in items)
                        values.Add(Fields(item));
                return values;
            }

            private static object Get(object from, string name) =>
                from?.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(from);

            private static Dictionary<string, object> Fields(object from)
            {
                var values = new Dictionary<string, object>();
                if (from == null)
                    return values;
                foreach (var field in from.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                    if (field.Name != "m_Padding")
                        values[Key(field.Name)] = Plain(field.GetValue(from));
                return values;
            }

            private static object Plain(object value)
            {
                switch (value)
                {
                    case Enum _: return value.ToString();
                    case Vector4 v: return new[] { v.x, v.y, v.z, v.w };
                    case UnityEngine.Object o: return o ? o.name : null;
                    default: return value;
                }
            }

            private static string Key(string field) => StringCaseUtility.ToSnakeCase(field.StartsWith("m_") ? field.Substring(2) : field);
        }
    }
}

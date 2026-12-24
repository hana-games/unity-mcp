using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Helpers.Internals;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace MCPForUnity.Editor.Tools.Profiler
{
    /// <summary>
    /// The Frame Debugger as data. Unity holds the details of one event at a time, the last one drawn: reading a frame means
    /// drawing it event by event, which is why these actions take a little time and stop at a budget.
    /// </summary>
    internal static class FrameDebuggerOps
    {
        private const double EnableSeconds = 8, EventSeconds = 1, BudgetSeconds = 15;
        private const int DefaultPage = 50, MaxPage = 200, DefaultEvents = 400, PictureSide = 512;
        private const string PausedKey = "MCPForUnity.FrameDebugger.Paused";
        private static readonly string[] States = { "m_BlendState", "m_RasterState", "m_DepthState", "m_StencilState" };

        internal static async Task<object> EnableAsync(JObject @params) =>
            await StartAsync() is string refusal
                ? (object)new ErrorResponse(refusal)
                : new SuccessResponse("Frame Debugger enabled.", new { enabled = true, event_count = FrameDebuggerApi.Count });

        internal static object Disable(JObject @params)
        {
            if (FrameDebuggerApi.Refusal is string refusal)
                return new ErrorResponse(refusal);
            Stop();
            return new SuccessResponse("Frame Debugger disabled.", new { enabled = false });
        }

        /// <summary>What the frame draws, the most repeated and the costliest first, and what breaks its batches.</summary>
        internal static Task<object> AnalyzeAsync(JObject @params) => WhileEnabledAsync(async () =>
        {
            var p = new ToolParams(@params);
            int top = Mathf.Clamp(p.GetInt("top") ?? 10, 1, 50);
            int total = FrameDebuggerApi.Count;
            var read = await ReadAsync(0, Math.Min(total, Mathf.Clamp(p.GetInt("max_events") ?? DefaultEvents, 1, 5000)));
            var draws = read.Where(e => e.Vertices > 0 || e.DrawCalls > 0).ToList();
            var groups = draws.GroupBy(e => (e.Shader, e.Pass)).Select(g => new
            {
                shader = g.Key.Shader,
                pass = g.Key.Pass,
                events = g.Count(),
                draw_calls = g.Sum(e => e.DrawCalls),
                vertices = g.Sum(e => e.Vertices),
                break_cause = Commonest(g.Select(e => e.Cause)),
                first_event = g.First().Index,
            }).ToList();
            var causes = draws.Where(e => e.Cause != null).GroupBy(e => e.Cause)
                .Select(g => new { cause = g.Key, events = g.Count(), first_event = g.First().Index }).OrderByDescending(c => c.events).ToList();
            var repeated = groups.OrderByDescending(g => g.events).FirstOrDefault();
            var heaviest = draws.OrderByDescending(e => e.Vertices).FirstOrDefault();

            string summary = $"{total} event(s), {draws.Count} of them drawing {draws.Sum(e => e.DrawCalls)} draw call(s) and " +
                             $"{draws.Sum(e => e.Vertices)} vertices, into {read.Select(e => e.Target).Where(t => t != null).Distinct().Count()} target(s).";
            if (repeated != null && repeated.events > 1)
                summary += $" Most repeated: {repeated.shader} / {repeated.pass}, {repeated.events} times.";
            if (causes.Count > 0)
                summary += $" Batches break mostly because: {causes[0].cause} ({causes[0].events}).";
            if (read.Count < total)
                summary += $" Read {read.Count} of {total}: raise max_events for the rest.";
            return new SuccessResponse(summary, new
            {
                total_events = total,
                events_read = read.Count,
                draw_events = draws.Count,
                most_repeated = groups.OrderByDescending(g => g.events).Take(top),
                most_vertices = groups.OrderByDescending(g => g.vertices).Take(top),
                heaviest_event = heaviest?.Row(),
                break_causes = causes.Take(top),
                targets = read.Where(e => e.Target != null).GroupBy(e => e.Target)
                    .Select(g => new { target = g.Key, size = g.First().Size, events = g.Count(), first_event = g.First().Index }).Take(top),
                next = "frame_debugger_get_event index=<event> gives one event whole, with its picture.",
            });
        });

        internal static Task<object> GetEventsAsync(JObject @params) => WhileEnabledAsync(async () =>
        {
            var p = new ToolParams(@params);
            int total = FrameDebuggerApi.Count;
            int size = Mathf.Clamp(p.GetInt("page_size") ?? DefaultPage, 1, MaxPage), cursor = Math.Max(0, p.GetInt("cursor") ?? 0);
            var read = await ReadAsync(cursor, Math.Min(size, Math.Max(0, total - cursor)));
            int next = cursor + read.Count;
            var data = new Dictionary<string, object>
            {
                ["events"] = read.Select(e => e.Row()),
                ["total_events"] = total,
                ["page_size"] = size,
                ["cursor"] = cursor,
            };
            if (next < total)
                data["next_cursor"] = next;
            return new SuccessResponse($"Frame Debugger events {cursor} to {next - 1} of {total}.", data);
        });

        internal static Task<object> GetEventAsync(JObject @params) => WhileEnabledAsync(async () =>
        {
            var p = new ToolParams(@params);
            int total = FrameDebuggerApi.Count, index = p.GetInt("index") ?? p.GetInt("cursor") ?? -1;
            if (index < 0 || index >= total)
                return new ErrorResponse($"'index' must be an event of the frame, from 0 to {total - 1}.");
            var found = (await ReadAsync(index, 1)).FirstOrDefault();
            if (found?.Data == null)
                return new ErrorResponse($"Unity gave no data for event {index}.");

            var row = found.Row();
            foreach (string state in States)
                row[StringCaseUtility.ToSnakeCase(state.Substring(2))] = found.Data.State(state);
            var keywords = found.Data.Shader("m_Keywords");
            row["keywords"] = keywords.Select(k => k["name"]);
            row["textures"] = found.Data.Shader("m_Textures").Select(t => new { name = t["name"], texture = t["texture_name"] });
            if (p.GetBool("properties"))
                foreach (string list in new[] { "m_Floats", "m_Ints", "m_Vectors" })
                    row[list.Substring(2).ToLowerInvariant()] = found.Data.Shader(list).ToDictionary(v => (string)v["name"], v => v["value"]);
            if (p.GetBool("picture", true))
            {
                if (found.Data.Target)
                    row["imageBase64"] = ImagePayload.Png(found.Data.Target, Mathf.Clamp(p.GetInt("max_resolution") ?? PictureSide, 32, 2048));
                else
                    row["picture"] = "None: Unity gives no texture for the back buffer, nor for a player's frame.";
            }
            return new SuccessResponse($"Event {index} of {total}: {found.Name}.", row);
        });

        /// <summary>Turns the debugger on for a question and off after it, unless it was already on: then it stays for the next one.</summary>
        private static async Task<object> WhileEnabledAsync(Func<Task<object>> question)
        {
            if (FrameDebuggerApi.Refusal is string changed)
                return new ErrorResponse(changed);
            bool wasOn = FrameDebugger.enabled;
            if (await StartAsync() is string refusal)
                return new ErrorResponse(refusal);
            int limit = FrameDebuggerApi.Limit;
            try
            {
                return await question();
            }
            finally
            {
                if (wasOn)
                    FrameDebuggerApi.Limit = limit;
                else
                    Stop();
            }
        }

        /// <summary>Null once the events of a frame are there, or why there is none.</summary>
        private static async Task<string> StartAsync()
        {
            if (FrameDebuggerApi.Refusal is string changed)
                return changed;
            if (FrameDebugger.enabled && FrameDebuggerApi.Count > 0)
                return null;
            int player = ProfiledPlayer.Id;
            if (player == ProfiledPlayer.None && EditorApplication.isPlaying && !EditorApplication.isPaused)
            {
                EditorApplication.isPaused = true;
                SessionState.SetBool(PausedKey, true);
            }
            if (player == ProfiledPlayer.None && !GameView.Show())
                return "The Frame Debugger draws the Game view, and this editor has none (batch mode?).";

            FrameDebuggerApi.SetEnabled(true, player);
            if (await EditorWait.UntilAsync(() => FrameDebuggerApi.Count > 0, EnableSeconds, () => Draw(player)) && await SettledAsync(player))
                return null;
            Stop();
            return player == ProfiledPlayer.None
                ? "The Frame Debugger saw no event: the Game view drew nothing. Is a scene with a camera open, and the editor's window visible?"
                : "The connected player sent no event: the Frame Debugger needs a development build whose graphics API supports it.";
        }

        /// <summary>The first frame may hold less, or what another window drew: the count is right once two frames agree.</summary>
        private static Task<bool> SettledAsync(int player)
        {
            int seen = -1;
            return EditorWait.UntilAsync(() =>
            {
                int before = seen;
                seen = FrameDebuggerApi.Count;
                return seen > 0 && seen == before;
            }, EnableSeconds, () => Draw(player));
        }

        private static void Draw(int player)
        {
            if (player == ProfiledPlayer.None)
                GameView.Repaint();
        }

        private static void Stop()
        {
            FrameDebuggerApi.SetEnabled(false, ProfiledPlayer.Id);
            if (!SessionState.GetBool(PausedKey, false))
                return;
            SessionState.EraseBool(PausedKey);
            EditorApplication.isPaused = false;
        }

        private static async Task<List<FrameEvent>> ReadAsync(int first, int count)
        {
            var read = new List<FrameEvent>();
            var types = FrameDebuggerApi.EventTypes();
            string[] causes = FrameDebuggerApi.BatchBreakCauses;
            int player = ProfiledPlayer.Id;
            double limit = EditorApplication.timeSinceStartup + BudgetSeconds;
            for (int index = first; index < first + count && index < FrameDebuggerApi.Count && EditorApplication.timeSinceStartup < limit; index++)
            {
                FrameDebuggerApi.EventData data = null;
                int wanted = index;
                // Now and then Unity draws the frame without the data of the event it stops at: moving the limit away and back gives it.
                for (int attempt = 0; attempt < 3 && data == null; attempt++)
                {
                    if (attempt > 0)
                    {
                        FrameDebuggerApi.Limit = FrameDebuggerApi.Count;
                        await SettledAsync(player);
                    }
                    FrameDebuggerApi.Limit = index + 1;
                    await EditorWait.UntilAsync(() => (data = FrameDebuggerApi.Read(wanted)) != null, EventSeconds, () => Draw(player));
                }
                read.Add(new FrameEvent(index, index < types.Count ? types[index] : null, data, causes));
            }
            return read;
        }

        private static string Commonest(IEnumerable<string> causes) =>
            causes.Where(c => c != null).GroupBy(c => c).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;

        private sealed class FrameEvent
        {
            internal readonly int Index, DrawCalls, Instances;
            internal readonly long Vertices;
            internal readonly string Name, Type, Shader, Pass, Target, Size, Cause;
            internal readonly FrameDebuggerApi.EventData Data;

            internal FrameEvent(int index, string type, FrameDebuggerApi.EventData data, string[] causes)
            {
                Index = index;
                Type = type;
                Data = data;
                Name = FrameDebuggerApi.NameOf(index);
                if (data == null)
                    return;
                string compute = data.Text("m_ComputeShaderName");
                Shader = Filled(data.Text("m_RealShaderName")) ?? Filled(data.Text("m_OriginalShaderName")) ?? Filled(compute);
                Pass = Filled(data.Text("m_PassName")) ?? Filled(data.Text("m_ComputeShaderKernelName"));
                Instances = data.Number("m_InstanceCount");
                DrawCalls = data.Number("m_DrawCallCount");
                Vertices = (long)data.Number("m_VertexCount") * Math.Max(1, Instances);
                Target = Filled(data.Text("m_RenderTargetName"));
                Size = $"{data.Number("m_RenderTargetWidth")}x{data.Number("m_RenderTargetHeight")}";
                int cause = data.Number("m_BatchBreakCause");
                Cause = cause > 0 && cause < causes.Length && !causes[cause].StartsWith("Unknown") ? Filled(causes[cause]) : null;
            }

            /// <summary>The event in one line: what it does not have is left out.</summary>
            internal Dictionary<string, object> Row()
            {
                var row = new Dictionary<string, object> { ["index"] = Index, ["name"] = Name, ["event_type"] = Type };
                if (Data == null)
                    return row;
                Add("shader", Shader);
                Add("pass", Pass);
                Add("light_mode", Filled(Data.Text("m_PassLightMode")));
                Add("mesh", Data.Mesh && Data.Mesh.name != "<NotAvailable>" ? Data.Mesh.name : null);
                Add("object", FrameDebuggerApi.ObjectOf(Index) is UnityEngine.Object drawn && drawn ? drawn.name : null);
                Add("target", Target);
                Add("target_size", Target == null ? null : Size);
                Add("vertices", Vertices == 0 ? null : (object)Vertices);
                Add("indices", Data.Number("m_IndexCount") == 0 ? null : (object)Data.Number("m_IndexCount"));
                Add("instances", Instances == 0 ? null : (object)Instances);
                Add("draw_calls", DrawCalls == 0 ? null : (object)DrawCalls);
                Add("break_cause", Cause);
                return row;

                void Add(string key, object value)
                {
                    if (value != null)
                        row[key] = value;
                }
            }

            private static string Filled(string text) => string.IsNullOrEmpty(text) ? null : text;
        }

        private static class GameView
        {
            private static EditorWindow _window;

            internal static bool Show()
            {
                if (Application.isBatchMode)
                    return false;
                EditorApplication.ExecuteMenuItem("Window/General/Game");
                _window = UnityEngine.Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(w => w.GetType().Name == "GameView" || w.GetType().Name == "SimulatorWindow");
                return _window;
            }

            /// <summary>This window alone: drawing the whole editor for each event is what takes the time.</summary>
            internal static void Repaint()
            {
                EditorApplication.QueuePlayerLoopUpdate();
                if (_window || Show())
                    _window.Repaint();
            }
        }
    }
}

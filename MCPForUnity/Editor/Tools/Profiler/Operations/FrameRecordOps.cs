using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using UProfiler = UnityEngine.Profiling.Profiler;

namespace MCPForUnity.Editor.Tools.Profiler
{
    /// <summary>
    /// Records a run of frames and reads them back as the Profiler window would: the frame times, the memory each one
    /// allocated, what UI Toolkit spent per phase, and what the worst frame was made of. In Play mode only the game's own
    /// time counts; in Edit mode, the editor's.
    /// </summary>
    internal static class FrameRecordOps
    {
        internal const int DefaultFrames = 120, MaxFrames = 300, DefaultMarkers = 15;
        private const double TimeoutSeconds = 25;
        private const int MainThread = 0;
        private const string GameRoot = "PlayerLoop";

        /// <summary>UI Toolkit's work on a frame, by the markers its panels write.</summary>
        private static readonly (string Phase, string[] Markers)[] UiPhases =
        {
            ("bindings", new[] { "UIElements.UpdateRuntimeBindings", "Update Binding" }),
            ("animation", new[] { "UIElements.UpdateAnimation", "UIElements.UpdateAnimationProperties" }),
            ("style", new[] { "UIElements.UpdateStyle" }),
            ("layout", new[] { "UIElements.UpdateLayout" }),
            ("paint", new[] { "UIElements.UpdateRenderData" }),
        };

        internal static async Task<object> RecordAsync(JObject @params)
        {
            var p = new ToolParams(@params);
            int frames = Mathf.Clamp(p.GetInt("frames") ?? DefaultFrames, 1, MaxFrames);
            int top = Mathf.Clamp(p.GetInt("top") ?? DefaultMarkers, 1, 100);
            float budget = p.GetFloat("budget_ms") ?? 1000f / 60f;
            bool playing = ProfiledPlayer.Any || EditorApplication.isPlaying;
            int first = ProfilerDriver.lastFrameIndex + 1;
            if (await RunAsync(frames) is string refusal)
                return new ErrorResponse(refusal);

            first = Math.Max(first, ProfilerDriver.firstFrameIndex);
            var read = new List<Frame>();
            for (int index = first; index <= ProfilerDriver.lastFrameIndex && read.Count < frames; index++)
                if (Read(index, playing) is Frame frame)
                    read.Add(frame);
            if (read.Count == 0)
                return new ErrorResponse("No frame was recorded: the editor may be in the background with its updates throttled.");
            return Report(read, playing, budget, top);
        }

        /// <summary>Lets the profiler record this many frames and leaves it as it was; null, or why it cannot.</summary>
        internal static async Task<string> RunAsync(int frames)
        {
            bool player = ProfiledPlayer.Any, playing = player || EditorApplication.isPlaying;
            if (playing && !player && EditorApplication.isPaused)
                return "Play mode is paused: no frame would be recorded.";

            bool wasEnabled = UProfiler.enabled, wasDriven = ProfilerDriver.enabled, wasEditor = ProfilerDriver.profileEditor;
            try
            {
                ProfilerDriver.profileEditor = !playing;
                ProfilerDriver.enabled = true;
                UProfiler.enabled = wasEnabled || !player;
                int before = ProfilerDriver.lastFrameIndex;
                await WaitForAsync(before + 1 + frames);
                if (player && ProfilerDriver.lastFrameIndex == before)
                    return "No frame came from the connected player: it is still opening, or paused in the background.";
            }
            finally
            {
                UProfiler.enabled = wasEnabled;
                ProfilerDriver.enabled = wasDriven;
                ProfilerDriver.profileEditor = wasEditor;
            }
            return null;
        }

        private static object Report(List<Frame> read, bool playing, float budget, int top)
        {
            var sorted = read.Select(frame => frame.Ms).OrderBy(ms => ms).ToList();
            var worst = read.OrderByDescending(frame => frame.Ms).First();
            var ui = new Dictionary<string, object>();
            for (int i = 0; i < UiPhases.Length; i++)
                ui[UiPhases[i].Phase] = new
                {
                    average_ms = Round(read.Average(frame => frame.Ui[i])),
                    worst_ms = Round(read.Max(frame => frame.Ui[i])),
                };
            int over = read.Count(frame => frame.Ms > budget);
            string summary = $"{read.Count} {(playing ? "game" : "editor")} frame(s): {Frames.FrameReader.Say(read.Average(f => f.Ms))} ms on average, " +
                             $"{Frames.FrameReader.Say(worst.Ms)} ms at worst, {over} over {Frames.FrameReader.Say(budget)} ms.";
            return new SuccessResponse(summary, new
            {
                source = playing ? "game" : "editor",
                frames = read.Count,
                first_frame = read[0].Index,
                last_frame = read[read.Count - 1].Index,
                budget_ms = Round(budget),
                over_budget = over,
                average_ms = Round(read.Average(frame => frame.Ms)),
                p95_ms = Round(sorted[Mathf.Clamp(Mathf.CeilToInt(sorted.Count * .95f) - 1, 0, sorted.Count - 1)]),
                worst_ms = Round(worst.Ms),
                gc_alloc_bytes_per_frame = (long)read.Average(frame => frame.GcBytes),
                gc_alloc_bytes_worst = read.Max(frame => frame.GcBytes),
                ui_toolkit = ui,
                worst_frame = new { frame = worst.Index, ms = Round(worst.Ms), gc_alloc_bytes = worst.GcBytes, markers = Markers(worst.Index, playing, top) },
            });
        }

        private sealed class Frame
        {
            public int Index;
            public double Ms;
            public long GcBytes;
            public double[] Ui;
        }

        private static Frame Read(int index, bool playing)
        {
            using (var view = ProfilerDriver.GetRawFrameDataView(index, MainThread))
            {
                if (view == null || !view.valid)
                    return null;
                int root = view.GetMarkerId(GameRoot), alloc = view.GetMarkerId("GC.Alloc");
                var phases = new Dictionary<int, int>();
                for (int i = 0; i < UiPhases.Length; i++)
                    foreach (string marker in UiPhases[i].Markers)
                    {
                        int id = view.GetMarkerId(marker);
                        if (id != FrameDataView.invalidMarkerId)
                            phases[id] = i;
                    }

                var frame = new Frame { Index = index, Ui = new double[UiPhases.Length] };
                bool game = false;
                // Samples come in the order they started, a parent before its children: a phase's own children are skipped, so
                // a nested marker of the same phase counts once, and out of the game's loop nothing counts.
                int gameEnd = -1;
                for (int i = 0; i < view.sampleCount; i++)
                {
                    int id = view.GetSampleMarkerId(i);
                    if (id == root && i > gameEnd)
                    {
                        game = true;
                        gameEnd = i + view.GetSampleChildrenCountRecursive(i);
                        frame.Ms += view.GetSampleTimeMs(i);
                    }

                    if (playing && i > gameEnd)
                        continue;
                    if (id == alloc && view.GetSampleMetadataCount(i) > 0)
                        frame.GcBytes += view.GetSampleMetadataAsLong(i, 0);
                    else if (phases.TryGetValue(id, out int phase))
                    {
                        frame.Ui[phase] += view.GetSampleTimeMs(i);
                        int end = i + view.GetSampleChildrenCountRecursive(i);
                        for (int child = i + 1; child <= end; child++)
                            if (view.GetSampleMarkerId(child) == alloc && view.GetSampleMetadataCount(child) > 0)
                                frame.GcBytes += view.GetSampleMetadataAsLong(child, 0);
                        i = end;
                    }
                }

                if (playing && !game)
                    return null;
                if (!playing)
                    frame.Ms = view.frameTimeMs;
                return frame;
            }
        }

        /// <summary>What a frame was made of: its markers by the time spent in themselves, the same name counted together.</summary>
        private static List<object> Markers(int index, bool playing, int top)
        {
            using (var view = ProfilerDriver.GetRawFrameDataView(index, MainThread))
            {
                var self = new Dictionary<int, (double Self, double Total, int Calls)>();
                int root = view.GetMarkerId(GameRoot), end = -1;
                for (int i = 0; i < view.sampleCount; i++)
                {
                    int id = view.GetSampleMarkerId(i);
                    int last = i + view.GetSampleChildrenCountRecursive(i);
                    if (id == root)
                        end = Math.Max(end, last);
                    if (playing && i > end)
                        continue;
                    double total = view.GetSampleTimeMs(i), own = total;
                    for (int child = i + 1; child <= last; child += 1 + view.GetSampleChildrenCountRecursive(child))
                        own -= view.GetSampleTimeMs(child);
                    self.TryGetValue(id, out var sum);
                    self[id] = (sum.Self + own, sum.Total + total, sum.Calls + 1);
                }

                return self.OrderByDescending(pair => pair.Value.Self).Take(top).Select(pair => (object)new
                {
                    name = view.GetMarkerName(pair.Key),
                    self_ms = Round(pair.Value.Self),
                    total_ms = Round(pair.Value.Total),
                    calls = pair.Value.Calls,
                }).ToList();
            }
        }

        private static double Round(double ms) => Math.Round(ms, 3);

        private static Task WaitForAsync(int frame)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            double limit = EditorApplication.timeSinceStartup + TimeoutSeconds;

            void Tick()
            {
                if (ProfilerDriver.lastFrameIndex < frame && EditorApplication.timeSinceStartup < limit)
                {
                    EditorApplication.QueuePlayerLoopUpdate();
                    return;
                }

                EditorApplication.update -= Tick;
                done.TrySetResult(true);
            }

            EditorApplication.update += Tick;
            return done.Task;
        }
    }
}

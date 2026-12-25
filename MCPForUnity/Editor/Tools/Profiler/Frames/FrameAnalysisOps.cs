using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using static MCPForUnity.Editor.Tools.Profiler.Frames.FrameReader;

namespace MCPForUnity.Editor.Tools.Profiler.Frames
{
    /// <summary>Why a frame is slow, from whatever frames the profiler holds: a recording, a player's, a loaded capture.</summary>
    internal static class FrameAnalysisOps
    {
        private const int WorstFrames = 5, SlowFrames = 12, DefaultTop = 10, MaxTop = 100, MostFrames = 300, DefaultDepth = 4, MaxRows = 300;
        private const double HotShare = .5;

        /// <summary>Records first when frames are asked for, then says where the time and the allocations went.</summary>
        internal static async Task<object> AnalyzeAsync(JObject @params)
        {
            var p = new ToolParams(@params);
            int top = Mathf.Clamp(p.GetInt("top") ?? DefaultTop, 1, MaxTop);
            double budget = p.GetFloat("budget_ms") ?? 1000f / 60f;
            int? wanted = p.GetInt("frame");
            if (wanted == null && (p.GetInt("frames") != null || !HasFrames))
                if (await FrameRecordOps.RunAsync(Mathf.Clamp(p.GetInt("frames") ?? FrameRecordOps.DefaultFrames, 1, MostFrames)) is string refusal)
                    return new ErrorResponse(refusal);

            int most = Mathf.Clamp(p.GetInt("frames") ?? MostFrames, 1, MostFrames);
            var frames = Measure(Indexes(most));
            if (frames.Count == 0)
                return new ErrorResponse("The profiler holds no frame: pass 'frames' to record some, or load a capture.");
            var worst = wanted == null ? frames.OrderByDescending(f => f.WorkMs).First() : frames.FirstOrDefault(f => f.Index == wanted);
            if (worst == null)
                return new ErrorResponse($"Frame {wanted} is not held: the profiler has {frames[0].Index} to {frames[frames.Count - 1].Index}.");

            using (var view = Open(worst.Index, MainThread, HierarchyFrameDataView.columnTotalTime))
            {
                int root = GameRoot(view);
                var rows = Below(view, root);
                var markers = ByMarker(rows);
                var hot = HotPath(view, root, worst.WorkMs);
                var usual = frames.Select(f => f.WorkMs).OrderBy(ms => ms).ElementAt(frames.Count / 2);
                var slow = frames.Where(f => f.WorkMs > budget).OrderByDescending(f => f.WorkMs).Take(SlowFrames).Select(f => f.Index).ToList();
                var recurring = Recurring(slow);
                return new SuccessResponse(Verdict(worst, usual, budget, hot, markers) + Often(recurring, slow.Count), new
                {
                    frames = frames.Count,
                    first_frame = frames[0].Index,
                    last_frame = frames[frames.Count - 1].Index,
                    median_ms = Ms(usual),
                    budget_ms = Ms(budget),
                    over_budget = frames.Count(f => f.WorkMs > budget),
                    gc_bytes_per_frame = (long)frames.Average(f => f.GcBytes),
                    worst_frames = frames.OrderByDescending(f => f.WorkMs).Take(WorstFrames)
                        .Select(f => new { frame = f.Index, work_ms = Ms(f.WorkMs), wait_ms = Ms(f.WaitMs), gpu_ms = Ms(f.GpuMs), profiler_ms = Ms(f.ProfilerMs), gc_bytes = f.GcBytes }),
                    slow_frames_by_cause = recurring.Take(top).Select(r => new { name = r.Name, frames = r.Frames, mean_ms = Ms(r.MeanMs) }),
                    analyzed_frame = worst.Index,
                    hot_path = hot.Select(r => new { name = r.Name, total_ms = Ms(r.TotalMs), self_ms = Ms(r.SelfMs) }),
                    by_time = markers.Where(m => !m.Wait).OrderByDescending(m => m.SelfMs).Take(top).Select(m => m.Shown()),
                    by_allocation = rows.Where(r => r.GcBytes > 0).OrderByDescending(r => r.GcBytes).Take(top).Select(r => r.Shown()),
                    waits = markers.Where(m => m.Wait && m.SelfMs > 0.05).OrderByDescending(m => m.SelfMs).Select(m => new { name = m.Name, ms = Ms(m.SelfMs) }),
                    next = "get_frame frame=<number> path=<marker path> opens one part of the tree.",
                });
            }
        }

        /// <summary>One frame's tree, opened from a path and to a depth, sorted by time or by allocations.</summary>
        internal static object GetFrame(JObject @params)
        {
            var p = new ToolParams(@params);
            if (!HasFrames)
                return new ErrorResponse("The profiler holds no frame: record some with analyze_frames, or load a capture.");
            int frame = p.GetInt("frame") ?? ProfilerDriver.lastFrameIndex, depth = Mathf.Clamp(p.GetInt("depth") ?? DefaultDepth, 1, 50);
            double least = p.GetFloat("min_ms") ?? 0.01f;
            bool byAllocation = p.Get("sort_by") == "allocations";
            int column = byAllocation ? HierarchyFrameDataView.columnGcMemory : HierarchyFrameDataView.columnTotalTime;
            string wanted = p.Get("thread"), path = p.Get("path");
            int thread = FindThread(frame, wanted, out var threads);
            if (thread < 0)
                return new ErrorResponse($"No thread '{wanted}' in frame {frame}.", new { threads });

            using (var view = Open(frame, thread, column))
            {
                if (view == null || !view.valid)
                    return new ErrorResponse($"Frame {frame} is not held: the profiler has {ProfilerDriver.firstFrameIndex} to {ProfilerDriver.lastFrameIndex}.");
                int root = thread == MainThread ? GameRoot(view) : view.GetRootItemID();
                if (!string.IsNullOrEmpty(path) && (root = Find(view, root, path)) == 0)
                    return new ErrorResponse($"'{path}' is not in frame {frame}, thread {view.threadName}.");

                int cursor = Math.Max(0, p.GetInt("cursor") ?? 0), size = Mathf.Clamp(p.GetInt("page_size") ?? 60, 1, MaxRows);
                var lines = new List<object>();
                void Walk(int item, int level)
                {
                    foreach (int child in Children(view, item))
                    {
                        var row = Read(view, child, null);
                        if (byAllocation ? row.GcBytes == 0 : row.TotalMs < least)
                            continue;
                        lines.Add(new { level, name = row.Name, total_ms = Ms(row.TotalMs), self_ms = Ms(row.SelfMs), gc_bytes = row.GcBytes, calls = row.Calls });
                        if (level + 1 < depth)
                            Walk(child, level + 1);
                    }
                }
                Walk(root, 0);
                var data = new Dictionary<string, object>
                {
                    ["frame"] = frame, ["thread"] = view.threadName, ["root"] = view.GetItemName(root),
                    ["markers"] = lines.Skip(cursor).Take(size).ToList(), ["total"] = lines.Count, ["threads"] = threads,
                };
                if (cursor + size < lines.Count)
                    data["next_cursor"] = cursor + size;
                return new SuccessResponse($"Frame {frame}, {view.threadName}: {lines.Count} marker(s) shown to depth {depth}.", data);
            }
        }

        /// <summary>Down the tree by the child that takes most of the time, until no child explains most of it.</summary>
        private static List<Row> HotPath(HierarchyFrameDataView view, int root, double work)
        {
            var path = new List<Row>();
            for (int at = root; ;)
            {
                var next = Children(view, at).Select(c => (Id: c, Row: Read(view, c, null))).Where(c => !c.Row.Wait && !IsProfilers(c.Row.Name))
                    .OrderByDescending(c => c.Row.TotalMs).FirstOrDefault();
                double above = path.Count == 0 ? work : path[path.Count - 1].TotalMs;
                if (next.Row == null || next.Row.TotalMs < above * HotShare)
                    return path;
                path.Add(next.Row);
                at = next.Id;
            }
        }

        private static string Verdict(Frame worst, double usual, double budget, List<Row> hot, List<Row> markers)
        {
            string text = $"Frame {worst.Index} worked {Say(worst.WorkMs)} ms (median {Say(usual)}, budget {Say(budget)}).";
            var own = markers.Where(m => !m.Wait).OrderByDescending(m => m.SelfMs).FirstOrDefault();
            if (worst.GpuMs > worst.WorkMs && worst.GpuMs > budget)
                text += $" The GPU is the limit: {Say(worst.GpuMs)} ms. Look at frame_debugger_analyze.";
            else if (worst.WorkMs <= budget)
                text += " It fits the budget.";
            else if (hot.Count > 0)
                text += $" Most of it is in {string.Join(" > ", hot.Skip(Math.Max(0, hot.Count - 3)).Select(r => r.Name))} ({Say(hot[hot.Count - 1].TotalMs)} ms).";
            else if (own != null)
                text += $" No single cause: the largest is {own.Name}, {Say(own.SelfMs)} ms.";
            if (worst.WaitMs > Math.Max(1, worst.WorkMs) && markers.Where(m => m.Wait).OrderByDescending(m => m.SelfMs).FirstOrDefault() is Row wait)
                text += $" It also waited {Say(worst.WaitMs)} ms, mostly in {wait.Name}.";
            if (worst.GcBytes > 0)
                text += $" It allocated {Say(worst.GcBytes / 1024.0)} KB.";
            return text;
        }

        private static string Often(List<(string Name, int Frames, double MeanMs)> recurring, int slow) =>
            recurring.Count > 0 && recurring[0].Frames > 1
                ? $" In {recurring[0].Frames} of the {slow} slowest frames, {recurring[0].Name} costs the most by itself: {Say(recurring[0].MeanMs)} ms on average."
                : "";

        private static int FindThread(int frame, string wanted, out List<string> names)
        {
            names = new List<string>();
            int found = string.IsNullOrEmpty(wanted) ? MainThread : -1;
            for (int thread = 0; ; thread++)
                using (var view = ProfilerDriver.GetRawFrameDataView(frame, thread))
                {
                    if (view == null || !view.valid)
                        return found;
                    if (names.Count < 12 && !names.Contains(view.threadName))
                        names.Add(view.threadName);
                    if (found < 0 && string.Equals(view.threadName, wanted, StringComparison.OrdinalIgnoreCase))
                        found = thread;
                }
        }
    }
}

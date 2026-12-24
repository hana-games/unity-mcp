using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Editor.Helpers.Internals;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;
using UnityEngine;
using static MCPForUnity.Editor.Tools.Profiler.Frames.FrameReader;

namespace MCPForUnity.Editor.Tools.Profiler.Frames
{
    /// <summary>Profiler captures kept as files, in the folder Unity's own Profiler window uses, and compared.</summary>
    internal static class CaptureOps
    {
        private const string Folder = "ProfilerCaptures";
        private const int MostFrames = 300;

        internal static object Save(JObject @params)
        {
            if (!HasFrames)
                return new ErrorResponse("The profiler holds no frame to save.");
            string path = Resolve(new ToolParams(@params).Get("capture_path") ?? $"capture_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            ProfilerDriver.SaveProfile(path);
            if (!File.Exists(path))
                return new ErrorResponse($"Unity could not save the capture to {path}.");
            return new SuccessResponse($"Saved {Indexes(int.MaxValue).Count()} frame(s).", new { path, mb = Size(path) });
        }

        internal static object Load(JObject @params)
        {
            string path = Resolve(new ToolParams(@params).Get("capture_path") ?? "");
            if (!File.Exists(path))
                return new ErrorResponse($"Capture not found: {path}");
            if (!ProfilerDriver.LoadProfile(path, false))
                return new ErrorResponse($"Unity could not read the capture {path}.");
            return new SuccessResponse($"Loaded {Indexes(int.MaxValue).Count()} frame(s): analyze_frames reads them.",
                new { path, first_frame = ProfilerDriver.firstFrameIndex, last_frame = ProfilerDriver.lastFrameIndex });
        }

        internal static object List(JObject @params)
        {
            string folder = Path.Combine(Project, Folder);
            var files = Directory.Exists(folder)
                ? new DirectoryInfo(folder).GetFiles().Where(f => f.Extension == ".data" || f.Extension == ".raw").OrderByDescending(f => f.LastWriteTimeUtc)
                : Enumerable.Empty<FileInfo>();
            var rows = files.Select(f => new { path = f.FullName, mb = Size(f.FullName), saved = f.LastWriteTimeUtc.ToString("o") }).ToList();
            return new SuccessResponse($"{rows.Count} capture(s).", new { folder, captures = rows });
        }

        /// <summary>What got slower or faster between two captures, marker by marker. The second one stays loaded.</summary>
        internal static object Compare(JObject @params)
        {
            var p = new ToolParams(@params);
            string a = Resolve(p.Get("capture_a") ?? ""), b = Resolve(p.Get("capture_b") ?? "");
            foreach (string path in new[] { a, b })
                if (!File.Exists(path))
                    return new ErrorResponse($"Capture not found: {path}");
            if (Average(a) is not Dictionary<string, Row> before || Average(b) is not Dictionary<string, Row> after)
                return new ErrorResponse("One of the captures holds no readable frame.");
            int top = Mathf.Clamp(p.GetInt("top") ?? 15, 1, 100);
            var changes = before.Keys.Union(after.Keys).Select(name =>
            {
                before.TryGetValue(name, out var was);
                after.TryGetValue(name, out var now);
                return new
                {
                    name,
                    before_ms = Ms(was?.SelfMs ?? 0), after_ms = Ms(now?.SelfMs ?? 0), change_ms = Ms((now?.SelfMs ?? 0) - (was?.SelfMs ?? 0)),
                    change_gc_bytes = (now?.GcBytes ?? 0) - (was?.GcBytes ?? 0), wait = (now ?? was).Wait,
                };
            }).Where(c => !c.wait).ToList();
            double work = changes.Sum(c => c.change_ms);
            var most = changes.OrderByDescending(c => Math.Abs(c.change_ms)).First();
            return new SuccessResponse($"The second capture works {(work >= 0 ? "+" : "")}{Say(work)} ms per frame. The most changed: {most.name}, " +
                                       $"{Say(most.before_ms)} to {Say(most.after_ms)} ms.", new
            {
                change_ms_per_frame = Ms(work),
                slower = changes.Where(c => c.change_ms > 0.005).OrderByDescending(c => c.change_ms).Take(top),
                faster = changes.Where(c => c.change_ms < -0.005).OrderBy(c => c.change_ms).Take(top),
                loaded = b,
            });
        }

        /// <summary>
        /// Opens Unity's Profiler in a process of its own, where its window costs the editor nothing. That process has no bridge:
        /// what it saves is read here with capture_load.
        /// </summary>
        /// <summary>Not by its menu: that one asks for a confirmation, and the editor would wait for somebody to click.</summary>
        internal static object OpenStandalone(JObject @params)
        {
            if (StandaloneProfilerApi.Refusal is string changed)
                return new ErrorResponse(changed);
            StandaloneProfilerApi.Launch();
            return new SuccessResponse("The Profiler opens in its own process. Its captures are read here with capture_load.", new { folder = Path.Combine(Project, Folder) });
        }

        private static Dictionary<string, Row> Average(string path)
        {
            if (!ProfilerDriver.LoadProfile(path, false))
                return null;
            var sums = new Dictionary<string, Row>();
            var frames = Indexes(MostFrames).ToList();
            foreach (int index in frames)
                using (var view = Open(index, MainThread, HierarchyFrameDataView.columnDontSort))
                {
                    if (view == null || !view.valid)
                        continue;
                    foreach (var row in ByMarker(Below(view, GameRoot(view))))
                    {
                        if (!sums.TryGetValue(row.Name, out var sum))
                            sums[row.Name] = sum = new Row { Name = row.Name, Wait = row.Wait };
                        sum.SelfMs += row.SelfMs / frames.Count;
                        sum.GcBytes += row.GcBytes / frames.Count;
                    }
                }
            return sums.Count == 0 ? null : sums;
        }

        private static string Project => Path.GetDirectoryName(Application.dataPath);

        private static double Size(string path) => Math.Round(new FileInfo(path).Length / 1048576.0, 2);

        /// <summary>A bare name is a capture of the project's folder; Unity saves as .data.</summary>
        private static string Resolve(string path)
        {
            if (string.IsNullOrEmpty(path))
                return "";
            if (!Path.HasExtension(path))
                path += ".data";
            return Path.IsPathRooted(path) ? path : Path.Combine(Project, path.IndexOfAny(new[] { '/', '\\' }) < 0 ? Path.Combine(Folder, path) : path);
        }
    }
}

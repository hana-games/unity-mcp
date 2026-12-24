using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MCPForUnity.Editor.Helpers;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace MCPForUnity.Editor.Tools.Profiler.Memory
{
    /// <summary>Snapshots read as answers. The reading runs beside the editor, which goes on working meanwhile.</summary>
    internal static class MemoryAnalysisOps
    {
        private const int DefaultTop = 10, MaxTop = 100, DefaultPage = 50, MaxPage = 500;
        private static readonly object Gate = new object();
        private static Snapshot _last;

        static MemoryAnalysisOps()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Release;
        }

        /// <summary>What fills the memory: takes a snapshot first when none is named.</summary>
        internal static async Task<object> AnalyzeAsync(JObject @params)
        {
            var p = new ToolParams(@params);
            int top = Mathf.Clamp(p.GetInt("top") ?? DefaultTop, 1, MaxTop);
            bool withEditor = p.GetBool("include_editor");
            string path = p.Get("snapshot_path");
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                object taken = await MemorySnapshotOps.TakeSnapshotAsync(@params);
                if (taken is ErrorResponse)
                    return taken;
                path = JObject.FromObject(((SuccessResponse)taken).Data).Value<string>("path");
            }
            return await ReadAsync(path, snapshot => Report(snapshot, top, withEditor));
        }

        private static object Report(Snapshot snapshot, int top, bool withEditor)
        {
            var types = snapshot.NativeByType(withEditor).OrderByDescending(t => t.Bytes).ToList();
            var scripts = snapshot.ManagedByType().OrderByDescending(t => t.Bytes).ToList();
            var duplicates = snapshot.Duplicates(top, withEditor, out long wasted).ToList();
            long shown = types.Sum(t => t.Bytes), used = scripts.Sum(t => t.Bytes);
            string summary = $"Engine objects: {types.Sum(t => t.Count)} using {Said(shown)} MB" +
                             (types.Count > 0 ? $", mostly {types[0].Name} ({types[0].Count}, {Said(types[0].Bytes)} MB)" : "") +
                             $". Scripts: {scripts.Sum(t => t.Count)} objects using {Said(used)} MB of a {Said(snapshot.Managed?.HeapBytes ?? 0)} MB heap.";
            if (duplicates.Count > 0)
                summary += $" Duplicates waste {Said(wasted)} MB.";
            return new SuccessResponse(summary, new
            {
                snapshot = snapshot.Path,
                engine_objects = new
                {
                    count = types.Sum(t => t.Count),
                    mb = Snapshot.Mb(shown),
                    by_type = types.Take(top).Select(Row),
                    biggest = snapshot.Find(null, null, withEditor).Take(top).Select(snapshot.Row),
                },
                duplicates = new { wasted_mb = Snapshot.Mb(wasted), items = duplicates },
                scripts = new
                {
                    objects = scripts.Sum(t => t.Count),
                    used_mb = Snapshot.Mb(used),
                    heap_mb = Snapshot.Mb(snapshot.Managed?.HeapBytes ?? 0),
                    complete = snapshot.Managed?.Complete ?? false,
                    by_type = scripts.Take(top).Select(Row),
                },
                engine_areas = snapshot.Areas().OrderByDescending(a => a.Bytes).Take(top).Select(Row),
                editor_objects_left_out = withEditor ? 0 : snapshot.NativeCount - types.Sum(t => t.Count),
                next = "memory_holders object=<number> says what keeps one alive; memory_objects type=<type> lists them all.",
            });
        }

        internal static Task<object> ObjectsAsync(JObject @params) => WithSnapshotAsync(@params, (snapshot, p) =>
        {
            int size = Mathf.Clamp(p.GetInt("page_size") ?? DefaultPage, 1, MaxPage), cursor = Math.Max(0, p.GetInt("cursor") ?? 0);
            var found = snapshot.Find(p.Get("type"), p.Get("name"), p.GetBool("include_editor"));
            var data = new Dictionary<string, object>
            {
                ["objects"] = found.Skip(cursor).Take(size).Select(snapshot.Row).ToList(),
                ["total"] = found.Count,
            };
            if (cursor + size < found.Count)
                data["next_cursor"] = cursor + size;
            return new SuccessResponse($"{found.Count} object(s), the biggest first.", data);
        });

        internal static Task<object> HoldersAsync(JObject @params) => WithSnapshotAsync(@params, (snapshot, p) =>
        {
            string wanted = p.Get("object");
            int index = int.TryParse(wanted, out int number) ? number : snapshot.Find(p.Get("type"), wanted, true).DefaultIfEmpty(-1).First();
            if (string.IsNullOrEmpty(wanted) || index < 0 || index >= snapshot.NativeCount)
                return new ErrorResponse("'object' must be an object's number from memory_analyze or memory_objects, or its name.");
            object held = snapshot.Holders(index, out string verdict);
            return new SuccessResponse(verdict, held);
        });

        /// <summary>What appeared, grew or went between two snapshots, by type.</summary>
        internal static async Task<object> CompareAsync(JObject @params)
        {
            var p = new ToolParams(@params);
            var a = p.GetRequired("snapshot_a");
            var b = p.GetRequired("snapshot_b");
            if (!a.IsSuccess || !b.IsSuccess)
                return new ErrorResponse(a.IsSuccess ? b.ErrorMessage : a.ErrorMessage);
            foreach (string path in new[] { a.Value, b.Value })
                if (!File.Exists(path))
                    return new ErrorResponse($"Snapshot file not found: {path}");
            int top = Mathf.Clamp(p.GetInt("top") ?? DefaultTop, 1, MaxTop);
            bool withEditor = p.GetBool("include_editor");

            return await Task.Run<object>(() =>
            {
                // Two files, two readers: together they take the time of one.
                var reading = Task.Run(() => TotalsOf(a.Value, withEditor));
                var (engineAfter, scriptsAfter, afterWhole) = TotalsOf(b.Value, withEditor);
                var (engineBefore, scriptsBefore, beforeWhole) = reading.GetAwaiter().GetResult();
                bool whole = beforeWhole && afterWhole;
                long engine = engineAfter.Sum(t => t.Bytes) - engineBefore.Sum(t => t.Bytes);
                long scripts = scriptsAfter.Sum(t => t.Bytes) - scriptsBefore.Sum(t => t.Bytes);
                var engineRows = Changes(engineBefore, engineAfter).ToList();
                string summary = $"Engine objects {Signed(engine)} MB, " +
                                 (whole ? $"scripts {Signed(scripts)} MB." : "scripts not compared: one of the snapshots could not be read to its end in time.");
                if (engineRows.Count > 0)
                    summary += $" The most changed: {engineRows[0].Name}, {engineRows[0].Count:+0;-0;0} object(s), {Signed(engineRows[0].Bytes)} MB.";
                return new SuccessResponse(summary, new
                {
                    engine_mb = Snapshot.Mb(engine),
                    scripts_mb = whole ? Snapshot.Mb(scripts) : (double?)null,
                    engine_types = engineRows.Take(top).Select(Row),
                    script_types = whole ? Changes(scriptsBefore, scriptsAfter).Take(top).Select(Row) : null,
                });
            });
        }

        private static (List<Snapshot.Totals> Engine, List<Snapshot.Totals> Scripts, bool Whole) TotalsOf(string path, bool withEditor)
        {
            using (var snapshot = new Snapshot(path))
                return (snapshot.NativeByType(withEditor).ToList(), snapshot.ManagedByType().ToList(), snapshot.Managed?.Complete ?? false);
        }

        private static IEnumerable<Snapshot.Totals> Changes(List<Snapshot.Totals> before, List<Snapshot.Totals> after)
        {
            var old = Merge(before);
            var now = Merge(after);
            return old.Keys.Union(now.Keys).Select(name =>
            {
                old.TryGetValue(name, out var was);
                now.TryGetValue(name, out var since);
                return new Snapshot.Totals { Name = name, Count = since.Count - was.Count, Bytes = since.Bytes - was.Bytes };
            }).Where(t => t.Bytes != 0 || t.Count != 0).OrderByDescending(t => Math.Abs(t.Bytes));
        }

        private static Dictionary<string, (int Count, long Bytes)> Merge(IEnumerable<Snapshot.Totals> types) =>
            types.GroupBy(t => t.Name).ToDictionary(g => g.Key, g => (g.Sum(t => t.Count), g.Sum(t => t.Bytes)));

        private static object Row(Snapshot.Totals t) => new { name = t.Name, count = t.Count, mb = Snapshot.Mb(t.Bytes) };

        private static string Said(long bytes) => Snapshot.Mb(bytes).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        private static string Signed(long bytes) => Snapshot.Mb(bytes).ToString("+0.##;-0.##;0", System.Globalization.CultureInfo.InvariantCulture);

        private static Task<object> WithSnapshotAsync(JObject @params, Func<Snapshot, ToolParams, object> answer)
        {
            var p = new ToolParams(@params);
            string path = p.Get("snapshot_path") ?? _last?.Path;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return Task.FromResult<object>(new ErrorResponse("No snapshot: run memory_analyze first, or name one with 'snapshot_path'."));
            return ReadAsync(path, snapshot => answer(snapshot, p));
        }

        /// <summary>The last snapshot stays open: the questions that follow an analysis are about the same one.</summary>
        private static Task<object> ReadAsync(string path, Func<Snapshot, object> answer) => Task.Run(() =>
        {
            lock (Gate)
            {
                if (_last == null || _last.Path != path || _last.Written != File.GetLastWriteTimeUtc(path))
                {
                    _last?.Dispose();
                    _last = null;
                    _last = new Snapshot(path);
                }
                return answer(_last);
            }
        });

        private static void Release()
        {
            lock (Gate)
            {
                _last?.Dispose();
                _last = null;
            }
        }
    }
}

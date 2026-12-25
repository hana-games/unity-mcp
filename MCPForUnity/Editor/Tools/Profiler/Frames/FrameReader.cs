using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace MCPForUnity.Editor.Tools.Profiler.Frames
{
    /// <summary>The frames the profiler holds, recorded here, received from a player or loaded from a file.</summary>
    internal static class FrameReader
    {
        internal const int MainThread = 0;
        private const string GameLoop = "PlayerLoop", Allocation = "GC.Alloc";
        private const int PathNames = 3;

        /// <summary>Where the thread waits for something else besides the markers named "WaitFor...": their time is not the frame's own work.</summary>
        private static readonly string[] Waits = { "Gfx.PresentFrame", "Idle" };

        internal sealed class Row
        {
            internal string Name;
            internal string Path;
            internal double SelfMs, TotalMs;
            /// <summary>Allocated by the marker itself, not by one below it.</summary>
            internal long GcBytes;
            internal int Calls;
            internal bool Wait;

            internal object Shown() => new { name = Name, path = Tail(Path), self_ms = Ms(SelfMs), total_ms = Ms(TotalMs), gc_bytes = GcBytes, calls = Calls };
        }

        /// <summary>The end of a path: enough for get_frame to find it, and short to read.</summary>
        private static string Tail(string path)
        {
            string[] names = path.Split('/');
            return names.Length <= PathNames ? path : string.Join("/", names, names.Length - PathNames, PathNames);
        }

        /// <summary>A marker by its path from the item, or from anywhere below it: the costliest when several fit. 0 when none does.</summary>
        internal static int Find(HierarchyFrameDataView view, int root, string path)
        {
            string[] names = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            int whole = Find(view, root, names, (name, wanted) => name == wanted);
            return whole != 0 ? whole : Find(view, root, names, (name, wanted) => name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static int Find(HierarchyFrameDataView view, int root, string[] names, Func<string, string, bool> fits)
        {
            int best = 0;
            void Look(int item)
            {
                foreach (int child in Children(view, item))
                {
                    if (Follow(child) is int end && end != 0 && (best == 0 || Total(end) > Total(best)))
                        best = end;
                    Look(child);
                }
            }
            int Follow(int item)
            {
                for (int i = 0; i < names.Length; i++)
                {
                    if (i > 0)
                        item = Children(view, item).FirstOrDefault(c => fits(view.GetItemName(c), names[i]));
                    if (item == 0 || !fits(view.GetItemName(item), names[i]))
                        return 0;
                }
                return item;
            }
            float Total(int item) => view.GetItemColumnDataAsFloat(item, HierarchyFrameDataView.columnTotalTime);

            if (Children(view, root).Select(Follow).FirstOrDefault(end => end != 0) is int direct && direct != 0)
                return direct;
            Look(root);
            return best;
        }

        internal static bool HasFrames => ProfilerDriver.lastFrameIndex >= 0 && ProfilerDriver.firstFrameIndex >= 0;

        internal static IEnumerable<int> Indexes(int most)
        {
            int last = ProfilerDriver.lastFrameIndex, first = Math.Max(ProfilerDriver.firstFrameIndex, last - most + 1);
            return HasFrames ? Enumerable.Range(first, last - first + 1) : Enumerable.Empty<int>();
        }

        /// <summary>One thread of a frame, the same markers under the same parent counted together.</summary>
        internal static HierarchyFrameDataView Open(int frame, int thread, int sortColumn) => ProfilerDriver.GetHierarchyFrameDataView(
            frame, thread, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, sortColumn, false);

        /// <summary>Where the game is in the frame: its loop, or the whole frame when there is none.</summary>
        internal static int GameRoot(HierarchyFrameDataView view)
        {
            int root = view.GetRootItemID();
            var level = new List<int> { root };
            for (int depth = 0; depth < 3; depth++)
            {
                level = level.SelectMany(item => Children(view, item)).ToList();
                foreach (int item in level)
                    if (view.GetItemName(item) == GameLoop)
                        return Children(view, item).Any() ? item : root;
            }
            return root;
        }

        internal sealed class Frame
        {
            internal int Index;
            internal bool Game;
            internal double WorkMs, WaitMs, GpuMs, ProfilerMs;
            internal long GcBytes;
        }

        private enum Kind { Work, Wait, Profiler, Loop, Allocation }

        /// <summary>
        /// The totals of a run of frames, straight from their samples: building the tree of each would take seconds. When the game
        /// runs in most of them, only its loop counts, and frames without it are the editor's own.
        /// </summary>
        internal static List<Frame> Measure(IEnumerable<int> indexes)
        {
            var kinds = new Dictionary<int, Kind>();
            var frames = indexes.Select(index => Measure(index, kinds)).Where(frame => frame != null).ToList();
            return frames.Count(frame => frame.Game) * 2 >= frames.Count ? frames.Where(frame => frame.Game).ToList() : frames;
        }

        private static Kind KindOf(RawFrameDataView view, int sample, Dictionary<int, Kind> kinds)
        {
            int marker = view.GetSampleMarkerId(sample);
            if (kinds.TryGetValue(marker, out var known))
                return known;
            string name = view.GetSampleName(sample);
            return kinds[marker] = name == GameLoop ? Kind.Loop : name == Allocation ? Kind.Allocation
                : IsProfilers(name) ? Kind.Profiler : IsWait(name) ? Kind.Wait : Kind.Work;
        }

        /// <summary>
        /// What costs the most, by itself, in each of these frames, and in how many: one slow frame may be an accident of the
        /// computer, a cause that comes back is the game's.
        /// </summary>
        internal static List<(string Name, int Frames, double MeanMs)> Recurring(IEnumerable<int> indexes)
        {
            var kinds = new Dictionary<int, Kind>();
            return indexes.Select(index => Costliest(index, kinds)).Where(found => found.Name != null).GroupBy(found => found.Name)
                .Select(g => (g.Key, g.Count(), g.Average(found => found.Ms))).OrderByDescending(r => r.Item2).ThenByDescending(r => r.Item3).ToList();
        }

        private static (string Name, double Ms) Costliest(int index, Dictionary<int, Kind> kinds)
        {
            using (var view = ProfilerDriver.GetRawFrameDataView(index, MainThread))
            {
                if (view == null || !view.valid)
                    return default;
                var own = new Dictionary<int, (double Ms, int Sample)>();
                bool game = Enumerable.Range(0, view.sampleCount).Any(i => KindOf(view, i, kinds) == Kind.Loop);
                int gameEnd = game ? -1 : int.MaxValue;
                for (int i = 0; i < view.sampleCount; i++)
                {
                    int end = i + view.GetSampleChildrenCountRecursive(i);
                    var kind = KindOf(view, i, kinds);
                    if (kind == Kind.Loop && i > gameEnd)
                        gameEnd = end;
                    if (i > gameEnd)
                        continue;
                    if (kind == Kind.Profiler)
                        i = end;
                    if (kind != Kind.Work)
                        continue;
                    double ms = view.GetSampleTimeMs(i);
                    for (int child = i + 1; child <= end; child += 1 + view.GetSampleChildrenCountRecursive(child))
                        ms -= view.GetSampleTimeMs(child);
                    int marker = view.GetSampleMarkerId(i);
                    own.TryGetValue(marker, out var sum);
                    own[marker] = (sum.Ms + ms, i);
                }
                if (own.Count == 0)
                    return default;
                var most = own.Values.OrderByDescending(v => v.Ms).First();
                return (view.GetSampleName(most.Sample), most.Ms);
            }
        }

        private static Frame Measure(int index, Dictionary<int, Kind> kinds)
        {
            using (var view = ProfilerDriver.GetRawFrameDataView(index, MainThread))
            {
                if (view == null || !view.valid)
                    return null;
                var frame = new Frame { Index = index, GpuMs = view.frameGpuTimeMs };
                double total = 0;
                int gameEnd = -1;
                for (int i = 0; i < view.sampleCount; i++)
                    if (KindOf(view, i, kinds) == Kind.Loop)
                    {
                        frame.Game = true;
                        break;
                    }
                for (int i = 0; i < view.sampleCount; i++)
                {
                    var kind = KindOf(view, i, kinds);
                    int end = i + view.GetSampleChildrenCountRecursive(i);
                    if (kind == Kind.Loop && i > gameEnd)
                    {
                        gameEnd = end;
                        total += view.GetSampleTimeMs(i);
                    }
                    if (frame.Game && i > gameEnd)
                        continue;
                    if (kind == Kind.Allocation && view.GetSampleMetadataCount(i) > 0)
                        frame.GcBytes += view.GetSampleMetadataAsLong(i, 0);
                    else if (kind == Kind.Profiler)
                    {
                        frame.ProfilerMs += view.GetSampleTimeMs(i);
                        i = end;
                    }
                    else if (kind == Kind.Wait)
                    {
                        frame.WaitMs += view.GetSampleTimeMs(i);
                        for (int child = i + 1; child <= end; child += 1 + view.GetSampleChildrenCountRecursive(child))
                            frame.WaitMs -= view.GetSampleTimeMs(child);
                    }
                }
                frame.WorkMs = Math.Max(0, (frame.Game ? total : view.frameTimeMs) - frame.WaitMs - frame.ProfilerMs);
                return frame;
            }
        }

        internal static List<int> Children(HierarchyFrameDataView view, int item)
        {
            var children = new List<int>();
            view.GetItemChildren(item, children);
            return children;
        }

        internal static Row Read(HierarchyFrameDataView view, int item, string path) => new Row
        {
            Name = view.GetItemName(item),
            Path = path,
            SelfMs = view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnSelfTime),
            TotalMs = view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnTotalTime),
            GcBytes = (long)view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnGcMemory),
            Calls = (int)view.GetItemColumnDataAsDouble(item, HierarchyFrameDataView.columnCalls),
            Wait = IsWait(view.GetItemName(item)),
        };

        internal static bool IsWait(string name) => name.IndexOf("WaitFor", StringComparison.Ordinal) >= 0 || name.IndexOf("WaitOn", StringComparison.Ordinal) >= 0 || Array.IndexOf(Waits, name) >= 0;

        /// <summary>What the profiler itself costs in the frame it records, such as its screenshot: nobody's to repair.</summary>
        internal static bool IsProfilers(string name) => name.StartsWith("Profiler.", StringComparison.Ordinal);

        /// <summary>Every marker below an item, with the path that leads to it, the profiler's own left out.</summary>
        internal static List<Row> Below(HierarchyFrameDataView view, int root)
        {
            var rows = new List<Row>();
            long Walk(int item, string path)
            {
                long below = 0;
                foreach (int child in Children(view, item))
                {
                    string name = view.GetItemName(child), at = path == null ? name : path + "/" + name;
                    var row = Read(view, child, at);
                    if (IsProfilers(name))
                    {
                        below += row.GcBytes;
                        continue;
                    }
                    if (name == Allocation)
                        continue;
                    below += row.GcBytes;
                    rows.Add(row);
                    row.GcBytes -= Walk(child, at);
                }
                return below;
            }
            Walk(root, null);
            return rows;
        }

        /// <summary>The same marker wherever it was called from.</summary>
        internal static List<Row> ByMarker(IEnumerable<Row> rows) => rows.GroupBy(r => r.Name).Select(g => new Row
        {
            Name = g.Key,
            Path = g.OrderByDescending(r => r.SelfMs).First().Path,
            SelfMs = g.Sum(r => r.SelfMs),
            TotalMs = Math.Max(g.Max(r => r.TotalMs), g.Sum(r => r.SelfMs)),
            GcBytes = g.Sum(r => r.GcBytes),
            Calls = g.Sum(r => r.Calls),
            Wait = g.First().Wait,
        }).ToList();

        /// <summary>For a sentence, with a point whatever the computer's language.</summary>
        internal static string Say(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

        internal static double Ms(double value) => Math.Round(value, 3);
    }
}

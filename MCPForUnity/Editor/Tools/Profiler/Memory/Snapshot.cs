using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Entry = MCPForUnity.Editor.Tools.Profiler.Memory.SnapshotFile.Entry;

namespace MCPForUnity.Editor.Tools.Profiler.Memory
{
    /// <summary>A snapshot answering questions: what fills the memory, what is there twice, what keeps an object alive.</summary>
    internal sealed class Snapshot : IDisposable
    {
        private const int HiddenFromTheGame = 1 | 4 | 16; // HideInHierarchy, DontSaveInEditor, DontSaveInBuild: the editor's own.
        private const int LongestPath = 12, MostReferrers = 20;
        private const long SmallestDuplicate = 4096;

        private readonly SnapshotFile _file;
        private readonly string[] _typeNames, _names;
        private readonly int[] _types, _hide;
        private readonly ulong[] _ids, _addresses, _sizes;
        private readonly Lazy<ManagedHeap> _managed;
        private readonly Lazy<ILookup<ulong, ulong>> _referrers;

        internal readonly string Path;
        internal readonly DateTime Written;

        internal Snapshot(string path)
        {
            Path = path;
            Written = File.GetLastWriteTimeUtc(path);
            _file = new SnapshotFile(path);
            _typeNames = _file.Texts(Entry.NativeTypeName);
            _names = _file.Texts(Entry.ObjectName);
            _types = _file.Array<int>(Entry.ObjectType);
            _hide = _file.Array<int>(Entry.ObjectHideFlags);
            _ids = _file.Ids(Entry.ObjectId);
            _addresses = _file.Array<ulong>(Entry.ObjectAddress);
            _sizes = _file.Array<ulong>(Entry.ObjectSize);
            _managed = new Lazy<ManagedHeap>(() => _file.Has(Entry.HeapBytes) ? new ManagedHeap(_file) : null);
            _referrers = new Lazy<ILookup<ulong, ulong>>(() =>
            {
                ulong[] from = _file.Ids(Entry.ConnectionFrom), to = _file.Ids(Entry.ConnectionTo);
                return Enumerable.Range(0, from.Length).ToLookup(i => to[i], i => from[i]);
            });
        }

        internal sealed class Totals
        {
            internal string Name;
            internal int Count;
            internal long Bytes;
        }

        internal int NativeCount => _types.Length;

        internal long NativeBytes => _sizes.Sum(size => (long)size);

        internal ManagedHeap Managed => _managed.Value;

        /// <summary>An object of the editor rather than of the game: Unity marks it as hidden or never saved.</summary>
        internal bool IsEditors(int index) => (_hide[index] & HiddenFromTheGame) != 0;

        internal IEnumerable<Totals> NativeByType(bool withEditor) => Shown(withEditor).GroupBy(i => _types[i])
            .Select(g => new Totals { Name = _typeNames[g.Key], Count = g.Count(), Bytes = g.Sum(i => (long)_sizes[i]) });

        internal IEnumerable<Totals> ManagedByType() => Managed == null
            ? Enumerable.Empty<Totals>()
            : Managed.Objects.GroupBy(o => o.Type).Select(g => new Totals { Name = Managed.TypeNames[g.Key], Count = g.Count(), Bytes = g.Sum(o => o.Size) });

        /// <summary>The engine's own areas (rendering, audio, scripting...), by what is allocated under each.</summary>
        internal IEnumerable<Totals> Areas()
        {
            string[] areas = _file.Texts(Entry.RootArea);
            ulong[] sizes = _file.Array<ulong>(Entry.RootSize);
            return Enumerable.Range(0, areas.Length).GroupBy(i => areas[i])
                .Select(g => new Totals { Name = g.Key, Count = g.Count(), Bytes = g.Sum(i => (long)sizes[i]) });
        }

        internal List<int> Find(string type, string name, bool withEditor) => Shown(withEditor)
            .Where(i => string.IsNullOrEmpty(type) || string.Equals(_typeNames[_types[i]], type, StringComparison.OrdinalIgnoreCase))
            .Where(i => string.IsNullOrEmpty(name) || _names[i].IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderByDescending(i => _sizes[i]).ToList();

        internal object Row(int index) => new
        {
            @object = index,
            name = _names[index],
            type = _typeNames[_types[index]],
            size_kb = Kb((long)_sizes[index]),
        };

        /// <summary>The same thing loaded several times: one name, one type, one size.</summary>
        internal IEnumerable<object> Duplicates(int top, bool withEditor, out long wasted)
        {
            var groups = Shown(withEditor).Where(i => _names[i].Length > 0 && (long)_sizes[i] >= SmallestDuplicate)
                .GroupBy(i => (_types[i], _names[i], _sizes[i])).Where(g => g.Count() > 1)
                .Select(g => new { First = g.First(), Count = g.Count(), Wasted = (long)g.Key.Item3 * (g.Count() - 1) })
                .OrderByDescending(g => g.Wasted).ToList();
            wasted = groups.Sum(g => g.Wasted);
            return groups.Take(top).Select(g => (object)new
            {
                @object = g.First,
                name = _names[g.First],
                type = _typeNames[_types[g.First]],
                copies = g.Count,
                wasted_kb = Kb(g.Wasted),
            }).ToList();
        }

        /// <summary>What keeps an object alive: the engine objects that refer to it, and the scripts' path from a root down to it.</summary>
        internal object Holders(int index, out string verdict)
        {
            var byId = new Dictionary<ulong, int>();
            for (int i = 0; i < _ids.Length; i++)
                byId[_ids[i]] = i;
            var referrers = _referrers.Value[_ids[index]].Where(byId.ContainsKey).Select(id => byId[id]).Where(i => i != index).Distinct().ToList();
            List<string> path = null;
            if (Managed != null && Managed.ByNativeAddress.TryGetValue(_addresses[index], out int shell))
                path = PathTo(shell);
            verdict = Verdict(referrers, path);
            return new
            {
                item = Row(index),
                referred_by = referrers.Take(MostReferrers).Select(Row),
                referrers = referrers.Count,
                script_path = path,
            };
        }

        private string Verdict(List<int> referrers, List<string> path)
        {
            if (path != null && path[0].StartsWith("static "))
                return $"Scripts keep it alive, from {path[0]}.";
            if (referrers.Count > 0)
                return $"The engine keeps it alive: {_typeNames[_types[referrers[0]]]} '{_names[referrers[0]]}' refers to it.";
            return path != null
                ? $"Only {path[0]} leads to it: nothing else refers to it, so Resources.UnloadUnusedAssets or Destroy may free it."
                : "Nothing in the snapshot refers to it: it was loaded or created, and never destroyed.";
        }

        private List<string> PathTo(int found)
        {
            var path = new List<string>();
            for (int at = found; at != ManagedHeap.NoOne && path.Count < LongestPath; at = Managed.Objects[at].Holder)
            {
                var item = Managed.Objects[at];
                path.Insert(0, Managed.Describe(item.Holder, item.HolderField, item.HolderSlot));
            }
            return path;
        }

        private IEnumerable<int> Shown(bool withEditor) =>
            Enumerable.Range(0, _types.Length).Where(i => withEditor || !IsEditors(i));

        internal static double Kb(long bytes) => Math.Round(bytes / 1024.0, 1);

        internal static double Mb(long bytes) => Math.Round(bytes / 1048576.0, 2);

        public void Dispose() => _file.Dispose();
    }
}

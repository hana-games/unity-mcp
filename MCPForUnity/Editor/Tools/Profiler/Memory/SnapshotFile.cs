using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;

namespace MCPForUnity.Editor.Tools.Profiler.Memory
{
    /// <summary>
    /// A .snap file, read where it lies on the disk: a snapshot weighs hundreds of megabytes, so only what is asked for is
    /// loaded. The layout is the one the Memory Profiler package reads: a footer leads to a directory of entries, each of them an
    /// array kept in a block, each block cut in chunks.
    /// </summary>
    internal sealed class SnapshotFile : IDisposable
    {
        /// <summary>Unity's own numbers for the arrays read here.</summary>
        internal enum Entry
        {
            Version = 0, RecordDate = 1, CaptureFlags = 3, VirtualMachine = 4,
            NativeTypeName = 5,
            ObjectType = 7, ObjectHideFlags = 8, ObjectId = 10, ObjectName = 11, ObjectAddress = 12, ObjectSize = 13, ObjectRoot = 14,
            HandleTarget = 15, ConnectionFrom = 16, ConnectionTo = 17,
            HeapStart = 18, HeapBytes = 19,
            TypeFlags = 22, TypeName = 23, TypeFields = 25, TypeStatics = 26, TypeBase = 27, TypeSize = 28, TypeAddress = 29, TypeIndex = 30,
            FieldOffset = 31, FieldType = 32, FieldName = 33, FieldStatic = 34,
            RootId = 35, RootArea = 36, RootName = 37, RootSize = 38,
        }

        private const uint HeadMark = 0xAEABCDCD, DirectoryMark = 0xCDCDAEAB, FootMark = 0xABCDCDAE;
        private const int Single = 1, Constant = 2, Dynamic = 3;

        private struct Chapter
        {
            internal int Format, Block;
            internal long Count, ElementSize, Offset, ListOffsets;
        }

        private struct Block
        {
            internal long ChunkSize;
            internal long[] Chunks;
        }

        private readonly MemoryMappedFile _file;
        private readonly MemoryMappedViewAccessor _view;
        private readonly IntPtr _start; // The view's own address: a crawl reads millions of pointers, one call each is what costs.
        private readonly long _length;
        private readonly Chapter[] _chapters;
        private readonly Block[] _blocks;

        internal SnapshotFile(string path)
        {
            long length = new FileInfo(path).Length;
            _file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            _view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            _start = new IntPtr(_view.SafeMemoryMappedViewHandle.DangerousGetHandle().ToInt64() + _view.PointerOffset);
            _length = length;
            if (length < 32 || _view.ReadUInt32(0) != HeadMark || _view.ReadUInt32(length - 4) != FootMark)
                throw new InvalidDataException($"'{Path.GetFileName(path)}' is not a complete memory snapshot.");

            long directory = _view.ReadInt64(length - 12);
            if (_view.ReadUInt32(directory) != DirectoryMark)
                throw new InvalidDataException($"'{Path.GetFileName(path)}' has a directory this version cannot read.");
            long blocks = _view.ReadInt64(directory + 8);
            _chapters = new Chapter[_view.ReadUInt32(directory + 16)];
            for (int i = 0; i < _chapters.Length; i++)
                _chapters[i] = ReadChapter(_view.ReadInt64(directory + 20 + i * 8L));

            _blocks = new Block[_view.ReadUInt32(blocks + 4)];
            for (int i = 0; i < _blocks.Length; i++)
            {
                long at = _view.ReadInt64(blocks + 8 + i * 8L), size = _view.ReadInt64(at), total = _view.ReadInt64(at + 8);
                var chunks = new long[size == 0 ? 0 : (total + size - 1) / size];
                _view.ReadArray(at + 16, chunks, 0, chunks.Length);
                _blocks[i] = new Block { ChunkSize = size, Chunks = chunks };
            }
        }

        private Chapter ReadChapter(long at)
        {
            if (at == 0)
                return default;
            var chapter = new Chapter { Format = _view.ReadUInt16(at), Block = (int)_view.ReadUInt32(at + 2) };
            long meta = _view.ReadUInt32(at + 6);
            switch (chapter.Format)
            {
                case Single: chapter.Count = 1; chapter.ElementSize = meta; chapter.Offset = _view.ReadInt64(at + 10); break;
                case Constant: chapter.ElementSize = meta; chapter.Count = _view.ReadUInt32(at + 10); break;
                case Dynamic: chapter.Count = meta; chapter.ListOffsets = at + 10; break; // One offset more than lists: the end.
            }
            return chapter;
        }

        internal bool Has(Entry entry) => (int)entry < _chapters.Length && _chapters[(int)entry].Count > 0;

        internal int Count(Entry entry) => Has(entry) ? (int)_chapters[(int)entry].Count : 0;

        internal int ElementSize(Entry entry) => Has(entry) ? (int)_chapters[(int)entry].ElementSize : 0;

        /// <summary>A whole array of plain numbers; empty when the capture left it out.</summary>
        internal T[] Array<T>(Entry entry) where T : struct
        {
            if (!Has(entry))
                return System.Array.Empty<T>();
            var chapter = _chapters[(int)entry];
            byte[] bytes = Read(chapter.Block, chapter.Offset, chapter.Count * chapter.ElementSize);
            var values = new T[bytes.Length / Marshal.SizeOf<T>()];
            Buffer.BlockCopy(bytes, 0, values, 0, bytes.Length);
            return values;
        }

        /// <summary>Whole numbers whose width changed between versions of the format, read as the widest.</summary>
        internal ulong[] Ids(Entry entry)
        {
            if (ElementSize(entry) == 8)
                return Array<ulong>(entry);
            int[] narrow = Array<int>(entry);
            var wide = new ulong[narrow.Length];
            for (int i = 0; i < narrow.Length; i++)
                wide[i] = (uint)narrow[i];
            return wide;
        }

        internal string[] Texts(Entry entry)
        {
            var texts = new string[Count(entry)];
            for (int i = 0; i < texts.Length; i++)
                texts[i] = Encoding.UTF8.GetString(Bytes(entry, i));
            return texts;
        }

        internal int[][] IntLists(Entry entry)
        {
            var lists = new int[Count(entry)][];
            for (int i = 0; i < lists.Length; i++)
            {
                byte[] bytes = Bytes(entry, i);
                lists[i] = new int[bytes.Length / 4];
                Buffer.BlockCopy(bytes, 0, lists[i], 0, lists[i].Length * 4);
            }
            return lists;
        }

        internal byte[] Bytes(Entry entry, int index)
        {
            var (block, start, size) = Range(entry, index);
            return Read(block, start, size);
        }

        /// <summary>Where one element of a list of lists lies in its block.</summary>
        internal (int Block, long Start, long Size) Range(Entry entry, int index)
        {
            var chapter = _chapters[(int)entry];
            long start = _view.ReadInt64(chapter.ListOffsets + index * 8L), end = _view.ReadInt64(chapter.ListOffsets + (index + 1) * 8L);
            return (chapter.Block, start, end - start);
        }

        internal ulong ReadPointer(int block, long offset, int size)
        {
            var source = _blocks[block];
            long inside = offset % source.ChunkSize;
            if (inside + size <= source.ChunkSize)
            {
                long at = source.Chunks[offset / source.ChunkSize] + inside;
                if (at < 0 || at + size > _length)
                    throw new InvalidDataException("The snapshot points outside of its own file.");
                var place = new IntPtr(_start.ToInt64() + at);
                return size == 8 ? (ulong)Marshal.ReadInt64(place) : (uint)Marshal.ReadInt32(place);
            }
            byte[] cut = Read(block, offset, size);
            return size == 8 ? BitConverter.ToUInt64(cut, 0) : BitConverter.ToUInt32(cut, 0);
        }

        internal byte[] Read(int block, long offset, long size)
        {
            var bytes = new byte[size];
            var source = _blocks[block];
            for (long done = 0; done < size;)
            {
                long inside = (offset + done) % source.ChunkSize;
                int part = (int)Math.Min(size - done, source.ChunkSize - inside);
                _view.ReadArray(source.Chunks[(offset + done) / source.ChunkSize] + inside, bytes, (int)done, part);
                done += part;
            }
            return bytes;
        }

        public void Dispose()
        {
            _view.Dispose();
            _file.Dispose();
        }
    }
}

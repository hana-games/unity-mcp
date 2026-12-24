using System;
using System.Collections.Generic;
using System.Diagnostics;
using Entry = MCPForUnity.Editor.Tools.Profiler.Memory.SnapshotFile.Entry;

namespace MCPForUnity.Editor.Tools.Profiler.Memory
{
    /// <summary>
    /// The scripts' objects of a snapshot, found by following every reference from the roots (static fields, handles). Each
    /// object remembers who reached it first, which is the shortest answer to "what keeps this alive?".
    /// </summary>
    internal sealed class ManagedHeap
    {
        internal const int NoOne = -1;
        private const int ValueType = 1, IsArray = 2;
        private const double BudgetSeconds = 60;

        internal struct Object
        {
            internal ulong Address;
            internal long Size;
            internal int Type, Holder, HolderField, HolderSlot;
        }

        private readonly SnapshotFile _file;
        private readonly int _pointer, _objectHeader, _arrayHeader, _arrayBounds, _arraySize;
        private readonly ulong[] _heapStart;
        private readonly (int Block, long Start, long Size)[] _heap;
        private int _lastSection; // Neighbours point to neighbours: most reads fall where the one before did.
        private readonly int[] _flags, _base, _size, _fieldOffset, _fieldType;
        private readonly int[][] _fields;
        private readonly byte[] _fieldStatic;
        private readonly Dictionary<ulong, int> _typeAt = new Dictionary<ulong, int>();
        private readonly Dictionary<int, int[]> _instanceFields = new Dictionary<int, int[]>();
        private readonly Dictionary<ulong, int> _found = new Dictionary<ulong, int>();

        internal readonly List<Object> Objects = new List<Object>();
        internal readonly string[] TypeNames, FieldNames;
        internal readonly long HeapBytes;

        /// <summary>The scripts' side of a Unity object, by the address of its engine side.</summary>
        internal readonly Dictionary<ulong, int> ByNativeAddress = new Dictionary<ulong, int>();

        /// <summary>False when the time ran out: what is listed is true, but not everything is listed.</summary>
        internal bool Complete { get; private set; } = true;

        internal ManagedHeap(SnapshotFile file)
        {
            _file = file;
            int[] machine = file.Array<int>(Entry.VirtualMachine);
            _pointer = machine[0];
            _objectHeader = machine[1];
            _arrayHeader = machine[2];
            _arrayBounds = machine[3];
            _arraySize = machine[4];
            _flags = file.Array<int>(Entry.TypeFlags);
            _base = file.Array<int>(Entry.TypeBase);
            _size = file.Array<int>(Entry.TypeSize);
            _fields = file.IntLists(Entry.TypeFields);
            _fieldOffset = file.Array<int>(Entry.FieldOffset);
            _fieldType = file.Array<int>(Entry.FieldType);
            _fieldStatic = file.Array<byte>(Entry.FieldStatic);
            TypeNames = file.Texts(Entry.TypeName);
            FieldNames = file.Texts(Entry.FieldName);
            ulong[] addresses = file.Array<ulong>(Entry.TypeAddress);
            for (int i = 0; i < addresses.Length; i++)
                _typeAt[addresses[i]] = i;

            _heapStart = file.Array<ulong>(Entry.HeapStart);
            _heap = new (int, long, long)[_heapStart.Length];
            for (int i = 0; i < _heap.Length; i++)
            {
                _heap[i] = file.Range(Entry.HeapBytes, i);
                HeapBytes += _heap[i].Size;
                _heapStart[i] &= 0x7FFFFFFFFFFFFFFF; // The top bit says what kind of section it is.
            }
            System.Array.Sort(_heapStart, _heap);
            if (_heap.Length > 0)
                Crawl();
        }

        internal string Describe(int holder, int field, int slot)
        {
            string owner = holder == NoOne ? null : TypeNames[Objects[holder].Type];
            if (field >= 0)
                return owner == null ? $"static {TypeNames[slot]}.{FieldNames[field]}" : $"{owner}.{FieldNames[field]}";
            return owner == null ? "a handle held by the engine or native code" : $"{owner}[{slot}]";
        }

        private void Crawl()
        {
            var clock = Stopwatch.StartNew();
            var waiting = new Queue<int>();
            for (int type = 0; type < _fields.Length; type++)
            {
                if (_flags.Length <= type || (_flags[type] & IsArray) != 0 || _file.Count(Entry.TypeStatics) <= type)
                    continue;
                byte[] statics = _file.Bytes(Entry.TypeStatics, type);
                if (statics.Length == 0)
                    continue;
                foreach (int field in _fields[type])
                    if (_fieldStatic[field] != 0)
                        FromBytes(statics, _fieldOffset[field], _fieldType[field], field, type, waiting);
            }
            // The static fields first, to their end: a script's field says more than a handle that also holds the object.
            Drain(waiting, clock);
            foreach (ulong target in _file.Array<ulong>(Entry.HandleTarget))
                Reach(target, NoOne, -1, 0, waiting);
            Drain(waiting, clock);
        }

        private void Drain(Queue<int> waiting, Stopwatch clock)
        {
            for (int followed = 0; waiting.Count > 0; followed++)
            {
                if ((followed & 1023) == 0 && clock.Elapsed.TotalSeconds > BudgetSeconds)
                {
                    Complete = false;
                    return;
                }
                Follow(waiting.Dequeue(), waiting);
            }
        }

        private void FromBytes(byte[] bytes, int at, int type, int field, int owner, Queue<int> waiting)
        {
            if (type < 0 || at < 0)
                return;
            if ((_flags[type] & ValueType) == 0)
            {
                if (at + _pointer <= bytes.Length)
                    Reach(_pointer == 8 ? BitConverter.ToUInt64(bytes, at) : BitConverter.ToUInt32(bytes, at), NoOne, field, owner, waiting);
                return;
            }
            foreach (int inner in InstanceFields(type))
                if (_fieldType[inner] != type)
                    FromBytes(bytes, at + _fieldOffset[inner] - _objectHeader, _fieldType[inner], field, owner, waiting);
        }

        private void Follow(int index, Queue<int> waiting)
        {
            var item = Objects[index];
            if ((_flags[item.Type] & IsArray) == 0)
            {
                FollowFields(index, item.Address, item.Type, -1, waiting);
                return;
            }

            int element = _base[item.Type];
            if (element < 0)
                return;
            bool value = (_flags[element] & ValueType) != 0;
            if (value && !HoldsReferences(element))
                return;
            int step = value ? _size[element] : _pointer;
            long length = Length(item.Address, item.Type);
            for (int i = 0; i < length; i++)
            {
                ulong at = item.Address + (ulong)(_arrayHeader + (long)i * step);
                if (value)
                    FollowFields(index, at - (ulong)_objectHeader, element, i, waiting);
                else if (TryRead(at, out ulong target))
                    Reach(target, index, -1, i, waiting);
                else
                    return;
            }
        }

        private void FollowFields(int holder, ulong address, int type, int named, Queue<int> waiting)
        {
            foreach (int field in InstanceFields(type))
            {
                int fieldType = _fieldType[field];
                ulong at = address + (ulong)_fieldOffset[field];
                if (fieldType < 0)
                    continue;
                if ((_flags[fieldType] & ValueType) == 0)
                {
                    if (TryRead(at, out ulong target))
                        Reach(target, holder, named < 0 ? field : -1, named, waiting);
                }
                else if (fieldType != type && HoldsReferences(fieldType))
                    FollowFields(holder, at - (ulong)_objectHeader, fieldType, named, waiting);
                else if (FieldNames[field] == "m_CachedPtr" && TryRead(at, out ulong native) && native != 0)
                    ByNativeAddress[native] = holder;
            }
        }

        private void Reach(ulong address, int holder, int field, int slot, Queue<int> waiting)
        {
            if (address == 0 || _found.ContainsKey(address))
                return;
            int type = TypeOf(address);
            if (type < 0)
                return;
            _found[address] = Objects.Count;
            Objects.Add(new Object
            {
                Address = address, Type = type, Size = SizeOf(address, type), Holder = holder, HolderField = field, HolderSlot = slot,
            });
            waiting.Enqueue(Objects.Count - 1);
        }

        /// <summary>An object starts with a pointer to its type, straight (IL2CPP) or through its method table (Mono).</summary>
        private int TypeOf(ulong address)
        {
            if (!TryRead(address, out ulong table))
                return -1;
            table &= ~7UL;
            if (_typeAt.TryGetValue(table, out int type))
                return type;
            type = TryRead(table, out ulong described) && _typeAt.TryGetValue(described, out int found) ? found : -1;
            if (type >= 0)
                _typeAt[table] = type;
            return type;
        }

        private long SizeOf(ulong address, int type)
        {
            if (TypeNames[type] == "System.String")
                return TryRead(address + (ulong)_objectHeader, out ulong start) ? _objectHeader + 4 + 2 * ((long)(uint)start + 1) : _size[type];
            if ((_flags[type] & IsArray) == 0)
                return _size[type];
            int element = _base[type];
            long step = element < 0 || (_flags[element] & ValueType) == 0 ? _pointer : _size[element];
            return _arrayHeader + Length(address, type) * step;
        }

        private long Length(ulong address, int type)
        {
            if (TryRead(address + (ulong)_arrayBounds, out ulong bounds) && bounds != 0)
            {
                long total = 1;
                for (int rank = (_flags[type] >> 16) - 1; rank >= 0; rank--)
                    total *= TryRead(bounds + (ulong)(rank * 2 * _pointer), out ulong part) ? (long)(uint)part : 0;
                return total;
            }
            return TryRead(address + (ulong)_arraySize, out ulong size) ? (long)(uint)size : 0;
        }

        private readonly Dictionary<int, bool> _holds = new Dictionary<int, bool>();

        private bool HoldsReferences(int type)
        {
            if (_holds.TryGetValue(type, out bool holds))
                return holds;
            _holds[type] = false; // A primitive has a field of its own type.
            foreach (int field in InstanceFields(type))
                if (_fieldType[field] >= 0 && ((_flags[_fieldType[field]] & ValueType) == 0 || HoldsReferences(_fieldType[field])))
                    holds = true;
            return _holds[type] = holds;
        }

        private int[] InstanceFields(int type)
        {
            if (_instanceFields.TryGetValue(type, out int[] known))
                return known;
            var fields = new List<int>();
            for (int at = type; at >= 0 && (_flags[at] & IsArray) == 0; at = _base[at])
                foreach (int field in _fields[at])
                    if (_fieldStatic[field] == 0)
                        fields.Add(field);
            return _instanceFields[type] = fields.ToArray();
        }

        private bool TryRead(ulong address, out ulong value)
        {
            value = 0;
            int index = _lastSection;
            if (address < _heapStart[index] || address - _heapStart[index] >= (ulong)_heap[index].Size)
            {
                index = System.Array.BinarySearch(_heapStart, address);
                if (index < 0)
                    index = ~index - 1;
                if (index < 0)
                    return false;
                _lastSection = index;
            }
            var section = _heap[index];
            long offset = (long)(address - _heapStart[index]);
            if (offset + _pointer > section.Size)
                return false;
            value = _file.ReadPointer(section.Block, section.Start + offset, _pointer);
            return true;
        }
    }
}

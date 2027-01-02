using System.Runtime.InteropServices;
using ViseMenu.Framework;

namespace ViseMenu.Pages.Self;

// Port of upstream ArenaScanner (training_levels.hpp): finds the story VM's physique records on 1.0.2.1.
internal sealed class TrainingVm(GameMemory memory)
{
    internal static readonly uint[] Characters = [ProtagonistSwitch.Jason, ProtagonistSwitch.Lucia];
    internal static readonly uint[] Scopes = [0x25350E5C, 0xB3634B85];
    private const ulong YoungHeapRva = 0x0ABCE178, OldHeapRva = 0x0ABCE1E8, MapTypeRva = 0x0ABC4750;
    // The game's script heap: a young range and an old one. The high byte of a type pointer is a GC tag.
    private const ulong YoungSize = 0x200000, OldSize = 0x1000000, HeaderMask = 0x00FFFFFFFFFFFFFF;
    private const int Chunk = 64 * 1024, ChunksPerPoll = 16, HeaderSize = 40, EntrySize = 24;

    [StructLayout(LayoutKind.Sequential)]
    internal record struct Skill(int Level, int Points, int Sessions);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Record
    {
        internal uint Character;
        internal int Body, Weight, WeightPoints;
        internal float WeightChange;
        internal Skill Strength, Cardio;
        internal int FocusLevel, FocusPoints, UpdateStamp;

        internal readonly Skill Get(int skill) => skill == 0 ? Strength : skill == 1 ? Cardio : new(FocusLevel, FocusPoints, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        internal ulong Type;
        internal uint Count, Capacity;
        internal ulong Stride, Flags, Descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Entry
    {
        internal ulong Bucket;
        internal uint Key, Padding;
        internal ulong Owner;
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x58)]
    private struct Owner
    {
        [FieldOffset(12)] internal uint Character;
        [FieldOffset(16)] internal uint Index;
        [FieldOffset(20)] internal uint Scope;
        [FieldOffset(0x50)] internal ulong Physique;
    }

    private readonly record struct Binding(ulong Map, uint Slot);

    // [_base, _base+_size) and, when the heaps do not touch, [_second, _second+_secondSize).
    private ulong _base, _size, _second, _secondSize, _young, _old, _mapType, _offset;
    private readonly Binding[] _bound = new Binding[2], _found = new Binding[2];
    private readonly bool[] _ambiguous = new bool[2];
    private byte[]? _chunk;
    private double _retryAt;
    private int _missed;

    // Level indices count from 0. Lucia's strength has one more level.
    internal static int Highest(int who, int skill) => who == 1 && skill == 0 ? 4 : 3;

    private static bool Allowed(int who, int skill, Skill v) =>
        v.Level >= 0 && v.Level <= Highest(who, skill) && v.Points >= 0 && v.Sessions >= 0 && v.Sessions <= (skill == 2 ? 0 : 3);

    internal void Forget()
    {
        _base = _size = _second = _secondSize = _young = _old = _mapType = _offset = 0;
        Array.Clear(_bound);
        Array.Clear(_found);
        Array.Clear(_ambiguous);
        _retryAt = 0;
        _missed = 0;
    }

    private bool Heaps(out ulong young, out ulong old, out ulong mapType)
    {
        young = old = mapType = 0;
        return memory.Resolve(YoungHeapRva, 8, out ulong youngAt) && memory.ReadCommitted(youngAt, out young) &&
            memory.Resolve(OldHeapRva, 8, out ulong oldAt) && memory.ReadCommitted(oldAt, out old) &&
            memory.Resolve(MapTypeRva, 8, out mapType) && GameMemory.Pointer(young) && GameMemory.Pointer(old);
    }

    // Overlapping ranges are merged so that their bytes are visited once.
    internal static (ulong Base, ulong Size, ulong Second, ulong SecondSize) Bounds(ulong young, ulong old)
    {
        var (a, aSize, b, bSize) = young <= old ? (young, YoungSize, old, OldSize) : (old, OldSize, young, YoungSize);
        return b <= a + aSize ? (a, Math.Max(aSize, b + bSize - a), 0, 0) : (a, aSize, b, bSize);
    }

    private bool Inside(ulong address, ulong bytes) =>
        address >= _base && bytes <= _size && address - _base <= _size - bytes ||
        address >= _second && bytes <= _secondSize && address - _second <= _secondSize - bytes;

    private unsafe bool Load<T>(ulong address, out T value) where T : unmanaged
    {
        value = default;
        return Inside(address, (ulong)sizeof(T)) &&
            memory.ReadRecord(address, out value, (_young, YoungSize), (_old, OldSize));
    }

    private bool HeaderAt(ulong address, out Header header) =>
        Load(address, out header) && (header.Type & HeaderMask) == _mapType && header.Stride == EntrySize && header.Count > 0 &&
        header.Count <= header.Capacity && header.Capacity <= 256 &&
        Inside(address, HeaderSize + (ulong)header.Capacity * EntrySize);

    private bool Resolve(Binding binding, int who, out Record record, out ulong field)
    {
        record = default;
        field = 0;
        if (binding.Map == 0 || !HeaderAt(binding.Map, out var header) || binding.Slot >= header.Capacity ||
            !Load(binding.Map + HeaderSize + binding.Slot * (ulong)EntrySize, out Entry entry) ||
            entry.Key != Characters[who] || !Load(entry.Owner, out Owner owner) || owner.Character != Characters[who] ||
            owner.Index != who || owner.Scope != Scopes[who] || !Inside(owner.Physique, 8 + 60))
            return false;
        field = owner.Physique + 8;
        return Load(field, out record) && record.Character == Characters[who] &&
            Allowed(who, 0, record.Strength) && Allowed(who, 1, record.Cardio) && record.Weight is >= 0 and <= 3 &&
            record.Body >= 0 && record.Body <= 4 * Highest(who, 0) + 3 && record.FocusLevel is >= 0 and <= 3 &&
            record.FocusPoints >= 0;
    }

    private void Inspect(ulong address)
    {
        if (!HeaderAt(address, out var header)) return;
        for (uint i = 0; i < header.Capacity; ++i)
        {
            if (!Load(address + HeaderSize + i * (ulong)EntrySize, out Entry entry)) return;
            int who = Array.FindIndex(Characters, c => c == entry.Key);
            var candidate = new Binding(address, i);
            if (who < 0 || !Resolve(candidate, who, out _, out ulong field)) continue;
            if (_found[who].Map != 0 && (!Resolve(_found[who], who, out _, out ulong previous) || previous != field))
                _ambiguous[who] = true;
            _found[who] = candidate;
        }
    }

    // Scans at most 1 MiB a call, only while a wanted character is missing. Returns the ready characters.
    internal int Poll(double now, int wanted, bool ready)
    {
        if (!ready || !Heaps(out ulong young, out ulong old, out ulong mapType))
        {
            Forget();
            return 0;
        }
        if (young != _young || old != _old || mapType != _mapType)
        {
            Forget();
            (_young, _old, _mapType) = (young, old, mapType);
            (_base, _size, _second, _secondSize) = Bounds(young, old);
        }
        int mask = 0;
        for (int who = 0; who < 2; ++who)
            if (Resolve(_bound[who], who, out _, out _)) mask |= 1 << who;
            else _bound[who] = default;
        if (_offset == 0 && (wanted & ~mask) == 0 || now < _retryAt) return mask;

        _chunk ??= new byte[Chunk];
        ulong total = _size + _secondSize;
        for (int batch = 0; batch < ChunksPerPoll && _offset < total; ++batch)
        {
            bool first = _offset < _size;
            ulong start = first ? _base + _offset : _second + (_offset - _size);
            int bytes = (int)Math.Min(Chunk, (first ? _size : total) - _offset);
            var data = _chunk.AsSpan(0, bytes);
            if (!memory.ReadHeap(start, data, (_young, YoungSize), (_old, OldSize)))
            {
                Forget();
                return 0;
            }
            var words = MemoryMarshal.Cast<byte, ulong>(data);
            for (int i = 0; i < words.Length; ++i)
                if ((words[i] & HeaderMask) == _mapType) Inspect(start + (ulong)i * 8);
            _offset += (ulong)bytes;
        }
        if (_offset < total) return mask;

        mask = 0;
        for (int who = 0; who < 2; ++who)
        {
            _bound[who] = _ambiguous[who] ? default : _found[who];
            if (Resolve(_bound[who], who, out _, out _)) mask |= 1 << who;
            _found[who] = default;
            _ambiguous[who] = false;
        }
        _offset = 0;
        _missed = (wanted & ~mask) != 0 ? Math.Min(_missed + 1, 5) : 0;
        _retryAt = now + Math.Min(30, 2.0 * (1 << Math.Max(0, _missed - 1)));
        return mask;
    }

    internal bool Read(int who, out Record record) => Resolve(_bound[who], who, out record, out _);

    // Writes one skill (and the body shape for strength), only over the value just read.
    internal bool Write(int who, int skill, Skill desired, out Skill old)
    {
        old = default;
        if (!Allowed(who, skill, desired) || !Heaps(out ulong young, out ulong old0, out _) || young != _young ||
            old0 != _old || !Resolve(_bound[who], who, out var record, out ulong address))
            return false;
        old = record.Get(skill);
        ulong field = address + (skill == 0 ? 20u : skill == 1 ? 32u : 44u);
        if (old != desired && !WriteSkill(field, skill, old, desired)) return false;
        if (skill == 0)
        {
            int shape = Math.Min(16, 4 * Math.Clamp(desired.Level, 0, 4) + Math.Clamp(record.Weight, 0, 3));
            if (shape != record.Body && !Replace(address + 4, record.Body, shape))
            {
                if (old != desired) WriteSkill(field, skill, desired, old);
                return false;
            }
        }
        return Read(who, out var now) && now.Get(skill) == desired;
    }

    // Focus has no session count: its third word belongs to the next field.
    private bool WriteSkill(ulong field, int skill, Skill before, Skill after) => skill == 2
        ? Replace(field, Words(before), Words(after)) : Replace(field, before, after);

    private static ulong Words(Skill value) => (uint)value.Level | (ulong)(uint)value.Points << 32;

    // The record may have moved on since it was read: write only over the bytes we expect.
    private bool Replace<T>(ulong address, T before, T after) where T : unmanaged, IEquatable<T> =>
        Load(address, out T current) && current.Equals(before) &&
        memory.WriteRecord(address, after, (_young, YoungSize), (_old, OldSize));
}

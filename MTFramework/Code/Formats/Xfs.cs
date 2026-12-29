// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeadRising.Formats;

using Vector4 = System.Numerics.Vector4;

/// <summary>One object of an XFS file: its class's index in the file and its fields by name.</summary>
public sealed class XfsObject
{
    public XfsObject(int classIndex, IReadOnlyDictionary<string, object> fields) { ClassIndex = classIndex; Fields = fields; }

    public int ClassIndex { get; }
    public IReadOnlyDictionary<string, object> Fields { get; }

    public T Get<T>(string name) => Fields.TryGetValue(name, out var v) && v is T t
        ? t : throw new InvalidDataException($"XFS field {name} is missing or not a {typeof(T).Name}");
}

/// <summary>
/// The MT Framework's binary serialization (<c>XFS\0</c>, version 3, 64-bit), as the PC game's tool files use it
/// (enemy layouts and others). The file describes its own classes, then holds one root object:
/// <list type="bullet">
/// <item>Header: magic, u16 version, u16, u32 class count, u32 size of the class table (from +0x10).</item>
/// <item>Class table at +0x10: a u64 offset per class, then each class as a u32 hash, a pad, a u64 property count
/// and 48-byte properties (u64 offset of the name, u8 type, u8 attributes (0x20 = array), u16 size, rest unused).
/// Offsets count from +0x10.</item>
/// <item>Objects: u16 (class index × 2 + 1), u16 instance number, u32 size (from the size field to the end of the
/// object), u32 zero, then the properties in order. An array is a u32 count and that many values; a class value is
/// a nested object; a vector is four floats.</item>
/// </list>
/// </summary>
public static class Xfs
{
    const int ArrayAttribute = 0x20;

    sealed record Property(string Name, int Type, bool IsArray);

    public static XfsObject Read(byte[] d)
    {
        if (d.Length < 0x10 || d[0] != 'X' || d[1] != 'F' || d[2] != 'S' || d[3] != 0) throw new InvalidDataException("not an XFS file");
        int classCount = BitConverter.ToInt32(d, 8);
        int tableSize = BitConverter.ToInt32(d, 12);
        const int table = 0x10;
        var classes = new Property[classCount][];
        for (int c = 0; c < classCount; c++)
        {
            int at = table + (int)BitConverter.ToInt64(d, table + c * 8);
            int count = (int)BitConverter.ToInt64(d, at + 8);
            var props = new Property[count];
            for (int p = 0; p < count; p++)
            {
                int e = at + 16 + p * 48;
                int name = table + (int)BitConverter.ToInt64(d, e);
                int end = Array.IndexOf(d, (byte)0, name);
                props[p] = new Property(Encoding.ASCII.GetString(d, name, end - name), d[e + 8], (d[e + 9] & ArrayAttribute) != 0);
            }
            classes[c] = props;
        }
        int pos = table + tableSize;
        var root = ReadObject(d, ref pos, classes);
        if (pos != d.Length) throw new InvalidDataException($"XFS: {d.Length - pos} bytes after the root object");
        return root;
    }

    static XfsObject ReadObject(byte[] d, ref int pos, Property[][] classes)
    {
        int id = BitConverter.ToUInt16(d, pos);
        int classIndex = id >> 1;
        if ((id & 1) == 0 || classIndex >= classes.Length) throw new InvalidDataException($"XFS: bad object header at {pos:x}");
        int start = pos + 4;
        int size = BitConverter.ToInt32(d, start);
        pos += 12;
        var fields = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var p in classes[classIndex])
        {
            if (!p.IsArray) { fields[p.Name] = ReadValue(d, ref pos, p, classes); continue; }
            int n = BitConverter.ToInt32(d, pos);
            pos += 4;
            var values = new object[n];
            for (int i = 0; i < n; i++) values[i] = ReadValue(d, ref pos, p, classes);
            fields[p.Name] = values;
        }
        if (pos != start + size) throw new InvalidDataException($"XFS: object at {start - 4:x} is {size} bytes but its fields end at {pos - start}");
        return new XfsObject(classIndex, fields);
    }

    static object ReadValue(byte[] d, ref int pos, Property p, Property[][] classes)
    {
        object v;
        int size;
        switch (p.Type)
        {
            case 1: case 2: return ReadObject(d, ref pos, classes);   // a class, inline or by reference
            case 3: v = d[pos] != 0; size = 1; break;
            case 4: v = d[pos]; size = 1; break;
            case 5: v = BitConverter.ToUInt16(d, pos); size = 2; break;
            case 6: v = BitConverter.ToUInt32(d, pos); size = 4; break;
            case 7: v = BitConverter.ToUInt64(d, pos); size = 8; break;
            case 8: v = (sbyte)d[pos]; size = 1; break;
            case 9: v = BitConverter.ToInt16(d, pos); size = 2; break;
            case 0xa: v = BitConverter.ToInt32(d, pos); size = 4; break;
            case 0xb: v = BitConverter.ToInt64(d, pos); size = 8; break;
            case 0xc: v = BitConverter.ToSingle(d, pos); size = 4; break;
            case 0x14:
                v = new Vector4(BitConverter.ToSingle(d, pos), BitConverter.ToSingle(d, pos + 4), BitConverter.ToSingle(d, pos + 8), BitConverter.ToSingle(d, pos + 12));
                size = 16;
                break;
            default: throw new InvalidDataException($"XFS: property {p.Name} has type {p.Type:x}, which isn't read yet");
        }
        pos += size;
        return v;
    }
}

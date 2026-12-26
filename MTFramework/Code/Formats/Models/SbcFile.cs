// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using DeadRising.Formats.Export;

namespace DeadRising.Formats.Models;

using Vector3 = System.Numerics.Vector3;

/// <summary>A collision mesh in MT space (cm, Y up): triangles with a surface kind each.</summary>
public sealed record CollisionMesh(Vector3[] Positions, int[] Indices, byte[] Surfaces)
{
    /// <summary>The mesh in s&amp;box space, as stage geometry with no drawn parts.</summary>
    public StageGeometry ToStage()
    {
        var p = Positions.Select(CoordinateSystem.MtToSbox).ToArray();
        var min = p.Length == 0 ? Vector3.Zero : p.Aggregate(Vector3.Min);
        var max = p.Length == 0 ? Vector3.Zero : p.Aggregate(Vector3.Max);
        return new StageGeometry([], p, Indices, min, max);
    }
}

/// <summary>
/// rCollision (.sbc, "SBC1"): an area's collision. <c>atari{area}.sbc</c> is the stage's own; <c>j_atari{area}.sbc</c>,
/// which every area and shop has, is a second, larger set (including tall walls round the stage's edge).
/// Layout: header (file size at 0x04; offsets at 0x14 node tree, 0x1C triangles, 0x24 their end, 0x2C vertices;
/// triangle count at 0x38, vertex count at 0x40, bounds at 0x44); 32-byte triangles (three u16 vertex numbers at
/// +16, surface kind at +28); 16-byte vertices (x, y, z, 0 as floats).
/// </summary>
public static class SbcFile
{
    const int TriangleSize = 32, VertexSize = 16;

    /// <summary>An area's own stage collision (s700 → atari700.sbc); only main areas have one, not shops.</summary>
    public static string StageFile(string stage, string area) => $"scroll/{stage}/{area}/atari{area[1..]}.sbc";

    public static CollisionMesh Read(byte[] data)
    {
        var s = data.AsSpan();
        if (s.Length < 0x5C || BinaryPrimitives.ReadUInt32LittleEndian(s) != 0x31434253) throw new InvalidDataException("not an SBC1 collision file");
        int tris = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[0x1C..]);
        int trisEnd = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[0x24..]);
        int verts = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[0x2C..]);
        int triCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[0x38..]);
        int vertCount = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[0x40..]);
        if (tris + triCount * TriangleSize > trisEnd || verts + vertCount * VertexSize > s.Length) throw new InvalidDataException("SBC1 counts overrun the file");

        var pos = new Vector3[vertCount];
        for (int i = 0; i < vertCount; i++)
        {
            var v = s.Slice(verts + i * VertexSize);
            pos[i] = new Vector3(BinaryPrimitives.ReadSingleLittleEndian(v), BinaryPrimitives.ReadSingleLittleEndian(v[4..]), BinaryPrimitives.ReadSingleLittleEndian(v[8..]));
        }
        var idx = new int[triCount * 3];
        var kinds = new byte[triCount];
        for (int i = 0; i < triCount; i++)
        {
            var t = s.Slice(tris + i * TriangleSize);
            for (int k = 0; k < 3; k++)
            {
                int n = BinaryPrimitives.ReadUInt16LittleEndian(t[(16 + 2 * k)..]);
                if (n >= vertCount) throw new InvalidDataException($"SBC1 triangle {i} names vertex {n} of {vertCount}");
                idx[i * 3 + k] = n;
            }
            kinds[i] = t[28];
        }
        return new CollisionMesh(pos, idx, kinds);
    }
}

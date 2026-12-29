// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Models;

// Inside the namespace so these win over s&box's global Vector types.
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>
/// .mod version 368: stage models (no bones, float vertices) and object models (with bones, whose vertices are
/// quantised into their mesh's bounding box). See docs/formats/mod.md.
/// </summary>
static class ModReader
{
    const int TexNameSize = 64, MaterialSize = 0xd0, MeshSize = 0x50;
    static readonly (int Offset, TextureSlot Slot)[] Slots =
    [
        (0x20, TextureSlot.Color), (0x28, TextureSlot.Normal), (0x30, TextureSlot.Mask),
        (0x38, TextureSlot.Lightmap), (0x40, TextureSlot.ShadowLightmap), (0x48, TextureSlot.Extra),
    ];

    public static ModFile Read(byte[] d, string name)
    {
        if (d.Length < 0xa0 || Encoding.ASCII.GetString(d, 0, 4) != "MOD\0")
            throw new InvalidDataException($"{name}: not a MOD file");
        var version = BitConverter.ToUInt16(d, 4);
        if (version != 368) throw new NotSupportedException($"{name}: model version {version}");
        int boneCount = BitConverter.ToUInt16(d, 6);
        int meshCount = BitConverter.ToUInt16(d, 8), matCount = BitConverter.ToUInt16(d, 0x0a);
        int texCount = BitConverter.ToInt32(d, 0x20);
        long texO = BitConverter.ToInt64(d, 0x30), meshO = BitConverter.ToInt64(d, 0x38);
        long vb1 = BitConverter.ToInt64(d, 0x40), vb2 = BitConverter.ToInt64(d, 0x48), ib = BitConverter.ToInt64(d, 0x50);

        var textures = new string[texCount];
        for (int i = 0; i < texCount; i++)
        {
            var span = d.AsSpan((int)texO + i * TexNameSize, TexNameSize);
            int end = span.IndexOf((byte)0);
            textures[i] = AssetPath.Normalize(Encoding.ASCII.GetString(end < 0 ? span : span[..end]));
        }

        long matO = texO + (long)texCount * TexNameSize;
        var materials = new MaterialDef[matCount];
        for (int m = 0; m < matCount; m++)
        {
            int e = (int)(matO + m * MaterialSize);
            var slots = new Dictionary<TextureSlot, string>();
            foreach (var (off, slot) in Slots)
            {
                var idx = BitConverter.ToInt32(d, e + off);
                if (idx >= 1 && idx <= texCount) slots[slot] = textures[idx - 1];
            }
            var prm = new float[(MaterialSize - 0x6c) / 4];
            for (int i = 0; i < prm.Length; i++) prm[i] = BitConverter.ToSingle(d, e + 0x6c + i * 4);
            materials[m] = new MaterialDef(m, BitConverter.ToUInt32(d, e), BitConverter.ToUInt32(d, e + 8), slots, prm);
        }

        // Skinned positions are fractions of the whole model's box (header +0x70 min, +0x80 max), not of each mesh's own.
        var modelMin = new Vector3(BitConverter.ToSingle(d, 0x70), BitConverter.ToSingle(d, 0x74), BitConverter.ToSingle(d, 0x78));
        var modelMax = new Vector3(BitConverter.ToSingle(d, 0x80), BitConverter.ToSingle(d, 0x84), BitConverter.ToSingle(d, 0x88));
        var meshes = new Mesh[meshCount];
        for (int i = 0; i < meshCount; i++)
        {
            int e = (int)(meshO + i * MeshSize);
            int group = BitConverter.ToUInt16(d, e), mat = BitConverter.ToUInt16(d, e + 2);
            int stride1 = d[e + 8], stride2 = d[e + 9];
            int vCount = BitConverter.ToInt32(d, e + 0x0c), vStart = BitConverter.ToInt32(d, e + 0x10);
            long off1 = BitConverter.ToUInt32(d, e + 0x14), off2 = BitConverter.ToUInt32(d, e + 0x18);
            int iStart = BitConverter.ToInt32(d, e + 0x1c), iCount = BitConverter.ToInt32(d, e + 0x20);
            // Indices are 16-bit, so models past 65535 vertices give each mesh a base vertex that indices are relative to.
            long baseVertex = BitConverter.ToUInt32(d, e + 0x24);

            var bmin = new Vector3(BitConverter.ToSingle(d, e + 0x30), BitConverter.ToSingle(d, e + 0x34), BitConverter.ToSingle(d, e + 0x38));
            var bmax = new Vector3(BitConverter.ToSingle(d, e + 0x40), BitConverter.ToSingle(d, e + 0x44), BitConverter.ToSingle(d, e + 0x48));
            if (boneCount > 0)
            {
                meshes[i] = ReadSkinned(d, i, mat, stride1, stride2, vCount, vStart, baseVertex, vb1 + off1, vb2 != 0 ? vb2 + off2 : 0, ib, iStart, iCount, bmin, bmax, modelMin, modelMax) with { Group = group };
                continue;
            }

            // A stage material with a mask keeps its lightmap uvs as two signed 16-bit fractions at +16 of the second
            // stream; the float pair at +8 is another set (the colour uvs again, or close to them). Without a mask the
            // float pair is the lightmap's. Checked on every stage mesh: no masked material lacks the packed pair.
            var slots = mat < materials.Length ? materials[mat].Textures : null;
            bool packedLightmapUv = stride2 >= 20 && slots is not null && slots.ContainsKey(TextureSlot.Mask) && slots.ContainsKey(TextureSlot.Lightmap);
            var pos = new Vector3[vCount];
            var nrm = new Vector3[vCount];
            var uv0 = new Vector2[vCount];
            Vector2[]? uv1 = stride2 > 0 && vb2 != 0 ? new Vector2[vCount] : null;
            Vector4[]? col = uv1 != null ? new Vector4[vCount] : null;
            for (int v = 0; v < vCount; v++)
            {
                int o = (int)(vb1 + off1 + (baseVertex + vStart + v) * stride1);
                pos[v] = new Vector3(BitConverter.ToSingle(d, o), BitConverter.ToSingle(d, o + 4), BitConverter.ToSingle(d, o + 8));
                nrm[v] = new Vector3(S16(d, o + 12), S16(d, o + 14), S16(d, o + 16));
                uv0[v] = new Vector2(BitConverter.ToSingle(d, o + 20), BitConverter.ToSingle(d, o + 24));
                if (uv1 != null)
                {
                    int o2 = (int)(vb2 + off2 + (baseVertex + vStart + v) * stride2);
                    col![v] = new Vector4(S16(d, o2), S16(d, o2 + 2), S16(d, o2 + 4), 1);
                    uv1[v] = packedLightmapUv
                        ? new Vector2(BitConverter.ToInt16(d, o2 + 16) / 32767f, BitConverter.ToInt16(d, o2 + 18) / 32767f)
                        : new Vector2(BitConverter.ToSingle(d, o2 + 8), BitConverter.ToSingle(d, o2 + 12));
                }
            }
            var strip = new ushort[iCount];
            Buffer.BlockCopy(d, (int)(ib + (long)iStart * 2), strip, 0, iCount * 2);
            var indices = Strips.ToList(strip, vStart);
            meshes[i] = new Mesh(mat, new VertexStream(pos, nrm, uv1 != null ? [uv0, uv1] : [uv0], col), indices, bmin, bmax) { Group = group };
        }
        return new ModFile(name, textures, materials, meshes) { Bones = ReadBones(d, boneCount) };
    }

    /// <summary>The bone table at the offset in header +0x28: entries, then local bind matrices, then inverse bind matrices.</summary>
    static ModBone[] ReadBones(byte[] d, int count)
    {
        if (count == 0) return [];
        long at = BitConverter.ToInt64(d, 0x28);
        var bones = new ModBone[count];
        for (int i = 0; i < count; i++)
        {
            int e = (int)(at + i * 24);
            int parent = d[e + 1];
            var offset = new Vector3(BitConverter.ToSingle(d, e + 12), BitConverter.ToSingle(d, e + 16), BitConverter.ToSingle(d, e + 20));
            bones[i] = new ModBone(d[e], parent == 0xff ? -1 : parent, offset, Matrix(d, (int)(at + count * 24 + (count + i) * 64)));
        }
        return bones;
    }

    // Row-major with the translation in the last row, which is System.Numerics' own layout.
    static System.Numerics.Matrix4x4 Matrix(byte[] d, int o)
    {
        var f = new float[16];
        for (int i = 0; i < 16; i++) f[i] = BitConverter.ToSingle(d, o + i * 4);
        return new(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
    }

    /// <summary>
    /// A mesh of a model with bones: each 28-byte vertex is a position as three s16 fractions of the model's box
    /// (and a pad), four bone indices, four weights, a normal as three s16 and a pad, then the UV as two u16
    /// over 32768 (so 0 to just under 2; the few past 1 tile). The optional 12-byte second stream is a colour (three s16 and a pad) and the UV again.
    /// The positions are the bind pose, which is how the model stands when nothing animates it.
    /// </summary>
    static Mesh ReadSkinned(byte[] d, int index, int mat, int stride1, int stride2, int vCount, int vStart, long baseVertex,
        long stream1, long stream2, long ib, int iStart, int iCount, Vector3 bmin, Vector3 bmax, Vector3 modelMin, Vector3 modelMax)
    {
        var size = modelMax - modelMin;
        var pos = new Vector3[vCount];
        var nrm = new Vector3[vCount];
        var uv0 = new Vector2[vCount];
        Vector4[]? col = stride2 >= 6 && stream2 != 0 ? new Vector4[vCount] : null;
        var bones = new byte[vCount * 4];
        var weights = new byte[vCount * 4];
        for (int v = 0; v < vCount; v++)
        {
            int o = (int)(stream1 + (baseVertex + vStart + v) * stride1);
            Buffer.BlockCopy(d, o + 8, bones, v * 4, 4);
            Buffer.BlockCopy(d, o + 12, weights, v * 4, 4);
            pos[v] = modelMin + new Vector3(S16(d, o), S16(d, o + 2), S16(d, o + 4)) * size;
            nrm[v] = new Vector3(S16(d, o + 16), S16(d, o + 18), S16(d, o + 20));
            uv0[v] = new Vector2(BitConverter.ToUInt16(d, o + 24) / 32768f, BitConverter.ToUInt16(d, o + 26) / 32768f);
            if (col != null)
            {
                int o2 = (int)(stream2 + (baseVertex + vStart + v) * stride2);
                col[v] = new Vector4(S16(d, o2), S16(d, o2 + 2), S16(d, o2 + 4), 1);
            }
        }
        var strip = new ushort[iCount];
        Buffer.BlockCopy(d, (int)(ib + (long)iStart * 2), strip, 0, iCount * 2);
        var stream = new VertexStream(pos, nrm, [uv0], col) { BoneIndices = bones, BoneWeights = weights };
        return new Mesh(mat, stream, Strips.ToList(strip, vStart), bmin, bmax);
    }

    static float S16(byte[] d, int o) => BitConverter.ToInt16(d, o) / 32767f;
}

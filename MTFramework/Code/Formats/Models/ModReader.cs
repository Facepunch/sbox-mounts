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

/// <summary>Stage .mod (version 368). See docs/formats/mod.md.</summary>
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

        var meshes = new Mesh[meshCount];
        for (int i = 0; i < meshCount; i++)
        {
            int e = (int)(meshO + i * MeshSize);
            int mat = BitConverter.ToUInt16(d, e + 2);
            int stride1 = d[e + 8], stride2 = d[e + 9];
            int vCount = BitConverter.ToInt32(d, e + 0x0c), vStart = BitConverter.ToInt32(d, e + 0x10);
            long off1 = BitConverter.ToUInt32(d, e + 0x14), off2 = BitConverter.ToUInt32(d, e + 0x18);
            int iStart = BitConverter.ToInt32(d, e + 0x1c), iCount = BitConverter.ToInt32(d, e + 0x20);
            // Indices are 16-bit, so models past 65535 vertices give each mesh a base vertex that indices are relative to.
            long baseVertex = BitConverter.ToUInt32(d, e + 0x24);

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
                    uv1[v] = new Vector2(BitConverter.ToSingle(d, o2 + 8), BitConverter.ToSingle(d, o2 + 12));
                }
            }
            var strip = new ushort[iCount];
            Buffer.BlockCopy(d, (int)(ib + (long)iStart * 2), strip, 0, iCount * 2);
            var indices = Strips.ToList(strip, vStart);
            var bmin = new Vector3(BitConverter.ToSingle(d, e + 0x30), BitConverter.ToSingle(d, e + 0x34), BitConverter.ToSingle(d, e + 0x38));
            var bmax = new Vector3(BitConverter.ToSingle(d, e + 0x40), BitConverter.ToSingle(d, e + 0x44), BitConverter.ToSingle(d, e + 0x48));
            meshes[i] = new Mesh(mat, new VertexStream(pos, nrm, uv1 != null ? [uv0, uv1] : [uv0], col), indices, bmin, bmax);
        }
        return new ModFile(name, textures, materials, meshes);
    }

    static float S16(byte[] d, int o) => BitConverter.ToInt16(d, o) / 32767f;
}

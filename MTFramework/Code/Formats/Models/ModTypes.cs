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

public enum TextureSlot { Color, Normal, Mask, Lightmap, ShadowLightmap, Extra }

/// <param name="Uvs">Uvs[0] = diffuse UV; Uvs[1] = lightmap UV when the mesh has a second stream.</param>
/// <param name="Colors">Per-vertex colour from the second stream (RGB as s16/32767, A = 1).</param>
public sealed record VertexStream(Vector3[] Positions, Vector3[]? Normals, Vector2[][] Uvs, Vector4[]? Colors);

/// <param name="Indices">Triangle list, local to <see cref="Vertices"/>.</param>
public sealed record Mesh(int MaterialIndex, VertexStream Vertices, int[] Indices, Vector3 BoundsMin, Vector3 BoundsMax);

/// <param name="Flags">Raw u32 at +0x00 of the material entry.</param>
/// <param name="ShaderHash">Raw u32 at +0x08.</param>
/// <param name="Params">The float block from +0x6c to the end of the entry, kept raw for the fidelity pass.</param>
public sealed record MaterialDef(int Index, uint Flags, uint ShaderHash, IReadOnlyDictionary<TextureSlot, string> Textures, float[] Params);

public sealed record ModFile(string Name, IReadOnlyList<string> Textures, IReadOnlyList<MaterialDef> Materials, IReadOnlyList<Mesh> Meshes)
{
    public static ModFile Read(byte[] data, string name) => ModReader.Read(data, name);
}

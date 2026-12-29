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
public sealed record VertexStream(Vector3[] Positions, Vector3[]? Normals, Vector2[][] Uvs, Vector4[]? Colors)
{
    /// <summary>Four bone ids per vertex, for a model with bones; null for a stage model.</summary>
    public byte[]? BoneIndices { get; init; }
    /// <summary>Four weights per vertex out of 255, beside <see cref="BoneIndices"/>.</summary>
    public byte[]? BoneWeights { get; init; }
}

/// <summary>
/// One bone of a model: 24 bytes of id, parent (0xff for the root), a length and its offset from its parent; then,
/// in two later tables, its bind matrix relative to its parent and its inverse bind matrix in model space.
/// </summary>
/// <param name="Parent">The parent's index, or -1 for the root.</param>
public sealed record ModBone(int Id, int Parent, Vector3 Offset, System.Numerics.Matrix4x4 InverseBind);

/// <param name="Indices">Triangle list, local to <see cref="Vertices"/>.</param>
public sealed record Mesh(int MaterialIndex, VertexStream Vertices, int[] Indices, Vector3 BoundsMin, Vector3 BoundsMax)
{
    /// <summary>The part the mesh belongs to (u16 at +0x00 of the mesh entry). A character kit swaps parts by group.</summary>
    public int Group { get; init; }
}

/// <param name="Flags">Raw u32 at +0x00 of the material entry.</param>
/// <param name="ShaderHash">Raw u32 at +0x08.</param>
/// <param name="Params">The float block from +0x6c to the end of the entry, kept raw for the fidelity pass.</param>
public sealed record MaterialDef(int Index, uint Flags, uint ShaderHash, IReadOnlyDictionary<TextureSlot, string> Textures, float[] Params);

public sealed record ModFile(string Name, IReadOnlyList<string> Textures, IReadOnlyList<MaterialDef> Materials, IReadOnlyList<Mesh> Meshes)
{
    /// <summary>The skeleton, in file order; empty for a stage model.</summary>
    public IReadOnlyList<ModBone> Bones { get; init; } = [];

    public static ModFile Read(byte[] data, string name) => ModReader.Read(data, name);
}

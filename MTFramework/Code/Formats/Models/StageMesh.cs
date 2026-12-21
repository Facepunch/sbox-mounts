// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeadRising.Formats.Export;

namespace DeadRising.Formats.Models;

// Inside the namespace so these win over s&box's global Vector types.
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

public readonly record struct StageVertex(Vector3 Position, Vector3 Normal, Vector2 Uv, Vector2 Uv2);

/// <summary>One game mesh, ready for s&box: positions in inches, Z-up, front faces counter-clockwise.</summary>
/// <param name="HasUv2">The mesh has a second uv set (its lightmap coordinates); without one, Uv2 is zero.</param>
/// <param name="Group">The game part the mesh belongs to (see <see cref="Mesh.Group"/>).</param>
public sealed record StagePart(int MaterialIndex, StageVertex[] Vertices, int[] Indices, bool HasUv2, int Group = 0);

public sealed record StageGeometry(IReadOnlyList<StagePart> Parts, Vector3[] CollisionPositions, int[] CollisionIndices, Vector3 BoundsMin, Vector3 BoundsMax);

public static class StageMesh
{
    /// <param name="hidden">Parts (mesh groups) the area's schedule switches off: neither drawn nor collided with.</param>
    public static StageGeometry Build(ModFile mod, IReadOnlySet<int>? hidden = null)
    {
        var parts = new List<StagePart>(mod.Meshes.Count);
        var colPos = new List<Vector3>();
        var colIdx = new List<int>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var m in mod.Meshes)
        {
            if (hidden is not null && hidden.Contains(m.Group)) continue;
            // This alpha-tested rooftop stain spans the stair landing. Its
            // rectangular backing also catches feet above the actual roof.
            if (mod.Name == "s135_04" && m.MaterialIndex == 1 && m.Group == 4) continue;
            var vs = m.Vertices;
            var verts = new StageVertex[vs.Positions.Length];
            for (int v = 0; v < verts.Length; v++)
            {
                var p = CoordinateSystem.MtToSbox(vs.Positions[v]);
                var n = vs.Normals?[v] is { } nn && nn.LengthSquared() > 1e-6f ? Vector3.Normalize(CoordinateSystem.MtDirectionToSbox(nn)) : Vector3.Zero;
                var uv2 = vs.Uvs.Length > 1 ? vs.Uvs[1][v] : Vector2.Zero;
                verts[v] = new StageVertex(p, n, vs.Uvs[0][v], uv2);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var idx = m.Indices[..(m.Indices.Length - m.Indices.Length % 3)];   // a rotation keeps each front face's winding
            int baseIndex = colPos.Count;
            colPos.AddRange(verts.Select(v => v.Position));
            colIdx.AddRange(idx.Select(i => i + baseIndex));
            parts.Add(new StagePart(m.MaterialIndex, verts, idx, vs.Uvs.Length > 1, m.Group));
        }
        if (parts.Count == 0) min = max = Vector3.Zero;
        return new StageGeometry(parts, colPos.ToArray(), colIdx.ToArray(), min, max);
    }
}


/// <summary>Sections combine neighbouring models with overlapping surfaces.
/// Keep the first copy of a textured face. Cyclic rotations are equivalent,
/// but the opposite winding can be the visible back of a thin panel.</summary>
public sealed class StageFaces
{
    readonly Dictionary<string, HashSet<(Vector3, Vector3, Vector3)>> _surfaces = new();

    static bool Before(Vector3 a, Vector3 b) =>
        a.X != b.X ? a.X < b.X : a.Y != b.Y ? a.Y < b.Y : a.Z < b.Z;

    public int[] Filter(StagePart part, string texture = "", MaterialMode mode = MaterialMode.AlphaTest)
    {
        // Opaque faces hide everything beneath them, even when adjoining
        // sets name the same wall differently. Preserve distinct transparent
        // overlays, matching replicated stage bitmaps across area folders.
        texture = mode == MaterialMode.Opaque ? "" : Path.GetFileName(texture);
        if (texture.StartsWith("sb", StringComparison.Ordinal) && texture.Length > 7 && texture.Substring(4, 4) == "_bm-")
            texture = texture[4..];
        if (!_surfaces.TryGetValue(texture, out var seen))
            _surfaces.Add(texture, seen = new());
        var source = part.Indices;
        var vertices = part.Vertices;
        int[]? kept = null;
        int count = 0;
        for (int i = 0; i < source.Length; i += 3)
        {
            var a = vertices[source[i]].Position;
            var b = vertices[source[i + 1]].Position;
            var c = vertices[source[i + 2]].Position;
            if (Before(b, a) && Before(b, c)) (a, b, c) = (b, c, a);
            else if (Before(c, a)) (a, b, c) = (c, a, b);
            if (!seen.Add((a, b, c)))
            {
                kept ??= source.ToArray();
                continue;
            }
            if (kept != null) Array.Copy(source, i, kept, count, 3);
            count += 3;
        }
        return kept == null ? source : kept[..count];
    }
}

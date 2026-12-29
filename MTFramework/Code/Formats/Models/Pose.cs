// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;

namespace DeadRising.Formats.Models;

using Matrix4x4 = System.Numerics.Matrix4x4;
using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;

/// <summary>A bone's place relative to its parent, in game space (centimetres, Y up).</summary>
public readonly record struct BoneLocal(Vector3 Position, Quaternion Rotation);

/// <summary>Poses a model's skeleton from a motion, and skins its vertices on the CPU (for checks; s&box skins on the GPU).</summary>
public static class Pose
{
    /// <summary>
    /// Each bone's local place at a frame, by its index in <paramref name="bones"/>. A bone with no track keeps its bind
    /// offset and no turn. The root's own tracks are left out, so the motion plays in place.
    /// </summary>
    public static BoneLocal[] Local(LmtMotion motion, IReadOnlyList<ModBone> bones, float frame)
    {
        var index = IndexById(bones);
        var local = new BoneLocal[bones.Count];
        for (int i = 0; i < local.Length; i++) local[i] = new BoneLocal(bones[i].Offset, Quaternion.Identity);
        foreach (var t in motion.Tracks)
        {
            if (t.Bone < 0 || t.Bone >= index.Length || index[t.Bone] < 0) continue;
            int b = index[t.Bone];
            if (t.Usage == LmtUsage.LocalRotation) local[b] = local[b] with { Rotation = t.Rotation(frame) };
            else if (t.Usage == LmtUsage.LocalPosition) local[b] = local[b] with { Position = t.Position(frame) };
        }
        return local;
    }

    /// <summary>Each bone's model-space matrix (row vectors: a point times the matrix).</summary>
    public static Matrix4x4[] World(IReadOnlyList<ModBone> bones, BoneLocal[] local)
    {
        var world = new Matrix4x4[bones.Count];
        var done = new bool[bones.Count];
        for (int i = 0; i < world.Length; i++) Place(i);
        return world;

        void Place(int i)
        {
            if (done[i]) return;
            var m = Matrix4x4.CreateFromQuaternion(local[i].Rotation) * Matrix4x4.CreateTranslation(local[i].Position);
            int p = bones[i].Parent;
            if (p >= 0)
            {
                Place(p);
                m *= world[p];
            }
            world[i] = m;
            done[i] = true;
        }
    }

    /// <summary>The matrix that carries a bind-pose vertex to its posed place, for each bone id.</summary>
    public static Matrix4x4[] Skinning(IReadOnlyList<ModBone> bones, Matrix4x4[] world)
    {
        var index = IndexById(bones);
        var skin = new Matrix4x4[index.Length];
        for (int id = 0; id < index.Length; id++)
            skin[id] = index[id] < 0 ? Matrix4x4.Identity : bones[index[id]].InverseBind * world[index[id]];
        return skin;
    }

    public static Vector3 Skin(Matrix4x4[] skin, VertexStream v, int i)
    {
        var p = v.Positions[i];
        var sum = Vector3.Zero;
        for (int k = 0; k < 4; k++)
        {
            int w = v.BoneWeights![i * 4 + k];
            if (w > 0) sum += Vector3.Transform(p, skin[v.BoneIndices![i * 4 + k]]) * (w / 255f);
        }
        return sum;
    }

    /// <summary>Bone id to index in <paramref name="bones"/>, -1 where no bone has that id.</summary>
    public static int[] IndexById(IReadOnlyList<ModBone> bones)
    {
        var index = new int[256];
        Array.Fill(index, -1);
        for (int i = 0; i < bones.Count; i++) index[bones[i].Id] = i;
        return index;
    }
}

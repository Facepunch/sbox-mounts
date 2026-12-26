// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DeadRising.Formats.Models;

using Quaternion = System.Numerics.Quaternion;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>What a track drives. The root's tracks (bone 0xff) carry the motion through the world.</summary>
public enum LmtUsage : byte { LocalRotation, LocalPosition, LocalScale, AbsoluteRotation, AbsolutePosition }

/// <summary>One bone's channel in a motion: keys at whole frames, rotations as quaternions or positions in xyz.</summary>
public sealed class LmtTrack
{
    public LmtTrack(int bone, LmtUsage usage, int[] frames, Vector4[] values)
    {
        Bone = bone;
        Usage = usage;
        Frames = frames;
        Values = values;
    }

    /// <summary>The bone's id (as in the model's bone table), or <see cref="Lmt.RootBone"/>.</summary>
    public int Bone { get; }
    public LmtUsage Usage { get; }
    /// <summary>The frame of each key, rising from 0.</summary>
    public int[] Frames { get; }
    public Vector4[] Values { get; }

    public Quaternion Rotation(float frame)
    {
        var (a, b, t) = Keys(frame);
        var qa = Q(Values[a]);
        return t == 0 ? qa : Quaternion.Normalize(Quaternion.Slerp(qa, Q(Values[b]), t));
    }

    public Vector3 Position(float frame)
    {
        var (a, b, t) = Keys(frame);
        var pa = new Vector3(Values[a].X, Values[a].Y, Values[a].Z);
        return t == 0 ? pa : Vector3.Lerp(pa, new Vector3(Values[b].X, Values[b].Y, Values[b].Z), t);
    }

    (int A, int B, float T) Keys(float frame)
    {
        if (frame <= Frames[0]) return (0, 0, 0);
        if (frame >= Frames[^1]) return (Frames.Length - 1, Frames.Length - 1, 0);
        int i = Array.BinarySearch(Frames, (int)frame);
        if (i < 0) i = ~i - 1;
        return (i, i + 1, (frame - Frames[i]) / (Frames[i + 1] - Frames[i]));
    }

    static Quaternion Q(Vector4 v) => new(v.X, v.Y, v.Z, v.W);
}

/// <param name="LoopFrame">The frame a loop restarts from (0 in every zombie motion).</param>
public sealed record LmtMotion(int FrameCount, int LoopFrame, IReadOnlyList<LmtTrack> Tracks)
{
    /// <summary>How far the root moves from the first frame to the last (cm, game space); zero for a motion in place.</summary>
    public Vector3 Travel()
    {
        foreach (var t in Tracks)
            if (t.Bone == Lmt.RootBone && t.Usage == LmtUsage.AbsolutePosition)
                return t.Position(t.Frames[^1]) - t.Position(0);
        return Vector3.Zero;
    }
}

/// <summary>
/// Motion lists (.lmt, version 22, 64-bit): "LMT\0", u16 version, u16 slot count, then a u64 file offset per slot (0 for
/// an empty one). A motion is 0xd0 bytes: u64 tracks offset, u32 track count, u32 frame count, s32 loop frame. A track
/// is 24 bytes: u8 codec, u8 usage, u8 joint type, u8 bone id, f32 weight, u32 buffer size, u32 pad, u64 buffer offset.
/// Layout cross-checked against PredatorCZ's RevilLib (src/mtf_lmt). See docs/formats/lmt.md.
/// </summary>
public static class Lmt
{
    public const int RootBone = -1;
    const int MotionSize = 0xd0, TrackSize = 24;

    public static LmtMotion?[] Parse(byte[] d)
    {
        if (d.Length < 8 || Encoding.ASCII.GetString(d, 0, 4) != "LMT\0") throw new InvalidDataException("not an LMT file");
        int version = BitConverter.ToUInt16(d, 4);
        if (version != 22) throw new NotSupportedException($"motion list version {version}");
        int count = BitConverter.ToUInt16(d, 6);
        var motions = new LmtMotion?[count];
        for (int i = 0; i < count; i++)
        {
            long o = BitConverter.ToInt64(d, 8 + i * 8);
            if (o == 0) continue;
            if (o + MotionSize > d.Length) throw new InvalidDataException($"motion {i} past the end");
            long tracksAt = BitConverter.ToInt64(d, (int)o);
            int trackCount = BitConverter.ToInt32(d, (int)o + 8), frames = BitConverter.ToInt32(d, (int)o + 12);
            var tracks = new LmtTrack[trackCount];
            for (int t = 0; t < trackCount; t++) tracks[t] = Track(d, (int)(tracksAt + t * TrackSize), i, t);
            motions[i] = new LmtMotion(frames, BitConverter.ToInt32(d, (int)o + 16), tracks);
        }
        return motions;
    }

    static LmtTrack Track(byte[] d, int e, int motion, int track)
    {
        int codec = d[e], bone = d[e + 3];
        var usage = (LmtUsage)d[e + 1];
        int size = BitConverter.ToInt32(d, e + 8);
        int at = (int)BitConverter.ToInt64(d, e + 16);
        if (at + (long)size > d.Length) throw new InvalidDataException($"motion {motion} track {track}: buffer past the end");
        int[] frames;
        Vector4[] values;
        switch (codec)
        {
            case 1 or 2:   // float3 keys, one per frame (a single key holds still)
                values = new Vector4[size / 12];
                for (int k = 0; k < values.Length; k++) values[k] = new Vector4(F(d, at + k * 12), F(d, at + k * 12 + 4), F(d, at + k * 12 + 8), 0);
                frames = Steps(values.Length);
                break;
            case 4:   // x, y, z of a unit quaternion, one per frame; w is the rest of its length
                values = new Vector4[size / 12];
                for (int k = 0; k < values.Length; k++)
                {
                    var v = new Vector3(F(d, at + k * 12), F(d, at + k * 12 + 4), F(d, at + k * 12 + 8));
                    values[k] = new Vector4(v, MathF.Sqrt(MathF.Max(0, 1 - v.LengthSquared())));
                }
                frames = Steps(values.Length);
                break;
            case 6:   // packed spherical rotations; each key's top byte is the frames until the next
                values = new Vector4[size / 8];
                frames = new int[values.Length];
                int frame = 0;
                for (int k = 0; k < values.Length; k++)
                {
                    ulong key = BitConverter.ToUInt64(d, at + k * 8);
                    var q = Spherical(key);
                    values[k] = new Vector4(q.X, q.Y, q.Z, q.W);
                    frames[k] = frame;
                    frame += FrameStep(key);
                }
                break;
            default:
                throw new NotSupportedException($"motion {motion} track {track}: codec {codec}");
        }
        if (values.Length == 0) throw new InvalidDataException($"motion {motion} track {track}: no keys");
        return new LmtTrack(bone == 0xff ? RootBone : bone, usage, frames, values);
    }

    /// <summary>
    /// A rotation packed in 56 bits: two 17-bit angles (theta in bits 0-16, phi in 17-33, each a quarter turn at full
    /// scale) aim the axis, a 19-bit r (bits 34-52) sets w = 1 - r², and bits 53-55 flip the signs of x, y and z.
    /// </summary>
    public static Quaternion Spherical(ulong key)
    {
        const float angle = MathF.PI / 2 / ((1 << 17) - 1);
        float theta = (key & 0x1ffff) * angle;
        float phi = ((key >> 17) & 0x1ffff) * angle;
        float r = ((key >> 34) & 0x7ffff) / (float)((1 << 19) - 1);
        float w = 1 - r * r;
        float axis = MathF.Sqrt(MathF.Max(0, 1 - w * w));
        float x = MathF.Sin(theta) * MathF.Cos(phi) * axis;
        float y = MathF.Sin(phi) * axis;
        float z = MathF.Cos(theta) * MathF.Cos(phi) * axis;
        if ((key >> 53 & 1) != 0) x = -x;
        if ((key >> 54 & 1) != 0) y = -y;
        if ((key >> 55 & 1) != 0) z = -z;
        return new Quaternion(x, y, z, w);
    }

    public static int FrameStep(ulong key) => (int)(key >> 56);

    static int[] Steps(int n)
    {
        var f = new int[n];
        for (int i = 0; i < n; i++) f[i] = i;
        return f;
    }

    static float F(byte[] d, int o) => BitConverter.ToSingle(d, o);
}

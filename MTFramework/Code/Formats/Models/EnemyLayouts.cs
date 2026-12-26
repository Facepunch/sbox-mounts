// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.Linq;

namespace DeadRising.Formats.Models;

// Inside the namespace so these win over s&box's global Vector types.
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

/// <summary>How a spawn space is outlined. Quad corners are relative to the centre; Point (only in story files) is read as a circle.</summary>
public enum SpawnShape { Circle = 1, Rect = 2, Point = 3, Quad = 4 }

/// <summary>
/// One space zombies are scattered over (an <c>rEnemyLayout</c> space). Sizes and positions are the game's
/// (MT centimetres, Y up); <paramref name="RectX"/> and <paramref name="RectZ"/> are the rectangle's full width and
/// depth; angles are degrees about Y. Zombies face <paramref name="EnemyAngleY"/>, give or take <paramref name="EnemyAngleYRange"/>.
/// </summary>
public sealed record SpawnSpace(int No, SpawnShape Shape, int Ratio, float RectX, float RectZ, float Radius, Vector3[] Verts,
    Vector3 Centre, float SpaceAngleY, int EnemyAngleY, int EnemyAngleYRange, int DefaultSetMax)
{
    /// <summary>
    /// A second height (MT Y) the space sets: sometimes the floor where the centre is a storey off, sometimes
    /// a height to drop from. Neither height is right everywhere, so the floor nearest either is used.
    /// </summary>
    public float? HeightFix { get; init; }
}

/// <summary>An area's zombies: <paramref name="AllSetCount"/> of them, shared among the spaces by ratio.</summary>
public sealed record EnemyLayout(int AllSetCount, int TotalRatio, IReadOnlyList<SpawnSpace> Spaces);

/// <summary>Where one zombie stands (MT centimetres) and the way it faces (radians about MT Y).</summary>
public readonly record struct ZombieSpawn(Vector3 Position, float Yaw, int Space)
{
    /// <summary>The space's second height (see <see cref="SpawnSpace.HeightFix"/>).</summary>
    public float? HeightFix { get; init; }
}

/// <summary>
/// The zombies of each area, from its enemy layout (<c>tool/enemylayout/sNNN_NNNN.enemylay</c>, XFS). The game
/// doesn't place each zombie: it scatters a count over spaces, so this does the same with a fixed seed.
/// </summary>
public static class EnemyLayouts
{
    /// <summary>The area's normal state; the other numbers are story events, times of day and modes.</summary>
    public static string FileFor(string area) => $"tool/enemylayout/{area}_0000.enemylay";

    public static EnemyLayout Parse(byte[] data)
    {
        var root = Xfs.Read(data);
        var spaces = root.Get<object[]>("mpLayoutInfoList")
            .Select(o => ((XfsObject)o).Get<XfsObject>("mSpace"))
            .Select(s => new SpawnSpace(
                s.Get<int>("mSpaceNo"), (SpawnShape)s.Get<byte>("mShape"), s.Get<byte>("mRatio"),
                s.Get<float>("mRectX"), s.Get<float>("mRectZ"), s.Get<float>("mRadius"),
                [V(s, "mVertA"), V(s, "mVertB"), V(s, "mVertC"), V(s, "mVertD")], V(s, "mCenter"),
                s.Get<short>("mSpaceAngleY"), s.Get<short>("mEnemyAngleY"), s.Get<short>("mEnemyAngleYRange"),
                s.Get<short>("mDefaultSetMax"))
            { HeightFix = s.Get<bool>("mCenterYFixEnable") ? s.Get<float>("mCenterYFix") : null })
            .ToList();
        return new EnemyLayout((int)root.Get<uint>("mAllSetCnt"), (int)root.Get<uint>("mTotalRatio"), spaces);
    }

    static Vector3 V(XfsObject o, string name) { var v = o.Get<Vector4>(name); return new Vector3(v.X, v.Y, v.Z); }

    /// <summary>The space's share of the area's zombies, never more than the space holds.</summary>
    public static int Count(EnemyLayout layout, SpawnSpace space) =>
        layout.TotalRatio <= 0 ? 0 : Math.Min(space.DefaultSetMax, (int)Math.Round((double)layout.AllSetCount * space.Ratio / layout.TotalRatio));

    /// <summary>Every zombie of the layout, scattered over its space; the same seed gives the same crowd.</summary>
    public static IReadOnlyList<ZombieSpawn> Place(EnemyLayout layout, int seed)
    {
        var list = new List<ZombieSpawn>();
        for (int i = 0; i < layout.Spaces.Count; i++)
        {
            var space = layout.Spaces[i];
            var rng = new Rng(unchecked(seed * 7919 + i * 104729 + 1));
            for (int n = Count(layout, space); n > 0; n--)
            {
                var local = Sample(space, rng);
                var yaw = (space.EnemyAngleY + (rng.Next() * 2 - 1) * space.EnemyAngleYRange) * MathF.PI / 180;
                list.Add(new ZombieSpawn(space.Centre + Turn(local, space.SpaceAngleY), yaw, i) { HeightFix = space.HeightFix });
            }
        }
        return list;
    }

    /// <summary>Whether a point (MT centimetres) is over the space; height is ignored.</summary>
    public static bool Contains(SpawnSpace space, Vector3 p)
    {
        var l = Turn(p - space.Centre, -space.SpaceAngleY);
        const float slack = 0.01f;
        switch (space.Shape)
        {
            case SpawnShape.Rect: return MathF.Abs(l.X) <= space.RectX / 2 + slack && MathF.Abs(l.Z) <= space.RectZ / 2 + slack;
            case SpawnShape.Quad:
                var v = space.Verts;
                return InTriangle(l, v[0], v[1], v[2]) || InTriangle(l, v[0], v[2], v[3]);
            default: return l.X * l.X + l.Z * l.Z <= (space.Radius + slack) * (space.Radius + slack);
        }
    }

    static Vector3 Sample(SpawnSpace s, Rng rng)
    {
        switch (s.Shape)
        {
            case SpawnShape.Rect: return new Vector3((rng.Next() - 0.5f) * s.RectX, 0, (rng.Next() - 0.5f) * s.RectZ);
            case SpawnShape.Quad:
                Vector3 a = s.Verts[0], b = s.Verts[1], c = s.Verts[2], d = s.Verts[3];
                float first = Area(a, b, c), second = Area(a, c, d);
                return rng.Next() * (first + second) < first ? InTriangle(a, b, c, rng) : InTriangle(a, c, d, rng);
            default:
                var r = s.Radius * MathF.Sqrt(rng.Next());
                var t = rng.Next() * MathF.PI * 2;
                return new Vector3(r * MathF.Cos(t), 0, r * MathF.Sin(t));
        }
    }

    static float Area(Vector3 a, Vector3 b, Vector3 c) => MathF.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z)) / 2;

    static Vector3 InTriangle(Vector3 a, Vector3 b, Vector3 c, Rng rng)
    {
        float u = rng.Next(), v = rng.Next();
        if (u + v > 1) { u = 1 - u; v = 1 - v; }
        var p = a + (b - a) * u + (c - a) * v;
        return new Vector3(p.X, 0, p.Z);
    }

    static bool InTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        static float Side(Vector3 p, Vector3 a, Vector3 b) => (b.X - a.X) * (p.Z - a.Z) - (p.X - a.X) * (b.Z - a.Z);
        float d1 = Side(p, a, b), d2 = Side(p, b, c), d3 = Side(p, c, a);
        const float e = 0.01f;
        return (d1 >= -e && d2 >= -e && d3 >= -e) || (d1 <= e && d2 <= e && d3 <= e);
    }

    /// <summary>Turns a point about MT Y by degrees, keeping its height at zero (heights come from the centre).</summary>
    /// <summary>A point inside the space (MT): its centre, or for a quad the middle of its corners.</summary>
    public static Vector3 Middle(SpawnSpace space) =>
        space.Shape == SpawnShape.Quad && space.Verts.Length >= 4
            ? space.Centre + Turn(space.Verts.Take(4).Aggregate(Vector3.Zero, (a, v) => a + v) / 4, space.SpaceAngleY)
            : space.Centre;

    static Vector3 Turn(Vector3 p, float degrees)
    {
        var a = degrees * MathF.PI / 180;
        float c = MathF.Cos(a), s = MathF.Sin(a);
        return new Vector3(p.X * c + p.Z * s, 0, -p.X * s + p.Z * c);
    }

    /// <summary>A small fixed generator (xorshift), so a crowd is the same on every machine and runtime.</summary>
    sealed class Rng
    {
        uint _s;

        public Rng(int seed) { _s = seed == 0 ? 0x9e3779b9u : (uint)seed; }

        public float Next()
        {
            _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5;
            return (_s >> 8) / 16777216f;
        }
    }
}

// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;

namespace DeadRising.Formats.Models;

using Vector2 = System.Numerics.Vector2;

/// <summary>
/// When a zombie turns its shamble toward someone. Distances are in inches (s&box units), angles in degrees of
/// yaw, positive to the left. Chosen to feel like the game's crowd, which is slow to notice and slow to give up.
/// </summary>
public static class Chase
{
    /// <summary>Close enough to grab at: it stops walking (about 1 m).</summary>
    public const float Reach = 40;
    /// <summary>Close enough to notice from any side (about 3 m).</summary>
    public const float Hear = 120;
    /// <summary>Far enough to notice someone in front of it (about 10 m).</summary>
    public const float Notice = 400;
    /// <summary>Lost once they're this far away (about 18 m).</summary>
    public const float GiveUp = 700;
    /// <summary>Half the width of what it sees in front of it.</summary>
    public const float SightHalfAngle = 75;

    public static bool Follows(bool chasing, float distance, float bearing) =>
        chasing ? distance < GiveUp : distance < Hear || (distance < Notice && MathF.Abs(bearing) < SightHalfAngle);

    /// <summary>The signed turn (-180 to 180) that faces from <paramref name="position"/> toward <paramref name="target"/>.</summary>
    public static float Bearing(Vector2 position, float facingDegrees, Vector2 target)
    {
        var way = target - position;
        return Wander.Signed(MathF.Atan2(way.Y, way.X) * 180 / MathF.PI - facingDegrees);
    }
}

// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;

namespace DeadRising.Formats.Models;

using Vector2 = System.Numerics.Vector2;

/// <summary>One leg of a zombie's wandering: stand for a while, turn, then shamble forward for a while.</summary>
public readonly record struct WanderLeg(float Stand, float Walk, float Turn);

/// <summary>
/// A zombie's aimless wandering as a seeded stream of legs, so a crowd moves the same way every run. Turns are
/// degrees of yaw, positive to the left.
/// </summary>
public sealed class Wander
{
    public const float MinStand = 2, MaxStand = 8, MinWalk = 2, MaxWalk = 7, MaxTurn = 120;
    uint _state;

    public Wander(int seed) => _state = (uint)seed * 2654435761u | 1;

    public WanderLeg Next() => new(Between(MinStand, MaxStand), Between(MinWalk, MaxWalk), Between(-MaxTurn, MaxTurn));

    /// <summary>
    /// The turn (degrees, -180 to 180) that faces a zombie back toward <paramref name="home"/> once it has strayed
    /// past <paramref name="leash"/>; null while it's within reach.
    /// </summary>
    public static float? HomeTurn(Vector2 position, float facingDegrees, Vector2 home, float leash)
    {
        var way = home - position;
        if (way.Length() <= leash) return null;
        var want = MathF.Atan2(way.Y, way.X) * 180 / MathF.PI;
        return Signed(want - facingDegrees);
    }

    /// <summary>An angle folded into -180 to 180 degrees.</summary>
    public static float Signed(float degrees)
    {
        degrees %= 360;
        if (degrees > 180) degrees -= 360;
        if (degrees < -180) degrees += 360;
        return degrees;
    }

    /// <summary>The next number from this zombie's stream, between <paramref name="lo"/> and <paramref name="hi"/>.</summary>
    public float Between(float lo, float hi)
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return lo + (hi - lo) * (_state % 10000) / 9999f;
    }
}

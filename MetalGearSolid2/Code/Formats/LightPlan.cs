using System;
using System.Collections.Generic;
using System.Linq;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>A stage light ready for s&amp;box: inches, Z-up, colour as a multiplier (1 = full), cone half-angles in degrees.</summary>
public readonly record struct SboxLight( Vector3 Position, Vector3 Color, float Radius, bool IsSpot = false, Vector3 Direction = default, float ConeInner = 0, float ConeOuter = 0 );

/// <summary>Turns a stage's .lt2 lighting into s&amp;box terms.</summary>
public static class LightPlan
{
	/// <summary>File colour → s&amp;box light colour: 128 is full, as on the PS2's GS, where 0x80 meant 1.0. Settled by eye in the editor.</summary>
	public const float ColorScale = 1f / 128f;

	public static Vector3 Color( (int R, int G, int B) c ) => new Vector3( c.R, c.G, c.B ) * ColorScale;

	/// <summary>The way the stage's directional light travels, in s&amp;box space (a unit vector; downward).</summary>
	public static Vector3 SunDirection( Lt2Lighting lt ) => Normalize( Axes( lt.SunDirection ) );

	public static IReadOnlyList<SboxLight> For( Lt2Lighting lt ) => lt.Lights.Select( l => l.IsSpot
		? new SboxLight( Units.ToSbox( l.Position ), Color( l.Color ), l.Outer * Units.Scale, true, Normalize( Axes( l.Direction ) ),
			Degrees( l.ConeInnerCos ), Degrees( l.ConeOuterCos ) )
		: new SboxLight( Units.ToSbox( l.Position ), Color( l.Color ), l.Outer * Units.Scale ) ).ToList();

	static Vector3 Axes( Vector3 d ) => new( d.X, -d.Z, d.Y );   // the rotation of Units.ToSbox, without the scale or NormalToSbox's flip
	static Vector3 Normalize( Vector3 v ) => v.LengthSquared() > 0 ? Vector3.Normalize( v ) : new Vector3( 0, 0, -1 );
	static float Degrees( float cos ) => MathF.Acos( Math.Clamp( cos, -1f, 1f ) ) * 180f / MathF.PI;
}

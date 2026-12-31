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

	/// <summary>
	/// The least ambient light a stage gets, as its brightest channel (1 = full). MGS2's dimmest stages (w01c, w01b,
	/// w03a) set a quarter or less: in the game the screen's own brightness and glows lift them, here their rooms came
	/// out near black between lamps. 0.55 washed w03a out. Set by eye against w01a (0.57), which reads well.
	/// </summary>
	public const float MinAmbient = 0.45f;

	/// <summary>The stage's ambient colour, raised to <see cref="MinAmbient"/> if dimmer, keeping its tint.</summary>
	public static Vector3 Ambient( Lt2Lighting lt )
	{
		var c = Color( lt.Ambient );
		float top = MathF.Max( c.X, MathF.Max( c.Y, c.Z ) );
		if ( top >= MinAmbient ) return c;
		return top <= 0 ? new Vector3( MinAmbient ) : c * (MinAmbient / top);
	}

	/// <summary>The way the stage's directional light travels, in s&amp;box space (a unit vector; downward).</summary>
	public static Vector3 SunDirection( Lt2Lighting lt ) => Normalize( Axes( lt.SunDirection ) );

	public static IReadOnlyList<SboxLight> For( Lt2Lighting lt ) => lt.Lights.Select( l => l.IsSpot
		? new SboxLight( Units.ToSbox( l.Position ), Color( l.Color ), l.Outer * Units.Scale, true, Normalize( Axes( l.Direction ) ),
			Degrees( l.ConeInnerCos ), Degrees( l.ConeOuterCos ) )
		: new SboxLight( Units.ToSbox( l.Position ), Color( l.Color ), l.Outer * Units.Scale ) ).ToList();

	/// <summary>
	/// The lights that light the level: all but the 0x100 ones, which are brighter, reach twice as far and sit where
	/// people stand, so look meant for characters. Colours stay over 1 where the file has them over 128: the game's
	/// lamps light textures up to twice their own brightness.
	/// </summary>
	public static IReadOnlyList<SboxLight> LevelLights( Lt2Lighting lt ) => For( lt with { Lights = lt.Lights.Where( l => ( l.Flags & 0x100 ) == 0 ).ToList() } );

	static Vector3 Axes( Vector3 d ) => new( d.X, -d.Z, d.Y );   // the rotation of Units.ToSbox, without the scale or NormalToSbox's flip
	static Vector3 Normalize( Vector3 v ) => v.LengthSquared() > 0 ? Vector3.Normalize( v ) : new Vector3( 0, 0, -1 );
	static float Degrees( float cos ) => MathF.Acos( Math.Clamp( cos, -1f, 1f ) ) * 180f / MathF.PI;
}
